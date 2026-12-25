import Foundation

public enum HitSoundKind: Equatable, Hashable, Sendable {
    case tap
    case skyTap
    case arcTick
    case custom(String)
}

/// Abstract playback backend so `PracticeTransportController` can drive real `AVAudioEngine` on iOS/macOS
/// and a deterministic mock backend in unit tests.
public protocol AudioPlaybackBackend: AnyObject {
    var hardwareOutputLatencyMs: Double { get }
    var isPlaying: Bool { get }
    var loadedAssetURL: URL? { get }

    func load(audioURL: URL) throws
    /// Starts playback once from `audioBufferMs` (may be negative if chart starts before audio frame 0).
    func play(fromAudioBufferMs audioBufferMs: Double) throws
    func stop()
    /// Low-frequency drift check query ONLY — never called per-frame by `HighRefreshClock`.
    func queryCurrentAudioBufferMs() -> Double?
    func playHitSound(_ kind: HitSoundKind)
}

#if canImport(AVFoundation)
import AVFoundation

/// Native iOS/macOS `AVAudioEngine` playback backend with:
/// - Ultra-low-latency 5ms `AVAudioSession` buffer setup on iOS
/// - Built-in zero-copyright `ProceduralHitSoundSynthesizer` preloaded out of the box (`tap`, `skyTap`, `arcTick`)
/// - Optional custom `.wav` skin override support via `preloadHitSound(_:fileURL:)`
public final class AVAudioPlaybackBackend: AudioPlaybackBackend {
    private let engine = AVAudioEngine()
    private let musicPlayer = AVAudioPlayerNode()
    private let hitSoundPool: [AVAudioPlayerNode]
    private let hitPoolFormat: AVAudioFormat
    private var hitSoundBuffers: [HitSoundKind: AVAudioPCMBuffer] = [:]
    private var nextHitNodeIndex = 0

    private var currentFile: AVAudioFile?
    public private(set) var loadedAssetURL: URL?
    public private(set) var isPlaying: Bool = false

    private var scheduledStartFrame: AVAudioFramePosition = 0
    private var scheduledLeadDelaySeconds: Double = 0.0
    private var sampleRate: Double = 44100.0

    public init(hitSoundPolyphony: Int = 10, preloadDefaultSFX: Bool = true) {
        let poolFmt = AVAudioFormat(standardFormatWithSampleRate: 44100.0, channels: 2)!
        self.hitPoolFormat = poolFmt
        var nodes: [AVAudioPlayerNode] = []
        nodes.reserveCapacity(max(1, hitSoundPolyphony))
        for _ in 0..<max(1, hitSoundPolyphony) {
            let node = AVAudioPlayerNode()
            engine.attach(node)
            engine.connect(node, to: engine.mainMixerNode, format: poolFmt)
            nodes.append(node)
        }
        self.hitSoundPool = nodes
        engine.attach(musicPlayer)
        Self.configureLowLatencyAudioSession()

        if preloadDefaultSFX {
            preloadDefaultSynthesizedHitSounds()
        }
    }

    public static func configureLowLatencyAudioSession() {
        #if os(iOS)
        let session = AVAudioSession.sharedInstance()
        try? session.setCategory(.playback, mode: .default, options: [.mixWithOthers])
        // Request ~5ms IO buffer (~220 frames @ 44.1kHz) for crisp touch-to-sound hit feel
        try? session.setPreferredIOBufferDuration(0.005)
        try? session.setActive(true)
        #endif
    }

    public var hardwareOutputLatencyMs: Double {
        #if os(iOS)
        return AVAudioSession.sharedInstance().outputLatency * 1000.0
        #else
        return 0.0
        #endif
    }

    /// Synthesizes crisp, zero-copyright default hit SFX (`tap`, `skyTap`, `arcTick`) directly into memory.
    public func preloadDefaultSynthesizedHitSounds() {
        let format = hitPoolFormat
        if let tapBuf = Self.synthesizeTapBuffer(format: format) {
            hitSoundBuffers[.tap] = tapBuf
        }
        if let skyBuf = Self.synthesizeSkyTapBuffer(format: format) {
            hitSoundBuffers[.skyTap] = skyBuf
        }
        if let tickBuf = Self.synthesizeArcTickBuffer(format: format) {
            hitSoundBuffers[.arcTick] = tickBuf
        }
    }

    /// Loads any external `.wav` / `.caf` / `.m4a` hit sound (including 24-bit `tap.wav`, 16-bit `arc.wav`,
    /// or per-chart custom `arc` SFX) and converts it cleanly to the unified 44.1kHz stereo Float32 pool format.
    public func preloadHitSound(_ kind: HitSoundKind, fileURL: URL) throws {
        let file = try AVAudioFile(forReading: fileURL)
        let srcFormat = file.processingFormat
        guard let srcBuffer = AVAudioPCMBuffer(
            pcmFormat: srcFormat,
            frameCapacity: AVAudioFrameCount(file.length)
        ) else { return }
        try file.read(into: srcBuffer)

        if srcFormat.sampleRate == hitPoolFormat.sampleRate && srcFormat.channelCount == hitPoolFormat.channelCount && srcFormat.commonFormat == hitPoolFormat.commonFormat && !srcFormat.isInterleaved {
            hitSoundBuffers[kind] = srcBuffer
            return
        }

        guard let converter = AVAudioConverter(from: srcFormat, to: hitPoolFormat) else {
            return
        }
        let ratio = hitPoolFormat.sampleRate / max(1.0, srcFormat.sampleRate)
        let outCapacity = AVAudioFrameCount(ceil(Double(srcBuffer.frameLength) * ratio)) + 128
        guard let converted = AVAudioPCMBuffer(pcmFormat: hitPoolFormat, frameCapacity: outCapacity) else {
            return
        }

        var didProvideInput = false
        var convError: NSError?
        converter.convert(to: converted, error: &convError) { _, outStatus in
            if didProvideInput {
                outStatus.pointee = .endOfStream
                return nil
            }
            didProvideInput = true
            outStatus.pointee = .haveData
            return srcBuffer
        }
        if convError == nil && converted.frameLength > 0 {
            hitSoundBuffers[kind] = converted
        }
    }

    public func load(audioURL: URL) throws {
        stop()
        let file = try AVAudioFile(forReading: audioURL)
        self.currentFile = file
        self.loadedAssetURL = audioURL
        self.sampleRate = file.processingFormat.sampleRate

        engine.disconnectNodeOutput(musicPlayer)
        engine.connect(musicPlayer, to: engine.mainMixerNode, format: file.processingFormat)
        if !engine.isRunning {
            try engine.start()
        }
    }

    public func play(fromAudioBufferMs audioBufferMs: Double) throws {
        guard let file = currentFile else { return }
        if !engine.isRunning {
            try engine.start()
        }
        musicPlayer.stop()

        let totalFrames = file.length
        if audioBufferMs >= 0.0 {
            let startFrame = AVAudioFramePosition(round((audioBufferMs / 1000.0) * sampleRate))
            guard startFrame < totalFrames else {
                isPlaying = false
                return
            }
            let remainingFrames = AVAudioFrameCount(totalFrames - startFrame)
            scheduledStartFrame = startFrame
            scheduledLeadDelaySeconds = 0.0
            musicPlayer.scheduleSegment(
                file,
                startingFrame: startFrame,
                frameCount: remainingFrames,
                at: nil
            )
            musicPlayer.play()
        } else {
            let delaySec = -audioBufferMs / 1000.0
            scheduledStartFrame = 0
            scheduledLeadDelaySeconds = delaySec
            musicPlayer.scheduleFile(file, at: nil)
            if let lastRender = musicPlayer.lastRenderTime, lastRender.isSampleTimeValid {
                let futureSampleTime = lastRender.sampleTime + AVAudioFramePosition(round(delaySec * sampleRate))
                let futureTime = AVAudioTime(sampleTime: futureSampleTime, atRate: sampleRate)
                musicPlayer.play(at: futureTime)
            } else {
                musicPlayer.play()
            }
        }
        isPlaying = true
    }

    public func stop() {
        if musicPlayer.isPlaying {
            musicPlayer.stop()
        }
        isPlaying = false
    }

    public func queryCurrentAudioBufferMs() -> Double? {
        guard isPlaying,
              let nodeTime = musicPlayer.lastRenderTime,
              let playerTime = musicPlayer.playerTime(forNodeTime: nodeTime),
              playerTime.sampleRate > 0 else {
            return nil
        }
        let currentFrame = Double(scheduledStartFrame + playerTime.sampleTime)
        return (currentFrame / playerTime.sampleRate) * 1000.0 - scheduledLeadDelaySeconds * 1000.0
    }

    public func playHitSound(_ kind: HitSoundKind) {
        let resolvedBuffer: AVAudioPCMBuffer?
        if let direct = hitSoundBuffers[kind] {
            resolvedBuffer = direct
        } else if case .custom = kind {
            resolvedBuffer = hitSoundBuffers[.skyTap]
        } else {
            resolvedBuffer = nil
        }
        guard let buffer = resolvedBuffer, !hitSoundPool.isEmpty else { return }
        if !engine.isRunning {
            try? engine.start()
        }
        let node = hitSoundPool[nextHitNodeIndex]
        nextHitNodeIndex = (nextHitNodeIndex + 1) % hitSoundPool.count
        node.scheduleBuffer(buffer, at: nil, options: .interrupts)
        if !node.isPlaying {
            node.play()
        }
    }

    // MARK: - Procedural Zero-Copyright Hit Sound Synthesis

    /// Ground Tap: punchy drum thump (165Hz->58Hz sweep) + woody rim click (1.85kHz & 3.5kHz).
    private static func synthesizeTapBuffer(format: AVAudioFormat) -> AVAudioPCMBuffer? {
        let sr = format.sampleRate
        let frames = AVAudioFrameCount(sr * 0.065)
        guard let buf = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames),
              let chData = buf.floatChannelData else { return nil }
        buf.frameLength = frames
        var phase = 0.0
        for i in 0..<Int(frames) {
            let t = Double(i) / sr
            let bodyFreq = 58.0 + 110.0 * exp(-t * 95.0)
            phase += 2.0 * .pi * bodyFreq / sr
            let body = sin(phase) * exp(-t * 48.0) * 0.68
            let click = (sin(2.0 * .pi * 1850.0 * t) * 0.36 + sin(2.0 * .pi * 3520.0 * t) * 0.22) * exp(-t * 260.0)
            let sample = Float(tanh((body + click) * 1.15) * 0.72)
            for c in 0..<Int(format.channelCount) {
                chData[c][i] = sample
            }
        }
        return buf
    }

    /// Sky ArcTap: crystalline glass chime (2.72kHz + 4.08kHz + 6.12kHz) with crisp attack transient.
    private static func synthesizeSkyTapBuffer(format: AVAudioFormat) -> AVAudioPCMBuffer? {
        let sr = format.sampleRate
        let frames = AVAudioFrameCount(sr * 0.085)
        guard let buf = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames),
              let chData = buf.floatChannelData else { return nil }
        buf.frameLength = frames
        for i in 0..<Int(frames) {
            let t = Double(i) / sr
            let chime = (
                sin(2.0 * .pi * 2720.0 * t) * 0.45 +
                sin(2.0 * .pi * 4085.0 * t) * 0.32 +
                sin(2.0 * .pi * 6130.0 * t) * 0.18
            ) * exp(-t * 58.0)
            let attack = sin(2.0 * .pi * 1360.0 * t) * exp(-t * 220.0) * 0.30
            let sample = Float(tanh((chime + attack) * 1.1) * 0.68)
            for c in 0..<Int(format.channelCount) {
                chData[c][i] = sample
            }
        }
        return buf
    }

    /// Hold / Arc Tick: subtle short tactile pulse.
    private static func synthesizeArcTickBuffer(format: AVAudioFormat) -> AVAudioPCMBuffer? {
        let sr = format.sampleRate
        let frames = AVAudioFrameCount(sr * 0.014)
        guard let buf = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames),
              let chData = buf.floatChannelData else { return nil }
        buf.frameLength = frames
        for i in 0..<Int(frames) {
            let t = Double(i) / sr
            let sample = Float(sin(2.0 * .pi * 1480.0 * t) * exp(-t * 320.0) * 0.22)
            for c in 0..<Int(format.channelCount) {
                chData[c][i] = sample
            }
        }
        return buf
    }
}
#endif
