import Foundation
import CStbVorbis

#if canImport(AVFoundation)
import AVFoundation

/// Production Ogg Vorbis (`.ogg`) decoder powered by vendored public-domain `stb_vorbis` (`CStbVorbis`).
/// Streams decoded planar Float32 frames directly into a linear-PCM `.caf` file with < 256 KB memory overhead,
/// enabling native iOS playback (`1.00×` lossless bypass) and high-quality offline speed-shifted caching.
public struct StbVorbisOggDecoder: OggVorbisDecoding {
    public let chunkFrames: AVAudioFrameCount

    public init(chunkFrames: AVAudioFrameCount = 8192) {
        self.chunkFrames = max(1024, chunkFrames)
    }

    public func decodeToPCM(sourceOggURL: URL, destinationCAFURL: URL) async throws -> AudioFileMetadata {
        try await Task.detached(priority: .userInitiated) {
            try self.decodeSynchronously(sourceOggURL: sourceOggURL, destinationCAFURL: destinationCAFURL)
        }.value
    }

    private func decodeSynchronously(sourceOggURL: URL, destinationCAFURL: URL) throws -> AudioFileMetadata {
        guard FileManager.default.fileExists(atPath: sourceOggURL.path) else {
            throw AudioDecodeError.fileNotFound(sourceOggURL)
        }

        var info = ArcVorbisInfo(channels: 0, sample_rate: 0, total_frames: 0)
        var openError: Int32 = 0

        guard let stream = sourceOggURL.path.withCString({ cPath in
            arc_vorbis_open_file(cPath, &info, &openError)
        }) else {
            throw AudioDecodeError.renderFailed("stb_vorbis failed to open \(sourceOggURL.lastPathComponent) (code \(openError))")
        }
        defer { arc_vorbis_close(stream) }

        let channels = Int(info.channels)
        let sampleRate = Double(info.sample_rate)
        guard channels > 0, sampleRate > 0 else {
            throw AudioDecodeError.invalidOggVorbisHeader(sourceOggURL)
        }

        guard let processingFormat = AVAudioFormat(
            commonFormat: .pcmFormatFloat32,
            sampleRate: sampleRate,
            channels: AVAudioChannelCount(channels),
            interleaved: false
        ) else {
            throw AudioDecodeError.renderFailed("Failed to construct AVAudioFormat (\(channels)ch @ \(sampleRate)Hz)")
        }

        let outputSettings: [String: Any] = [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVSampleRateKey: sampleRate,
            AVNumberOfChannelsKey: channels,
            AVLinearPCMBitDepthKey: 16,
            AVLinearPCMIsFloatKey: false,
            AVLinearPCMIsBigEndianKey: false,
            AVLinearPCMIsNonInterleaved: false
        ]

        let outputFile = try AVAudioFile(
            forWriting: destinationCAFURL,
            settings: outputSettings,
            commonFormat: .pcmFormatFloat32,
            interleaved: false
        )

        guard let pcmBuffer = AVAudioPCMBuffer(pcmFormat: processingFormat, frameCapacity: chunkFrames),
              let floatChannelData = pcmBuffer.floatChannelData else {
            throw AudioDecodeError.renderFailed("Failed to allocate streaming PCM decode buffer.")
        }

        var channelPointers: [UnsafeMutablePointer<Float>?] = (0..<channels).map { floatChannelData[$0] }
        var totalDecodedFrames: Int64 = 0

        while true {
            try Task.checkCancellation()
            let framesRead = Int(
                arc_vorbis_read_float_planar(
                    stream,
                    Int32(channels),
                    &channelPointers,
                    Int32(chunkFrames)
                )
            )
            if framesRead <= 0 {
                break
            }
            pcmBuffer.frameLength = AVAudioFrameCount(framesRead)
            try outputFile.write(from: pcmBuffer)
            totalDecodedFrames += Int64(framesRead)
        }

        let fileSize = (try? FileManager.default.attributesOfItem(atPath: destinationCAFURL.path)[.size] as? NSNumber)?.int64Value ?? 0
        let durationSec = Double(totalDecodedFrames) / sampleRate

        return AudioFileMetadata(
            format: .caf,
            channels: channels,
            sampleRate: Int(sampleRate),
            durationSeconds: durationSec,
            fileSizeBytes: fileSize
        )
    }
}
#endif
