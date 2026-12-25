import Foundation
import ChartCore
import AudioSyncEngine

public protocol ZipExtracting: Sendable {
    func extractZip(at archiveURL: URL, to destinationDirectory: URL) throws
}

public struct ZipImportValidationReport: Equatable, Sendable {
    public let songID: String
    public let affFiles: [String]
    public let audioFile: String
    public let jacketFiles: [String]
    public let backgroundName: String
    public let preservedExistingMetadata: Bool
    public let warnings: [String]
}

public enum ZipChartImportError: Error, LocalizedError, Sendable {
    case unsafeArchivePath(String)
    case missingAFFCharts
    case invalidAFFChart(fileName: String, reason: String)
    case missingAudioFile
    case invalidAudioFile(fileName: String, reason: String)
    case missingJacketImage
    case invalidJacketImage(fileName: String)
    case invalidBackgroundName(String)

    public var errorDescription: String? {
        switch self {
        case .unsafeArchivePath(let path):
            return "Blocked unsafe ZIP entry path: \(path)"
        case .missingAFFCharts:
            return "ZIP archive contains no valid .aff chart files (e.g. 0.aff, 2.aff, 4.aff)."
        case let .invalidAFFChart(fileName, reason):
            return "Chart '\(fileName)' failed AFF validation: \(reason)"
        case .missingAudioFile:
            return "ZIP archive is missing music file (base.ogg / base.wav / base.mp3 / base.m4a)."
        case let .invalidAudioFile(fileName, reason):
            return "Audio file '\(fileName)' failed validation: \(reason)"
        case .missingJacketImage:
            return "ZIP archive is missing jacket image (1080_base.jpg / base.jpg / base.png)."
        case .invalidJacketImage(let fileName):
            return "Jacket image '\(fileName)' is not a valid JPEG or PNG file."
        case .invalidBackgroundName(let bg):
            return "Background '\(bg)' is neither an installed background nor included in the ZIP."
        }
    }
}

/// Imports zipped chart folders into `LibraryRepository` with strict validation of:
/// 1. `.aff` charts (`AFFParser`)
/// 2. Music file (`OggVorbisInspector` or native container header)
/// 3. Jacket / cover images (JPEG / PNG header verification)
/// 4. Background name (`bg` against installed catalog or embedded custom background image)
/// Preserves existing `title_localized`, `artist`, and other metadata when updating an existing song.
public struct ZipChartImporter {
    public let repository: LibraryRepository
    public let extractor: ZipExtracting
    public let installedBackgroundNames: Set<String>
    public let dynamicBackgroundNamesProvider: (() -> Set<String>)?

    public static let defaultBuiltInBackgrounds: Set<String> = [
        "base_light", "base_conflict", "single_light", "single_conflict",
        "vs_light", "vs_conflict", "nihil", "nihil_light", "nihil_conflict",
        "alterego", "vulcanus", "arcahv",
        "rotaeno_light", "rotaeno_conflict", "finale_light", "finale_conflict", "epilogue"
    ]

    public init(
        repository: LibraryRepository,
        extractor: ZipExtracting,
        installedBackgroundNames: Set<String> = ZipChartImporter.defaultBuiltInBackgrounds,
        dynamicBackgroundNamesProvider: (() -> Set<String>)? = nil
    ) {
        self.repository = repository
        self.extractor = extractor
        self.installedBackgroundNames = installedBackgroundNames
        self.dynamicBackgroundNamesProvider = dynamicBackgroundNamesProvider
    }

    public func importArchive(
        zipURL: URL,
        targetPackID: String = "base",
        overrideExistingMetadata: Bool = false
    ) throws -> ZipImportValidationReport {
        let fm = FileManager.default
        let stagingDir = fm.temporaryDirectory.appendingPathComponent("arc_zip_\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: stagingDir, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: stagingDir) }

        try extractor.extractZip(at: zipURL, to: stagingDir)
        try verifyNoPathTraversal(inside: stagingDir)

        // Locate the actual chart root directory (handles ZIPs with or without a single top-level wrapper folder)
        let chartRoot = try resolveChartRootDirectory(inside: stagingDir)
        let candidateFiles = try fm.contentsOfDirectory(at: chartRoot, includingPropertiesForKeys: [.isRegularFileKey])
        let filesByLowerName = Dictionary(uniqueKeysWithValues: candidateFiles.map { ($0.lastPathComponent.lowercased(), $0) })

        // Optional bundled songlist / metadata snippet inside the ZIP
        let bundledSong = try parseBundledSongMetadata(in: chartRoot)

        let derivedID = sanitizeIdentifier(
            bundledSong?.id
            ?? (chartRoot != stagingDir ? chartRoot.lastPathComponent : zipURL.deletingPathExtension().lastPathComponent)
        )

        // 1. Validate AFF files
        let affURLs = candidateFiles
            .filter { $0.pathExtension.lowercased() == "aff" }
            .sorted { $0.lastPathComponent < $1.lastPathComponent }
        guard !affURLs.isEmpty else {
            throw ZipChartImportError.missingAFFCharts
        }

        let parser = AFFParser(options: AFFParserOptions(strictMode: true))
        var parsedBPMBase: Double = 120.0
        var detectedDifficulties: [DifficultyEntry] = []

        for affURL in affURLs {
            do {
                let doc = try parser.parse(fileURL: affURL)
                if let firstBPM = doc.baseTimingGroup.timings.first?.bpm, firstBPM > 0 {
                    parsedBPMBase = firstBPM
                }
                let stem = affURL.deletingPathExtension().lastPathComponent
                let ratingClass = Int(stem) ?? 2
                detectedDifficulties.append(DifficultyEntry(ratingClass: ratingClass))
            } catch {
                throw ZipChartImportError.invalidAFFChart(
                    fileName: affURL.lastPathComponent,
                    reason: error.localizedDescription
                )
            }
        }

        // 2. Validate music file
        let preferredAudioNames = ["base.ogg", "base.wav", "base.m4a", "base.mp3", "base.caf"]
        let audioURL = preferredAudioNames.compactMap { filesByLowerName[$0] }.first
            ?? candidateFiles.first(where: { AudioContainerFormat.detect(url: $0) != .unknown })
        guard let validAudioURL = audioURL else {
            throw ZipChartImportError.missingAudioFile
        }
        try validateAudioFile(validAudioURL)

        // 3. Validate jacket / cover image(s)
        let preferredJackets = ["1080_base.jpg", "1080_base_256.jpg", "base.jpg", "base_256.jpg", "base.png", "1080_base.png"]
        let jacketURLs = preferredJackets.compactMap { filesByLowerName[$0] }
        guard !jacketURLs.isEmpty else {
            throw ZipChartImportError.missingJacketImage
        }
        for jacketURL in jacketURLs {
            guard isValidJPEGOrPNG(jacketURL) else {
                throw ZipChartImportError.invalidJacketImage(fileName: jacketURL.lastPathComponent)
            }
        }

        // 4. Validate background name
        let existingSong = repository.songlist.songs.first(where: { $0.id == derivedID })
        let bgName = bundledSong?.bg ?? existingSong?.bg ?? "base_light"
        var warnings: [String] = []
        let embeddedBGURL = candidateFiles.first {
            let lower = $0.lastPathComponent.lowercased()
            return lower == "\(bgName.lowercased()).jpg" || lower == "\(bgName.lowercased()).png"
        }
        let diskBGExists = fm.fileExists(atPath: repository.backgroundsDirectory.appendingPathComponent("\(bgName).jpg").path)
            || fm.fileExists(atPath: repository.backgroundsDirectory.appendingPathComponent("\(bgName).png").path)

        let allKnownBackgrounds = installedBackgroundNames.union(dynamicBackgroundNamesProvider?() ?? [])
        if !allKnownBackgrounds.contains(bgName) && embeddedBGURL == nil && !diskBGExists {
            throw ZipChartImportError.invalidBackgroundName(bgName)
        }
        if let customBG = embeddedBGURL {
            guard isValidJPEGOrPNG(customBG) else {
                throw ZipChartImportError.invalidBackgroundName(bgName)
            }
            let bgDest = repository.backgroundsDirectory.appendingPathComponent(customBG.lastPathComponent)
            try? fm.removeItem(at: bgDest)
            try fm.copyItem(at: customBG, to: bgDest)
        }

        // 5. Copy validated chart assets into songs/<songID>/
        let destSongDir = repository.songDirectory(for: derivedID)
        let existedBefore = fm.fileExists(atPath: destSongDir.path)
        if !existedBefore {
            try fm.createDirectory(at: destSongDir, withIntermediateDirectories: true)
        }
        for fileURL in candidateFiles {
            let dest = destSongDir.appendingPathComponent(fileURL.lastPathComponent)
            if fm.fileExists(atPath: dest.path) {
                try fm.removeItem(at: dest)
            }
            try fm.copyItem(at: fileURL, to: dest)
        }

        // 6. Merge songlist entry while preserving existing song title & artist when updating
        let mergedEntry: SongEntry
        let preservedExisting: Bool
        if let existing = existingSong, !overrideExistingMetadata {
            preservedExisting = true
            var updated = existing
            // Keep existing titleLocalized, artist, bpm, set, category, side, date, bg, extraFields
            // Merge any newly imported difficulty classes without deleting existing designer metadata
            for diff in detectedDifficulties {
                if !updated.difficulties.contains(where: { $0.ratingClass == diff.ratingClass }) {
                    updated.difficulties.append(diff)
                }
            }
            updated.difficulties.sort { $0.ratingClass < $1.ratingClass }
            mergedEntry = updated
        } else {
            preservedExisting = false
            let categoryID = repository.packlist.packs.first(where: { $0.id == targetPackID })?.category ?? "default"
            if var bundled = bundledSong {
                bundled.id = derivedID
                bundled.set = targetPackID
                bundled.category = categoryID
                if bundled.difficulties.isEmpty {
                    bundled.difficulties = detectedDifficulties
                }
                mergedEntry = bundled
            } else {
                mergedEntry = SongEntry(
                    id: derivedID,
                    titleLocalized: ["en": derivedID],
                    artist: "Unknown Artist",
                    bpm: String(format: "%.0f", parsedBPMBase),
                    bpmBase: parsedBPMBase,
                    set: targetPackID,
                    category: categoryID,
                    bg: bgName,
                    difficulties: detectedDifficulties
                )
            }
        }

        try repository.upsertSong(
            mergedEntry,
            createdPaths: existedBefore ? [] : [destSongDir.path],
            actionSummary: preservedExisting ? "更新谱面 \(mergedEntry.displayTitle)" : "导入谱面 \(mergedEntry.displayTitle)"
        )

        if !filesByLowerName.keys.contains("1080_base_256.jpg") && !filesByLowerName.keys.contains("base_256.jpg") {
            warnings.append("Missing 256px thumbnail; main jacket will be scaled dynamically.")
        }

        return ZipImportValidationReport(
            songID: derivedID,
            affFiles: affURLs.map(\.lastPathComponent),
            audioFile: validAudioURL.lastPathComponent,
            jacketFiles: jacketURLs.map(\.lastPathComponent),
            backgroundName: mergedEntry.bg,
            preservedExistingMetadata: preservedExisting,
            warnings: warnings
        )
    }

    // MARK: - Validation Helpers

    private func verifyNoPathTraversal(inside root: URL) throws {
        let canonicalRoot = root.standardizedFileURL.path
        let enumerator = FileManager.default.enumerator(at: root, includingPropertiesForKeys: nil)
        while let item = enumerator?.nextObject() as? URL {
            let itemPath = item.standardizedFileURL.path
            if !itemPath.hasPrefix(canonicalRoot) {
                throw ZipChartImportError.unsafeArchivePath(item.path)
            }
        }
    }

    private func resolveChartRootDirectory(inside stagingDir: URL) throws -> URL {
        let fm = FileManager.default
        let items = try fm.contentsOfDirectory(at: stagingDir, includingPropertiesForKeys: [.isDirectoryKey])
            .filter { !$0.lastPathComponent.hasPrefix(".") && $0.lastPathComponent != "__MACOSX" }
        if items.contains(where: { $0.pathExtension.lowercased() == "aff" }) {
            return stagingDir
        }
        if items.count == 1,
           let isDir = try? items[0].resourceValues(forKeys: [.isDirectoryKey]).isDirectory,
           isDir == true {
            return items[0]
        }
        return stagingDir
    }

    private func parseBundledSongMetadata(in chartRoot: URL) throws -> SongEntry? {
        for name in ["songlist", "songlist.json", "meta.json"] {
            let url = chartRoot.appendingPathComponent(name)
            guard FileManager.default.fileExists(atPath: url.path) else { continue }
            let data = try Data(contentsOf: url)
            if let doc = try? SonglistDocument.parse(data: data), let first = doc.songs.first {
                return first
            }
            if let raw = try? JSONSerialization.jsonObject(with: data) as? [String: Any], raw["id"] != nil {
                return SongEntry.fromDict(raw)
            }
        }
        return nil
    }

    private func validateAudioFile(_ url: URL) throws {
        let fmt = AudioContainerFormat.detect(url: url)
        switch fmt {
        case .oggVorbis:
            do {
                let meta = try OggVorbisInspector.inspect(url: url)
                guard meta.sampleRate > 0 && meta.channels > 0 else {
                    throw ZipChartImportError.invalidAudioFile(fileName: url.lastPathComponent, reason: "Invalid Vorbis stream")
                }
            } catch {
                throw ZipChartImportError.invalidAudioFile(fileName: url.lastPathComponent, reason: error.localizedDescription)
            }
        case .wav, .m4a, .mp3, .caf, .aiff:
            let attrs = try FileManager.default.attributesOfItem(atPath: url.path)
            let size = (attrs[.size] as? NSNumber)?.int64Value ?? 0
            guard size > 64 else {
                throw ZipChartImportError.invalidAudioFile(fileName: url.lastPathComponent, reason: "Audio file too small")
            }
        case .unknown:
            throw ZipChartImportError.invalidAudioFile(fileName: url.lastPathComponent, reason: "Unsupported audio extension")
        }
    }

    private func isValidJPEGOrPNG(_ url: URL) -> Bool {
        guard let handle = try? FileHandle(forReadingFrom: url),
              let header = try? handle.read(upToCount: 8) else {
            return false
        }
        try? handle.close()
        guard header.count >= 4 else { return false }
        let isJPEG = header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF
        let isPNG = header.count >= 8
            && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
            && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A
        return isJPEG || isPNG
    }

    private func sanitizeIdentifier(_ raw: String) -> String {
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "_-"))
        let cleaned = raw.unicodeScalars.map { allowed.contains($0) ? Character($0) : "_" }
        let str = String(cleaned).trimmingCharacters(in: CharacterSet(charactersIn: "_"))
        return str.isEmpty ? "imported_song" : str
    }
}
