import Foundation

public enum AudioContainerFormat: String, Equatable, Sendable {
    case oggVorbis = "ogg"
    case wav = "wav"
    case m4a = "m4a"
    case mp3 = "mp3"
    case caf = "caf"
    case aiff = "aiff"
    case unknown = "unknown"

    /// Formats directly playable by iOS `AVAudioFile` / `AVAudioEngine` without a third-party decoder.
    public var isNativelyPlayableOnApple: Bool {
        switch self {
        case .wav, .m4a, .mp3, .caf, .aiff:
            return true
        case .oggVorbis, .unknown:
            return false
        }
    }

    public static func detect(url: URL) -> AudioContainerFormat {
        switch url.pathExtension.lowercased() {
        case "ogg": return .oggVorbis
        case "wav": return .wav
        case "m4a", "aac", "mp4": return .m4a
        case "mp3": return .mp3
        case "caf": return .caf
        case "aif", "aiff": return .aiff
        default: return .unknown
        }
    }
}

public struct AudioFileMetadata: Equatable, Sendable {
    public let format: AudioContainerFormat
    public let channels: Int
    public let sampleRate: Int
    public let durationSeconds: Double
    public let fileSizeBytes: Int64

    public init(
        format: AudioContainerFormat,
        channels: Int,
        sampleRate: Int,
        durationSeconds: Double,
        fileSizeBytes: Int64
    ) {
        self.format = format
        self.channels = channels
        self.sampleRate = sampleRate
        self.durationSeconds = durationSeconds
        self.fileSizeBytes = fileSizeBytes
    }
}

public enum AudioDecodeError: Error, LocalizedError, Sendable {
    case fileNotFound(URL)
    case invalidOggVorbisHeader(URL)
    case unsupportedFormat(AudioContainerFormat)
    case missingOggDecoderBackend
    case renderFailed(String)

    public var errorDescription: String? {
        switch self {
        case .fileNotFound(let url):
            return "Audio file not found: \(url.lastPathComponent)"
        case .invalidOggVorbisHeader(let url):
            return "Invalid Ogg Vorbis header in \(url.lastPathComponent)"
        case .unsupportedFormat(let fmt):
            return "Unsupported audio format: \(fmt.rawValue)"
        case .missingOggDecoderBackend:
            return "No Ogg Vorbis decoder backend configured (wire stb_vorbis or libvorbis)."
        case .renderFailed(let msg):
            return "Offline audio rendering failed: \(msg)"
        }
    }
}

/// Pure-Swift binary inspector for Ogg Vorbis (`.ogg`) files.
/// Validates the Vorbis identification header and extracts channel count, sample rate,
/// and exact duration from the final `OggS` page granule position without external libraries.
public enum OggVorbisInspector {
    private static let vorbisMagic: [UInt8] = [0x01, 0x76, 0x6F, 0x72, 0x62, 0x69, 0x73] // "\x01vorbis"
    private static let oggsMagic: [UInt8] = [0x4F, 0x67, 0x67, 0x53]                     // "OggS"

    public static func inspect(url: URL) throws -> AudioFileMetadata {
        guard FileManager.default.fileExists(atPath: url.path) else {
            throw AudioDecodeError.fileNotFound(url)
        }
        let data = try Data(contentsOf: url, options: .mappedIfSafe)
        let meta = try inspect(data: data, sourceURL: url)
        return meta
    }

    public static func inspect(data: Data, sourceURL: URL) throws -> AudioFileMetadata {
        guard data.count >= 64,
              data[0] == oggsMagic[0], data[1] == oggsMagic[1],
              data[2] == oggsMagic[2], data[3] == oggsMagic[3] else {
            throw AudioDecodeError.invalidOggVorbisHeader(sourceURL)
        }

        // Locate `\x01vorbis` inside the initial header region (first 4 KB)
        let searchLimit = min(data.count, 4096)
        guard let vorbisRange = data.range(of: Data(vorbisMagic), in: 0..<searchLimit) else {
            throw AudioDecodeError.invalidOggVorbisHeader(sourceURL)
        }
        let headerOffset = vorbisRange.upperBound
        guard headerOffset + 9 <= data.count else {
            throw AudioDecodeError.invalidOggVorbisHeader(sourceURL)
        }

        let version = readUInt32LE(data, at: headerOffset)
        guard version == 0 else {
            throw AudioDecodeError.invalidOggVorbisHeader(sourceURL)
        }
        let channels = Int(data[headerOffset + 4])
        let sampleRate = Int(readUInt32LE(data, at: headerOffset + 5))
        guard channels > 0, sampleRate > 0 else {
            throw AudioDecodeError.invalidOggVorbisHeader(sourceURL)
        }

        // Search backwards from tail (last 65 KB covers max Ogg page size) for final `OggS` page granule
        let tailStart = max(0, data.count - 65536)
        var granule: UInt64 = 0
        if let lastPage = data.range(of: Data(oggsMagic), options: .backwards, in: tailStart..<data.count),
           lastPage.lowerBound + 14 <= data.count {
            let rawGranule = readUInt64LE(data, at: lastPage.lowerBound + 6)
            if rawGranule != UInt64.max {
                granule = rawGranule
            }
        }

        let duration = Double(granule) / Double(sampleRate)
        return AudioFileMetadata(
            format: .oggVorbis,
            channels: channels,
            sampleRate: sampleRate,
            durationSeconds: duration,
            fileSizeBytes: Int64(data.count)
        )
    }

    private static func readUInt32LE(_ data: Data, at offset: Int) -> UInt32 {
        UInt32(data[offset])
            | (UInt32(data[offset + 1]) << 8)
            | (UInt32(data[offset + 2]) << 16)
            | (UInt32(data[offset + 3]) << 24)
    }

    private static func readUInt64LE(_ data: Data, at offset: Int) -> UInt64 {
        let lo = UInt64(readUInt32LE(data, at: offset))
        let hi = UInt64(readUInt32LE(data, at: offset + 4))
        return lo | (hi << 32)
    }
}

/// Pluggable decoder interface for converting `.ogg` (Ogg Vorbis) into native CoreAudio PCM (`.caf` / `.wav`).
/// Wire an `stb_vorbis` or `libogg/libvorbis` C target implementation in the iOS app target.
public protocol OggVorbisDecoding: Sendable {
    func decodeToPCM(sourceOggURL: URL, destinationCAFURL: URL) async throws -> AudioFileMetadata
}
