import Foundation
import CStbVorbis
#if canImport(AVFoundation)
import AVFoundation
#endif

/// Extracts normalized peak amplitude bins (default 1,536 bins) aligned to chart timeline coordinates
/// (`chartTimeMs = audioTimeMs + audioOffsetMs`), matching `PracticeTimeline` waveform visual behavior.
public enum AudioWaveformExtractor {
    public static let defaultBinCount = 1536

    public static func extractPeaks(
        audioURL: URL,
        chartDurationMs: Int,
        audioOffsetMs: Int,
        binCount: Int = defaultBinCount
    ) async -> [Float] {
        await Task.detached(priority: .utility) {
            extractSynchronously(
                audioURL: audioURL,
                chartDurationMs: chartDurationMs,
                audioOffsetMs: audioOffsetMs,
                binCount: max(64, binCount)
            )
        }.value
    }

    private static func extractSynchronously(
        audioURL: URL,
        chartDurationMs: Int,
        audioOffsetMs: Int,
        binCount: Int
    ) -> [Float] {
        let format = AudioContainerFormat.detect(url: audioURL)
        if format == .oggVorbis {
            return extractFromOgg(
                audioURL: audioURL,
                chartDurationMs: chartDurationMs,
                audioOffsetMs: audioOffsetMs,
                binCount: binCount
            )
        }
        #if canImport(AVFoundation)
        if format.isNativelyPlayableOnApple {
            return extractFromAVAudioFile(
                audioURL: audioURL,
                chartDurationMs: chartDurationMs,
                audioOffsetMs: audioOffsetMs,
                binCount: binCount
            )
        }
        #endif
        return []
    }

    private static func extractFromOgg(
        audioURL: URL,
        chartDurationMs: Int,
        audioOffsetMs: Int,
        binCount: Int
    ) -> [Float] {
        var info = ArcVorbisInfo(channels: 0, sample_rate: 0, total_frames: 0)
        var err: Int32 = 0
        guard let stream = audioURL.path.withCString({ arc_vorbis_open_file($0, &info, &err) }) else {
            return []
        }
        defer { arc_vorbis_close(stream) }

        let channels = Int(info.channels)
        let sr = Double(info.sample_rate)
        guard channels > 0, sr > 0 else { return [] }

        let audioDurationMs = info.total_frames > 0
            ? Int((Double(info.total_frames) / sr) * 1000.0)
            : chartDurationMs
        let totalSpanMs = Double(max(1000, max(chartDurationMs, audioDurationMs + max(0, audioOffsetMs))))

        var peaks = [Float](repeating: 0.0, count: binCount)
        let chunkFrames = 8192
        var interleaved = [Float](repeating: 0.0, count: chunkFrames * channels)
        var frameCursor: Int64 = 0

        while true {
            if Task.isCancelled { return [] }
            let got = Int(
                interleaved.withUnsafeMutableBufferPointer { buf in
                    arc_vorbis_read_float_interleaved(
                        stream,
                        Int32(channels),
                        buf.baseAddress,
                        Int32(chunkFrames * channels)
                    )
                }
            )
            if got <= 0 { break }

            // Subsample every 4th frame for rapid (<25ms) peak extraction without missing transients
            var f = 0
            while f < got {
                var peak: Float = 0.0
                let base = f * channels
                for c in 0..<channels {
                    let v = abs(interleaved[base + c])
                    if v > peak { peak = v }
                }
                let chartMs = (Double(frameCursor + Int64(f)) * 1000.0 / sr) + Double(audioOffsetMs)
                let bin = Int((chartMs / totalSpanMs) * Double(binCount))
                if bin >= 0 && bin < binCount && peak > peaks[bin] {
                    peaks[bin] = min(1.0, peak)
                }
                f += 4
            }
            frameCursor += Int64(got)
        }
        return normalizePeaks(peaks)
    }

    #if canImport(AVFoundation)
    private static func extractFromAVAudioFile(
        audioURL: URL,
        chartDurationMs: Int,
        audioOffsetMs: Int,
        binCount: Int
    ) -> [Float] {
        guard let file = try? AVAudioFile(forReading: audioURL, commonFormat: .pcmFormatFloat32, interleaved: true) else {
            return []
        }
        let fmt = file.processingFormat
        let channels = Int(fmt.channelCount)
        let sr = fmt.sampleRate
        guard channels > 0, sr > 0 else { return [] }

        let audioDurationMs = Int((Double(file.length) / sr) * 1000.0)
        let totalSpanMs = Double(max(1000, max(chartDurationMs, audioDurationMs + max(0, audioOffsetMs))))
        var peaks = [Float](repeating: 0.0, count: binCount)

        let chunk: AVAudioFrameCount = 8192
        guard let buf = AVAudioPCMBuffer(pcmFormat: fmt, frameCapacity: chunk) else { return [] }
        var frameCursor: Int64 = 0

        while file.framePosition < file.length {
            if Task.isCancelled { return [] }
            let remaining = AVAudioFrameCount(min(Int64(chunk), file.length - file.framePosition))
            guard (try? file.read(into: buf, frameCount: remaining)) != nil else { break }
            let got = Int(buf.frameLength)
            if got <= 0 { break }
            if let data = buf.floatChannelData?[0] {
                var f = 0
                while f < got {
                    var peak: Float = 0.0
                    let base = f * channels
                    for c in 0..<channels {
                        let v = abs(data[base + c])
                        if v > peak { peak = v }
                    }
                    let chartMs = (Double(frameCursor + Int64(f)) * 1000.0 / sr) + Double(audioOffsetMs)
                    let bin = Int((chartMs / totalSpanMs) * Double(binCount))
                    if bin >= 0 && bin < binCount && peak > peaks[bin] {
                        peaks[bin] = min(1.0, peak)
                    }
                    f += 4
                }
            }
            frameCursor += Int64(got)
        }
        return normalizePeaks(peaks)
    }
    #endif

    private static func normalizePeaks(_ raw: [Float]) -> [Float] {
        guard let maxPeak = raw.max(), maxPeak > 0.001 else { return raw }
        let inv = 1.0 / maxPeak
        return raw.map { min(1.0, $0 * inv) }
    }
}
