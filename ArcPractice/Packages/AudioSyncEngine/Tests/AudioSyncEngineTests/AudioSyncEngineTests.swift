import XCTest
@testable import AudioSyncEngine
import ChartCore
#if canImport(AVFoundation)
import AVFoundation
#endif

private final class MockAudioPlaybackBackend: AudioPlaybackBackend {
    var hardwareOutputLatencyMs: Double = 0.0
    private(set) var isPlaying: Bool = false
    private(set) var loadedAssetURL: URL?

    var playCallCount: Int = 0
    var stopCallCount: Int = 0
    var queryCallCount: Int = 0
    var lastPlayedBufferMs: Double?
    var hitSoundsFired: [HitSoundKind] = []

    /// Simulated quantized audio buffer position (e.g., 23ms hardware buffer jitter or drift).
    var simulatedBufferMsProvider: (() -> Double?)?

    func load(audioURL: URL) throws {
        loadedAssetURL = audioURL
    }

    func play(fromAudioBufferMs audioBufferMs: Double) throws {
        isPlaying = true
        playCallCount += 1
        lastPlayedBufferMs = audioBufferMs
    }

    func stop() {
        isPlaying = false
        stopCallCount += 1
    }

    func queryCurrentAudioBufferMs() -> Double? {
        queryCallCount += 1
        return simulatedBufferMsProvider?()
    }

    func playHitSound(_ kind: HitSoundKind) {
        hitSoundsFired.append(kind)
    }
}

private final class MockOfflineRenderer: OfflineSpeedRendering, @unchecked Sendable {
    var renderCount: Int = 0

    func render(
        sourceURL: URL,
        destinationURL: URL,
        playbackRate: Double,
        preservePitch: Bool,
        onProgress: (@Sendable (Double) -> Void)?
    ) async throws {
        renderCount += 1
        let payload = Data(repeating: 0x5A, count: 4096)
        try payload.write(to: destinationURL)
        onProgress?(1.0)
    }
}

final class AudioSyncEngineTests: XCTestCase {
    func testBaseRateDeviceOffsetScalingAnd144HzSmoothSync() {
        // 1. Base-rate device offset calibration: 120ms setting -> 60 @ 0.50x, 120 @ 1.00x, 240 @ 2.00x
        let clock = HighRefreshClock(
            config: HighRefreshClockConfig(),
            speedConfig: PlaybackSpeedConfig(rateCenti: 50),
            chartAudioOffsetMs: -1256.0,
            userAudioOffsetBaseMs: 120.0,
            hardwareOutputLatencyMs: 0.0
        )
        XCTAssertEqual(clock.scaledDeviceCalibrationChartMs, 60.0, accuracy: 1e-6)
        XCTAssertEqual(clock.userAudioOffsetBaseMs, 120.0, accuracy: 1e-6)

        clock.updateSpeedConfig(PlaybackSpeedConfig(rateCenti: 100), atHostTime: 0.0)
        XCTAssertEqual(clock.scaledDeviceCalibrationChartMs, 120.0, accuracy: 1e-6)

        clock.updateSpeedConfig(PlaybackSpeedConfig(rateCenti: 150), atHostTime: 0.0)
        XCTAssertEqual(clock.scaledDeviceCalibrationChartMs, 180.0, accuracy: 1e-6)
        XCTAssertEqual(clock.staleSeekCutoffChartMs, 375.0, accuracy: 1e-6) // max(120, 250 * 1.5)
        XCTAssertEqual(clock.userAudioOffsetBaseMs, 120.0, accuracy: 1e-6, "Saved 1.00x setting must never be overwritten")

        // 2. 144Hz smooth sync at 1.50x with +210ms startup drift (accepted by 375ms dynamic gate, slewed at <= 8%)
        clock.updateAudioOffsetMs(0.0)
        clock.updateUserAudioOffsetBaseMs(0.0)
        var hostSec = 10.0
        clock.startLeadIn(toSegmentStartMs: 30000.0, atHostTime: hostSec)

        var bufferQueries = 0
        let dt = 1.0 / 144.0
        var prevChartMs: Double?
        var nonMonotonicCount = 0

        for frame in 1...1008 { // 3.0s lead-in + 4.0s playback @ 144Hz
            hostSec = 10.0 + Double(frame) * dt
            let sample = clock.sample(atHostTime: hostSec, usingPreRenderedSpeedCache: true) {
                bufferQueries += 1
                let elapsedPlay = max(0.0, hostSec - 13.0)
                // Inject +210 chart-ms startup offset + 23ms quantized audio block jitter
                let trueBufMs = (30000.0 + 210.0) / 1.5 + elapsedPlay * 1000.0
                return floor(trueBufMs / 23.0) * 23.0
            }
            if let prev = prevChartMs, sample.chartTimeMs <= prev {
                nonMonotonicCount += 1
            }
            prevChartMs = sample.chartTimeMs
        }

        XCTAssertEqual(nonMonotonicCount, 0, "8% slew limit must guarantee strictly forward motion (zero repeated/reversed frames)")
        XCTAssertLessThan(bufferQueries, 110, "32ms startup poll + 850ms steady poll must avoid per-frame queries at 144Hz")
        XCTAssertEqual(clock.telemetry.staleSamplesRejected, 0, "+210ms @ 1.50x must be accepted by max(120, 250*rate) gate")
        // Verify convergence absorbed drift outside the 24*1.5 = 36ms block margin
        let expectedEndApprox = 30000.0 + 4000.0 * 1.5 + (210.0 - 36.0)
        XCTAssertEqual(prevChartMs ?? 0.0, expectedEndApprox, accuracy: 45.0)
    }

    func testSpeedAudioCacheNative100BypassAndLRUEviction() async throws {
        let tmpDir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: tmpDir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tmpDir) }

        let wavURL = tmpDir.appendingPathComponent("song.wav")
        try Data(repeating: 0x11, count: 1024).write(to: wavURL)

        let cacheDir = tmpDir.appendingPathComponent("cache")
        let renderer = MockOfflineRenderer()
        let store = SpeedAudioCacheStore(
            cacheDirectory: cacheDir,
            maxCacheBytes: 6000, // Small cap to verify LRU eviction after 2 cached items (4KB each)
            renderer: renderer
        )

        // 1.00x native .wav must bypass cache completely
        let orig = try await store.resolveAudio(sourceURL: wavURL, speedConfig: PlaybackSpeedConfig(rateCenti: 100))
        XCTAssertEqual(orig, .directOriginal(url: wavURL))
        XCTAssertEqual(renderer.renderCount, 0)

        // 0.75x keepPitch renders once and caches
        let r75Keep = try await store.resolveAudio(
            sourceURL: wavURL,
            speedConfig: PlaybackSpeedConfig(rateCenti: 75, preservePitch: true)
        )
        XCTAssertTrue(r75Keep.isPreRenderedSpeedFile)
        XCTAssertEqual(renderer.renderCount, 1)

        // Repeat request hits cache without re-rendering
        let r75KeepHit = try await store.resolveAudio(
            sourceURL: wavURL,
            speedConfig: PlaybackSpeedConfig(rateCenti: 75, preservePitch: true)
        )
        XCTAssertEqual(r75KeepHit, r75Keep)
        XCTAssertEqual(renderer.renderCount, 1)

        // 0.75x varispeed uses a distinct cache key and triggers LRU eviction of oldest entry
        let r75Var = try await store.resolveAudio(
            sourceURL: wavURL,
            speedConfig: PlaybackSpeedConfig(rateCenti: 75, preservePitch: false)
        )
        XCTAssertNotEqual(r75Var.playbackURL, r75Keep.playbackURL)
        XCTAssertEqual(renderer.renderCount, 2)
        let cacheBytes = await store.currentCacheSizeBytes()
        XCTAssertLessThanOrEqual(cacheBytes, 6000)
    }

    func testPracticeTransportLeadInLoopAndScrubbing() throws {
        let aff = """
        AudioOffset:0
        -
        timing(0,120.00,4.00);
        (10000,1);
        (10500,2);
        (11000,3);
        timinggroup(noinput){
          timing(0,120.00,4.00);
          (10250,4);
        };
        """
        let doc = try AFFParser().parse(aff)
        let backend = MockAudioPlaybackBackend()
        let speed = PlaybackSpeedConfig(rateCenti: 50, preservePitch: true) // 0.50x
        let transport = PracticeTransportController(document: doc, backend: backend, speedConfig: speed)
        transport.isAutoPlayEnabled = true
        transport.loopRange = LoopRange(startMs: 9900.0, endMs: 11200.0, isEnabled: true)

        let fakeCache = URL(fileURLWithPath: "/tmp/fake_r50.caf")
        try transport.attachResolvedAudio(.speedCached(url: fakeCache, rateCenti: 50, preservePitch: true), speedConfig: speed, atHostTime: 0.0)
        transport.startWithLeadIn(atSegmentStartMs: 9900.0, atHostTime: 0.0)

        var totalAutoPlayTriggers = 0
        var sawLoop = false
        let dt = 1.0 / 120.0
        // At 0.50x, 3.0s lead-in + (1300ms / 0.50 = 2.6s) = 5.6s -> loop restarts around t = 5.6s
        for step in 1...720 {
            let out = try transport.tick(atHostTime: Double(step) * dt)
            totalAutoPlayTriggers += out.autoPlayTriggers.count
            if out.didLoopRestart {
                sawLoop = true
                break
            }
        }

        XCTAssertTrue(sawLoop)
        XCTAssertEqual(totalAutoPlayTriggers, 3, "Only the 3 playable taps fire; noinput tap at 10250ms must be excluded")
        XCTAssertEqual(backend.playCallCount, 1, "Audio started exactly once after lead-in completion")

        // Scrubbing must never trigger hits and must suspend judgment
        let hitsBeforeScrub = backend.hitSoundsFired.count
        let snap = transport.scrub(toChartTimeMs: 10600.0)
        XCTAssertTrue(snap.judgmentSuspended)
        XCTAssertEqual(backend.hitSoundsFired.count, hitsBeforeScrub)
    }

    #if canImport(AVFoundation)
    func testStbVorbisOggDecoderLinksAndHandlesRealAndInvalidFiles() async throws {
        let decoder = StbVorbisOggDecoder()
        let tmpDir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: tmpDir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tmpDir) }

        // 1. Always runs in CI: verify CStbVorbis bridge links cleanly and rejects corrupted .ogg data
        let fakeOgg = tmpDir.appendingPathComponent("corrupt.ogg")
        let fakeOut = tmpDir.appendingPathComponent("corrupt.caf")
        try Data("NOT_A_VALID_OGG_FILE".utf8).write(to: fakeOgg)
        do {
            _ = try await decoder.decodeToPCM(sourceOggURL: fakeOgg, destinationCAFURL: fakeOut)
            XCTFail("Expected corrupt.ogg to fail decoding")
        } catch {
            // Expected error returned cleanly from CStbVorbis bridge
        }

        // 2. When workspace packs exist locally, decode a real base.ogg end-to-end into .caf
        let workspaceRoot = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent() // AudioSyncEngineTests
            .deletingLastPathComponent() // Tests
            .deletingLastPathComponent() // AudioSyncEngine
            .deletingLastPathComponent() // Packages
            .deletingLastPathComponent() // ArcPractice
            .deletingLastPathComponent() // Practice root
        let realOgg = workspaceRoot.appendingPathComponent("- Rotaeno/rotaeno_vulcanus/base.ogg")
        guard FileManager.default.fileExists(atPath: realOgg.path) else { return }

        let realOut = tmpDir.appendingPathComponent("vulcanus.caf")
        let meta = try await decoder.decodeToPCM(sourceOggURL: realOgg, destinationCAFURL: realOut)
        XCTAssertEqual(meta.channels, 2)
        XCTAssertEqual(meta.sampleRate, 44100)
        XCTAssertGreaterThan(meta.durationSeconds, 160.0)
        XCTAssertGreaterThan(meta.fileSizeBytes, 1_000_000)
    }

    func testSignalsmithDoublePrecisionCascadeAndVarispeedSinc() async throws {
        let tmpDir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: tmpDir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tmpDir) }

        // Synthesize a 0.5-second 44.1kHz stereo test tone .caf (22050 frames)
        let srcURL = tmpDir.appendingPathComponent("tone.caf")
        let sr = 44100.0
        let totalFrames: AVAudioFrameCount = 22050
        let fmt = try XCTUnwrap(AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: sr, channels: 2, interleaved: false))
        let outSettings: [String: Any] = [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVSampleRateKey: sr,
            AVNumberOfChannelsKey: 2,
            AVLinearPCMBitDepthKey: 32,
            AVLinearPCMIsFloatKey: true,
            AVLinearPCMIsBigEndianKey: false,
            AVLinearPCMIsNonInterleaved: false
        ]
        do {
            let srcFile = try AVAudioFile(forWriting: srcURL, settings: outSettings, commonFormat: .pcmFormatFloat32, interleaved: false)
            let buf = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: fmt, frameCapacity: totalFrames))
            buf.frameLength = totalFrames
            for i in 0..<Int(totalFrames) {
                let t = Double(i) / sr
                buf.floatChannelData?[0][i] = Float(sin(2.0 * .pi * 440.0 * t) * 0.5)
                buf.floatChannelData?[1][i] = Float(sin(2.0 * .pi * 880.0 * t) * 0.5)
            }
            try srcFile.write(from: buf)
        }

        let renderer = SignalsmithOfflineSpeedRenderer()

        // 1. Sub-0.50x two-stage cascade pitch-preserving stretch (0.40x -> expected 55125 frames)
        let slowURL = tmpDir.appendingPathComponent("slow_040.caf")
        try await renderer.render(sourceURL: srcURL, destinationURL: slowURL, playbackRate: 0.40, preservePitch: true, onProgress: nil)
        let slowFile = try AVAudioFile(forReading: slowURL)
        XCTAssertEqual(Double(slowFile.length), Double(totalFrames) / 0.40, accuracy: 2.0)

        // 2. Fast 1.50x pitch-preserving stretch (expected 14700 frames)
        let fastURL = tmpDir.appendingPathComponent("fast_150.caf")
        try await renderer.render(sourceURL: srcURL, destinationURL: fastURL, playbackRate: 1.50, preservePitch: true, onProgress: nil)
        let fastFile = try AVAudioFile(forReading: fastURL)
        XCTAssertEqual(Double(fastFile.length), Double(totalFrames) / 1.50, accuracy: 2.0)

        // 3. 1.25x 64-tap anti-aliased Sinc Varispeed (expected 17640 frames)
        let variURL = tmpDir.appendingPathComponent("vari_125.caf")
        try await renderer.render(sourceURL: srcURL, destinationURL: variURL, playbackRate: 1.25, preservePitch: false, onProgress: nil)
        let variFile = try AVAudioFile(forReading: variURL)
        XCTAssertEqual(Double(variFile.length), Double(totalFrames) / 1.25, accuracy: 2.0)
    }
    #endif
}
