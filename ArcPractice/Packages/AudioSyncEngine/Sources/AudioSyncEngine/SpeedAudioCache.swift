import Foundation
import ChartCore

public struct SpeedAudioCacheKey: Hashable, Sendable {
    public let sourceFingerprint: String
    public let rateCenti: Int
    public let preservePitch: Bool

    public init(sourceFingerprint: String, rateCenti: Int, preservePitch: Bool) {
        self.sourceFingerprint = sourceFingerprint
        self.rateCenti = rateCenti
        self.preservePitch = preservePitch
    }

    public var fileName: String {
        let mode = preservePitch ? "keepPitch" : "varispeed"
        return "hqv2_\(sourceFingerprint)_r\(rateCenti)_\(mode).caf"
    }
}

public enum ResolvedAudioAsset: Equatable, Sendable {
    /// 1.00× direct playback of the original natively playable audio file (zero transcoding, zero cache).
    case directOriginal(url: URL)
    /// 1.00× lossless PCM decoded from `.ogg` without any time-stretch or pitch DSP.
    case decodedOriginalPCM(url: URL)
    /// Pre-rendered high-quality speed-shifted audio cached on disk (`.caf`).
    case speedCached(url: URL, rateCenti: Int, preservePitch: Bool)

    public var playbackURL: URL {
        switch self {
        case .directOriginal(let url),
             .decodedOriginalPCM(let url),
             .speedCached(let url, _, _):
            return url
        }
    }

    /// True when the resolved file already has playback speed baked into its samples.
    public var isPreRenderedSpeedFile: Bool {
        if case .speedCached = self { return true }
        return false
    }
}

public protocol OfflineSpeedRendering: Sendable {
    /// Renders `sourcePCMCompatibleURL` into `destinationURL` (`.caf`) at `playbackRate`
    /// with either pitch preservation (`preservePitch == true`) or Varispeed (`preservePitch == false`).
    func render(
        sourceURL: URL,
        destinationURL: URL,
        playbackRate: Double,
        preservePitch: Bool,
        onProgress: (@Sendable (Double) -> Void)?
    ) async throws
}

/// Manages disk caching for decoded `.ogg` files and speed-shifted `.caf` files.
///
/// Guarantees:
/// - `1.00×` natively playable files bypass caching and play directly from `sourceURL`.
/// - Concurrent requests for the same `(source, rateCenti, preservePitch)` deduplicate onto one render task.
/// - Writes go to a temporary file and atomically rename on completion (crash-safe).
/// - Enforces an LRU byte limit (`maxCacheBytes`) to keep device storage bounded.
public actor SpeedAudioCacheStore {
    public let cacheDirectory: URL
    public let maxCacheBytes: Int64

    private let renderer: OfflineSpeedRendering
    private let oggDecoder: OggVorbisDecoding?
    private let fileManager = FileManager.default
    private var inFlightTasks: [String: Task<URL, Error>] = [:]

    public init(
        cacheDirectory: URL,
        maxCacheBytes: Int64 = 512 * 1024 * 1024, // 512 MB default LRU cap
        renderer: OfflineSpeedRendering,
        oggDecoder: OggVorbisDecoding? = nil
    ) {
        self.cacheDirectory = cacheDirectory
        self.maxCacheBytes = maxCacheBytes
        self.renderer = renderer
        self.oggDecoder = oggDecoder
    }

    /// Resolves the ready-to-play audio file for `sourceURL` and `speedConfig`.
    public func resolveAudio(
        sourceURL: URL,
        speedConfig: PlaybackSpeedConfig,
        onProgress: (@Sendable (Double) -> Void)? = nil
    ) async throws -> ResolvedAudioAsset {
        guard fileManager.fileExists(atPath: sourceURL.path) else {
            throw AudioDecodeError.fileNotFound(sourceURL)
        }
        try ensureCacheDirectoryExists()

        let format = AudioContainerFormat.detect(url: sourceURL)

        // 1.00× path: play original directly if natively supported (zero DSP, zero cache overhead)
        if speedConfig.isNativeOriginalSpeed {
            if format.isNativelyPlayableOnApple {
                onProgress?(1.0)
                return .directOriginal(url: sourceURL)
            }
            if format == .oggVorbis {
                let pcmURL = try await resolveDecodedOggPCM(sourceOggURL: sourceURL)
                onProgress?(1.0)
                return .decodedOriginalPCM(url: pcmURL)
            }
            throw AudioDecodeError.unsupportedFormat(format)
        }

        // Non-1.00× path: obtain PCM-readable source first (decode .ogg if needed), then render/fetch speed cache
        let renderInputURL: URL
        if format == .oggVorbis {
            renderInputURL = try await resolveDecodedOggPCM(sourceOggURL: sourceURL)
        } else if format.isNativelyPlayableOnApple {
            renderInputURL = sourceURL
        } else {
            throw AudioDecodeError.unsupportedFormat(format)
        }

        let fingerprint = try computeFingerprint(for: sourceURL)
        let key = SpeedAudioCacheKey(
            sourceFingerprint: fingerprint,
            rateCenti: speedConfig.rateCenti,
            preservePitch: speedConfig.preservePitch
        )
        let targetURL = cacheDirectory.appendingPathComponent(key.fileName)

        if fileManager.fileExists(atPath: targetURL.path) {
            touchModificationDate(targetURL)
            onProgress?(1.0)
            return .speedCached(url: targetURL, rateCenti: speedConfig.rateCenti, preservePitch: speedConfig.preservePitch)
        }

        let cachedURL = try await deduplicatedTask(id: key.fileName) { [renderer, cacheDirectory] in
            let fm = FileManager.default
            let tempURL = cacheDirectory.appendingPathComponent(".\(UUID().uuidString).tmp.caf")
            defer { try? fm.removeItem(at: tempURL) }

            try await renderer.render(
                sourceURL: renderInputURL,
                destinationURL: tempURL,
                playbackRate: speedConfig.playbackRate,
                preservePitch: speedConfig.preservePitch,
                onProgress: onProgress
            )
            try Self.atomicReplace(tempURL: tempURL, destinationURL: targetURL, fileManager: fm)
            return targetURL
        }

        evictLRUIfNeeded(excluding: Set([cachedURL.lastPathComponent]))
        return .speedCached(url: cachedURL, rateCenti: speedConfig.rateCenti, preservePitch: speedConfig.preservePitch)
    }

    public func currentCacheSizeBytes() -> Int64 {
        guard let urls = try? fileManager.contentsOfDirectory(
            at: cacheDirectory,
            includingPropertiesForKeys: [.fileSizeKey],
            options: [.skipsHiddenFiles]
        ) else {
            return 0
        }
        return urls.reduce(Int64(0)) { acc, url in
            let size = (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
            return acc + Int64(size)
        }
    }

    public func clearAllCache() throws {
        guard fileManager.fileExists(atPath: cacheDirectory.path) else { return }
        let urls = try fileManager.contentsOfDirectory(at: cacheDirectory, includingPropertiesForKeys: nil)
        for url in urls {
            try? fileManager.removeItem(at: url)
        }
    }

    // MARK: - Internal Helpers

    private func resolveDecodedOggPCM(sourceOggURL: URL) async throws -> URL {
        let fingerprint = try computeFingerprint(for: sourceOggURL)
        let pcmName = "\(fingerprint)_orig100.caf"
        let targetURL = cacheDirectory.appendingPathComponent(pcmName)
        if fileManager.fileExists(atPath: targetURL.path) {
            touchModificationDate(targetURL)
            return targetURL
        }
        guard let decoder = oggDecoder else {
            throw AudioDecodeError.missingOggDecoderBackend
        }
        let decodedURL = try await deduplicatedTask(id: pcmName) { [cacheDirectory] in
            let fm = FileManager.default
            let tempURL = cacheDirectory.appendingPathComponent(".\(UUID().uuidString).tmp.caf")
            defer { try? fm.removeItem(at: tempURL) }
            _ = try await decoder.decodeToPCM(sourceOggURL: sourceOggURL, destinationCAFURL: tempURL)
            try Self.atomicReplace(tempURL: tempURL, destinationURL: targetURL, fileManager: fm)
            return targetURL
        }
        evictLRUIfNeeded(excluding: Set([decodedURL.lastPathComponent]))
        return decodedURL
    }

    private func deduplicatedTask(id: String, operation: @escaping @Sendable () async throws -> URL) async throws -> URL {
        if let existing = inFlightTasks[id] {
            return try await existing.value
        }
        let task = Task<URL, Error> {
            try await operation()
        }
        inFlightTasks[id] = task
        defer { inFlightTasks.removeValue(forKey: id) }
        return try await task.value
    }

    private func ensureCacheDirectoryExists() throws {
        if !fileManager.fileExists(atPath: cacheDirectory.path) {
            try fileManager.createDirectory(at: cacheDirectory, withIntermediateDirectories: true)
        }
    }

    /// Fast, stable 64-bit FNV-1a fingerprint over file size + head 8KB + tail 8KB.
    private func computeFingerprint(for url: URL) throws -> String {
        let attrs = try fileManager.attributesOfItem(atPath: url.path)
        let fileSize = (attrs[.size] as? NSNumber)?.uint64Value ?? 0
        let handle = try FileHandle(forReadingFrom: url)
        defer { try? handle.close() }

        let head = (try? handle.read(upToCount: 8192)) ?? Data()
        var tail = Data()
        if fileSize > 8192 {
            try? handle.seek(toOffset: fileSize - 8192)
            tail = (try? handle.read(upToCount: 8192)) ?? Data()
        }

        var hash: UInt64 = 0xcbf29ce484222325
        func mix(_ bytes: Data) {
            for b in bytes {
                hash ^= UInt64(b)
                hash = hash &* 0x100000001b3
            }
        }
        var sizeLE = fileSize.littleEndian
        mix(Data(bytes: &sizeLE, count: MemoryLayout<UInt64>.size))
        mix(head)
        mix(tail)
        return String(format: "%016llx", hash)
    }

    private func touchModificationDate(_ url: URL) {
        try? fileManager.setAttributes([.modificationDate: Date()], ofItemAtPath: url.path)
    }

    private func evictLRUIfNeeded(excluding protectedNames: Set<String>) {
        guard maxCacheBytes > 0,
              let urls = try? fileManager.contentsOfDirectory(
                at: cacheDirectory,
                includingPropertiesForKeys: [.fileSizeKey, .contentModificationDateKey],
                options: [.skipsHiddenFiles]
              ) else {
            return
        }

        struct Entry {
            let url: URL
            let size: Int64
            let mtime: Date
        }

        var entries: [Entry] = []
        var totalBytes: Int64 = 0
        for url in urls {
            let values = try? url.resourceValues(forKeys: [.fileSizeKey, .contentModificationDateKey])
            let size = Int64(values?.fileSize ?? 0)
            let mtime = values?.contentModificationDate ?? .distantPast
            totalBytes += size
            entries.append(Entry(url: url, size: size, mtime: mtime))
        }

        guard totalBytes > maxCacheBytes else { return }

        // Evict oldest-used files first
        entries.sort { $0.mtime < $1.mtime }
        for entry in entries {
            if totalBytes <= maxCacheBytes { break }
            if protectedNames.contains(entry.url.lastPathComponent) { continue }
            if (try? fileManager.removeItem(at: entry.url)) != nil {
                totalBytes -= entry.size
            }
        }
    }

    private static func atomicReplace(tempURL: URL, destinationURL: URL, fileManager: FileManager) throws {
        if fileManager.fileExists(atPath: destinationURL.path) {
            try fileManager.removeItem(at: destinationURL)
        }
        try fileManager.moveItem(at: tempURL, to: destinationURL)
    }
}
