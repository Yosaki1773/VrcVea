import Foundation
import CSignalsmithDSP
#if canImport(AVFoundation)
import AVFoundation

/// Studio-grade offline speed renderer powered by MIT `Signalsmith Stretch 1.3.2` (`CSignalsmithDSP`):
/// - `preservePitch == true`: Double-precision polyphonic spectral stretch with two-stage cascade below `0.50×`,
///   `outputSeek` + `flush` zero-latency alignment, and exact `llround(sourceFrames / playbackRate)` output length.
/// - `preservePitch == false`: 64-tap Blackman-windowed Sinc anti-aliased Varispeed fractional resampler.
/// - Outputs lossless **32-bit Float PCM `.caf`** to eliminate 16-bit quantization clipping.
public struct SignalsmithOfflineSpeedRenderer: OfflineSpeedRendering {
    public init() {}

    public func render(
        sourceURL: URL,
        destinationURL: URL,
        playbackRate: Double,
        preservePitch: Bool,
        onProgress: (@Sendable (Double) -> Void)?
    ) async throws {
        try await Task.detached(priority: .userInitiated) {
            try self.renderSynchronously(
                sourceURL: sourceURL,
                destinationURL: destinationURL,
                playbackRate: playbackRate,
                preservePitch: preservePitch,
                onProgress: onProgress
            )
        }.value
    }

    private final class StreamBridgeContext {
        let sourceFile: AVAudioFile
        let outputFile: AVAudioFile
        let readBuffer: AVAudioPCMBuffer
        let writeBuffer: AVAudioPCMBuffer
        let channels: Int
        let expectedOutFrames: Int64
        let onProgress: (@Sendable (Double) -> Void)?
        var emittedFrames: Int64 = 0
        var lastPercent: Int = -1
        var failureError: Error?

        init(
            sourceFile: AVAudioFile,
            outputFile: AVAudioFile,
            readBuffer: AVAudioPCMBuffer,
            writeBuffer: AVAudioPCMBuffer,
            channels: Int,
            expectedOutFrames: Int64,
            onProgress: (@Sendable (Double) -> Void)?
        ) {
            self.sourceFile = sourceFile
            self.outputFile = outputFile
            self.readBuffer = readBuffer
            self.writeBuffer = writeBuffer
            self.channels = channels
            self.expectedOutFrames = max(1, expectedOutFrames)
            self.onProgress = onProgress
        }
    }

    private func renderSynchronously(
        sourceURL: URL,
        destinationURL: URL,
        playbackRate: Double,
        preservePitch: Bool,
        onProgress: (@Sendable (Double) -> Void)?
    ) throws {
        let sourceFile = try AVAudioFile(forReading: sourceURL, commonFormat: .pcmFormatFloat32, interleaved: true)
        let format = sourceFile.processingFormat
        let sampleRate = Int(round(format.sampleRate))
        let channels = Int(format.channelCount)
        let sourceFrames = Int64(sourceFile.length)
        guard sourceFrames > 0, channels >= 1, channels <= 8 else {
            throw AudioDecodeError.renderFailed("Invalid source audio format for Signalsmith DSP.")
        }

        let expectedOutFrames = Int64((Double(sourceFrames) / playbackRate).rounded())

        // Write 32-bit Float linear PCM .caf to preserve full dynamic range without clipping
        let outputSettings: [String: Any] = [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVSampleRateKey: format.sampleRate,
            AVNumberOfChannelsKey: channels,
            AVLinearPCMBitDepthKey: 32,
            AVLinearPCMIsFloatKey: true,
            AVLinearPCMIsBigEndianKey: false,
            AVLinearPCMIsNonInterleaved: false
        ]
        let outputFile = try AVAudioFile(
            forWriting: destinationURL,
            settings: outputSettings,
            commonFormat: .pcmFormatFloat32,
            interleaved: true
        )

        let maxChunk: AVAudioFrameCount = 16384
        guard let readBuf = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: maxChunk),
              let writeBuf = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: maxChunk) else {
            throw AudioDecodeError.renderFailed("Failed to allocate interleaved Float32 DSP buffers.")
        }

        let bridge = StreamBridgeContext(
            sourceFile: sourceFile,
            outputFile: outputFile,
            readBuffer: readBuf,
            writeBuffer: writeBuf,
            channels: channels,
            expectedOutFrames: expectedOutFrames,
            onProgress: onProgress
        )

        let readCallback: ArcAudioReadCallback = { rawCtx, outPtr, maxFrames in
            guard let rawCtx, let outPtr, maxFrames > 0 else { return -1 }
            let ctx = Unmanaged<StreamBridgeContext>.fromOpaque(rawCtx).takeUnretainedValue()
            if Task.isCancelled { return -2 }
            let remaining = ctx.sourceFile.length - ctx.sourceFile.framePosition
            if remaining <= 0 { return 0 }
            let toRead = AVAudioFrameCount(min(Int64(maxFrames), min(Int64(ctx.readBuffer.frameCapacity), remaining)))
            do {
                try ctx.sourceFile.read(into: ctx.readBuffer, frameCount: toRead)
                let got = Int(ctx.readBuffer.frameLength)
                if got > 0, let src = ctx.readBuffer.floatChannelData?[0] {
                    outPtr.update(from: src, count: got * ctx.channels)
                }
                return Int32(got)
            } catch {
                ctx.failureError = error
                return -3
            }
        }

        let writeCallback: ArcAudioWriteCallback = { rawCtx, inPtr, frameCount in
            guard let rawCtx, let inPtr, frameCount >= 0 else { return -1 }
            if frameCount == 0 { return 0 }
            let ctx = Unmanaged<StreamBridgeContext>.fromOpaque(rawCtx).takeUnretainedValue()
            if Task.isCancelled { return -2 }
            var offsetFrames = 0
            let totalFrames = Int(frameCount)
            let cap = Int(ctx.writeBuffer.frameCapacity)
            while offsetFrames < totalFrames {
                let chunk = min(cap, totalFrames - offsetFrames)
                ctx.writeBuffer.frameLength = AVAudioFrameCount(chunk)
                if let dst = ctx.writeBuffer.floatChannelData?[0] {
                    dst.update(from: inPtr.advanced(by: offsetFrames * ctx.channels), count: chunk * ctx.channels)
                }
                do {
                    try ctx.outputFile.write(from: ctx.writeBuffer)
                } catch {
                    ctx.failureError = error
                    return -4
                }
                offsetFrames += chunk
                ctx.emittedFrames += Int64(chunk)
            }
            let pct = min(100, Int((Double(ctx.emittedFrames) / Double(ctx.expectedOutFrames)) * 100.0))
            if pct != ctx.lastPercent {
                ctx.lastPercent = pct
                ctx.onProgress?(Double(pct) / 100.0)
            }
            return 0
        }

        var emitted: Int64 = 0
        let status: Int32 = withExtendedLifetime(bridge) {
            let opaqueCtx = Unmanaged.passUnretained(bridge).toOpaque()
            return arc_signalsmith_render_stream(
                Int32(sampleRate),
                Int32(channels),
                playbackRate,
                preservePitch ? 1 : 0,
                readCallback,
                writeCallback,
                opaqueCtx,
                &emitted
            )
        }

        try Task.checkCancellation()
        if let err = bridge.failureError {
            throw err
        }
        guard status == 0, abs(emitted - expectedOutFrames) <= 2 else {
            throw AudioDecodeError.renderFailed(
                "Signalsmith DSP render failed (status=\(status), emitted=\(emitted), expected=\(expectedOutFrames))"
            )
        }
        onProgress?(1.0)
    }
}

/// Fallback Apple `AVAudioEngine` offline renderer.
public struct AVAudioOfflineSpeedRenderer: OfflineSpeedRendering {
    /// TimePitch overlap factor (`3.0 ... 32.0`). `32.0` yields highest transient & harmonic clarity.
    public let timePitchOverlap: Float
    public let renderChunkFrames: AVAudioFrameCount

    public init(timePitchOverlap: Float = 32.0, renderChunkFrames: AVAudioFrameCount = 4096) {
        self.timePitchOverlap = min(max(timePitchOverlap, 3.0), 32.0)
        self.renderChunkFrames = renderChunkFrames
    }

    public func render(
        sourceURL: URL,
        destinationURL: URL,
        playbackRate: Double,
        preservePitch: Bool,
        onProgress: (@Sendable (Double) -> Void)?
    ) async throws {
        try await Task.detached(priority: .userInitiated) {
            try self.renderSynchronously(
                sourceURL: sourceURL,
                destinationURL: destinationURL,
                playbackRate: playbackRate,
                preservePitch: preservePitch,
                onProgress: onProgress
            )
        }.value
    }

    private func renderSynchronously(
        sourceURL: URL,
        destinationURL: URL,
        playbackRate: Double,
        preservePitch: Bool,
        onProgress: (@Sendable (Double) -> Void)?
    ) throws {
        let sourceFile = try AVAudioFile(forReading: sourceURL)
        let format = sourceFile.processingFormat
        let sourceLength = sourceFile.length
        guard sourceLength > 0, playbackRate > 0 else {
            throw AudioDecodeError.renderFailed("Empty source audio or invalid playback rate.")
        }

        let engine = AVAudioEngine()
        let player = AVAudioPlayerNode()
        engine.attach(player)

        if preservePitch {
            let timePitch = AVAudioUnitTimePitch()
            timePitch.rate = Float(playbackRate)
            timePitch.pitch = 0.0
            timePitch.overlap = timePitchOverlap
            engine.attach(timePitch)
            engine.connect(player, to: timePitch, format: format)
            engine.connect(timePitch, to: engine.mainMixerNode, format: format)
        } else {
            let varispeed = AVAudioUnitVarispeed()
            varispeed.rate = Float(playbackRate)
            engine.attach(varispeed)
            engine.connect(player, to: varispeed, format: format)
            engine.connect(varispeed, to: engine.mainMixerNode, format: format)
        }

        try engine.enableManualRenderingMode(
            .offline,
            format: format,
            maximumFrameCount: renderChunkFrames
        )

        try engine.start()
        defer { engine.stop() }

        player.scheduleFile(sourceFile, at: nil)
        player.play()

        let expectedOutputFrames = AVAudioFramePosition(ceil(Double(sourceLength) / playbackRate))
        let outputSettings: [String: Any] = [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVSampleRateKey: format.sampleRate,
            AVNumberOfChannelsKey: format.channelCount,
            AVLinearPCMBitDepthKey: 16,
            AVLinearPCMIsFloatKey: false,
            AVLinearPCMIsBigEndianKey: false,
            AVLinearPCMIsNonInterleaved: false
        ]
        let outputFile = try AVAudioFile(
            forWriting: destinationURL,
            settings: outputSettings,
            commonFormat: format.commonFormat,
            interleaved: format.isInterleaved
        )

        guard let buffer = AVAudioPCMBuffer(pcmFormat: engine.manualRenderingFormat, frameCapacity: renderChunkFrames) else {
            throw AudioDecodeError.renderFailed("Unable to allocate offline PCM render buffer.")
        }

        var renderedFrames: AVAudioFramePosition = 0
        var lastReportedPercent = -1

        while renderedFrames < expectedOutputFrames {
            try Task.checkCancellation()
            let remaining = AVAudioFrameCount(min(AVAudioFramePosition(renderChunkFrames), expectedOutputFrames - renderedFrames))
            let status = try engine.renderOffline(remaining, to: buffer)

            switch status {
            case .success:
                try outputFile.write(from: buffer)
                renderedFrames += AVAudioFramePosition(buffer.frameLength)
                let pct = Int((Double(renderedFrames) / Double(max(1, expectedOutputFrames))) * 100.0)
                if pct != lastReportedPercent {
                    lastReportedPercent = pct
                    onProgress?(min(Double(pct) / 100.0, 1.0))
                }
            case .insufficientDataFromInputNode:
                break
            case .cannotDoInCurrentContext:
                continue
            case .error:
                throw AudioDecodeError.renderFailed("AVAudioEngine manual render returned .error")
            @unknown default:
                throw AudioDecodeError.renderFailed("Unknown AVAudioEngine manual render status")
            }
        }

        onProgress?(1.0)
    }
}
#endif
