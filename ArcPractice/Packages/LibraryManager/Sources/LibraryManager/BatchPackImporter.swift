import Foundation
import ChartCore
import AudioSyncEngine

public struct FailedSongImport: Equatable, Sendable {
    public let folderName: String
    public let reason: String

    public init(folderName: String, reason: String) {
        self.folderName = folderName
        self.reason = reason
    }
}

public struct BatchPackImportReport: Equatable, Sendable {
    public let packID: String
    public let packDisplayName: String
    public let didCreatePack: Bool
    public let importedSongs: [ZipImportValidationReport]
    public let failedSongs: [FailedSongImport]

    public var totalAFFCount: Int {
        importedSongs.reduce(0) { $0 + $1.affFiles.count }
    }
}

/// Imports external multi-song pack folders (e.g. `- Rotaeno/`, `- Absolute Nihil/`),
/// multi-song pack ZIPs (e.g. `- Rotaeno.zip`), single-song folders/ZIPs, or items dropped into
/// the iOS Files App shared `Inbox/` folder.
///
/// Guarantees:
/// - Automatically normalizes pack names (`"- Rotaeno"` -> display `"Rotaeno"`, id `"rotaeno"`).
/// - Validates every song's `.aff` charts, music file (`.ogg`/native), jacket JPEG/PNG, and `bg` name.
/// - Preserves existing `title_localized`, `artist`, and custom fields when updating already-imported songs.
/// - Commits the entire pack import under one atomic undo snapshot in `LibraryRepository`.
public struct BatchPackImporter {
    public let repository: LibraryRepository
    public let extractor: ZipExtracting
    public let installedBackgroundNames: Set<String>
    public let dynamicBackgroundNamesProvider: (() -> Set<String>)?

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

    /// Unified entry point for importing either a `.zip` archive (single-song or multi-song pack)
    /// or an external folder (single-song or multi-song pack such as `- Rotaeno/`).
    public func importExternalURL(
        _ url: URL,
        fallbackPackID: String? = nil,
        overrideExistingMetadata: Bool = false
    ) throws -> BatchPackImportReport {
        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: url.path, isDirectory: &isDir) else {
            throw LibraryError.notFound(url.lastPathComponent)
        }

        if isDir.boolValue {
            return try importPackFolder(
                at: url,
                fallbackPackID: fallbackPackID,
                overrideExistingMetadata: overrideExistingMetadata
            )
        } else if url.pathExtension.lowercased() == "zip" {
            return try importPackZip(
                at: url,
                fallbackPackID: fallbackPackID,
                overrideExistingMetadata: overrideExistingMetadata
            )
        } else {
            throw LibraryError.invalidOperation("仅支持导入曲包文件夹或 .zip 压缩包：\(url.lastPathComponent)")
        }
    }

    /// Imports an external `.zip` file containing either a single song or a full multi-song pack.
    public func importPackZip(
        at zipURL: URL,
        fallbackPackID: String? = nil,
        overrideExistingMetadata: Bool = false
    ) throws -> BatchPackImportReport {
        let fm = FileManager.default
        let stagingDir = fm.temporaryDirectory.appendingPathComponent("arc_pack_zip_\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: stagingDir, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: stagingDir) }

        try extractor.extractZip(at: zipURL, to: stagingDir)
        try verifyNoPathTraversal(inside: stagingDir)

        let topItems = try visibleDirectoryContents(of: stagingDir)
        let effectiveRoot: URL
        let suggestedPackName: String

        if topItems.count == 1, isDirectory(topItems[0]) {
            effectiveRoot = topItems[0]
            suggestedPackName = topItems[0].lastPathComponent
        } else {
            effectiveRoot = stagingDir
            suggestedPackName = zipURL.deletingPathExtension().lastPathComponent
        }

        return try importPackFolder(
            at: effectiveRoot,
            overridePackRawName: suggestedPackName,
            fallbackPackID: fallbackPackID,
            overrideExistingMetadata: overrideExistingMetadata
        )
    }

    /// Imports a folder containing either a single song (contains `.aff` directly) or multiple song subfolders
    /// (e.g. `- Rotaeno/rotaeno_dualdoom/`, `- Rotaeno/rotaeno_vulcanus/`, ...).
    public func importPackFolder(
        at folderURL: URL,
        overridePackRawName: String? = nil,
        fallbackPackID: String? = nil,
        overrideExistingMetadata: Bool = false
    ) throws -> BatchPackImportReport {
        let fm = FileManager.default
        let songFolders = try discoverSongFolders(under: folderURL)
        guard !songFolders.isEmpty else {
            throw ZipChartImportError.missingAFFCharts
        }

        let isSingleSongDirectFolder = (songFolders.count == 1 && songFolders[0].standardizedFileURL == folderURL.standardizedFileURL)

        let rawPackName = overridePackRawName ?? folderURL.lastPathComponent
        let (derivedPackID, derivedPackTitle): (String, String)
        if isSingleSongDirectFolder, let fallback = fallbackPackID {
            derivedPackID = fallback
            derivedPackTitle = repository.packlist.packs.first(where: { $0.id == fallback })?.displayName ?? fallback
        } else {
            let norm = Self.normalizePackName(rawPackName)
            derivedPackID = norm.id
            derivedPackTitle = norm.displayName
        }

        let existingPack = repository.packlist.packs.first(where: { $0.id == derivedPackID })
        let didCreatePack = (existingPack == nil)
        let targetPack = existingPack ?? PackEntry(
            id: derivedPackID,
            nameLocalized: ["en": derivedPackTitle, "zh-Hans": derivedPackTitle],
            category: "default"
        )

        var importedReports: [ZipImportValidationReport] = []
        var failedSongs: [FailedSongImport] = []
        var songsToUpsert: [SongEntry] = []
        var createdPaths: [String] = []

        for songDir in songFolders {
            do {
                let (entry, report, newlyCreatedDir) = try validateAndStageSongFolder(
                    songDir: songDir,
                    targetPack: targetPack,
                    overrideExistingMetadata: overrideExistingMetadata,
                    fileManager: fm
                )
                songsToUpsert.append(entry)
                importedReports.append(report)
                if let created = newlyCreatedDir {
                    createdPaths.append(created)
                }
            } catch {
                failedSongs.append(
                    FailedSongImport(folderName: songDir.lastPathComponent, reason: error.localizedDescription)
                )
            }
        }

        guard !songsToUpsert.isEmpty else {
            let firstReason = failedSongs.first?.reason ?? "未找到有效谱面"
            throw LibraryError.invalidOperation("整包导入失败：\(firstReason)")
        }

        let packsToUpsert = didCreatePack ? [targetPack] : []
        let summary = "导入曲包 \(targetPack.displayName)（\(songsToUpsert.count) 曲）"
        try repository.applyBatchImport(
            packsToUpsert: packsToUpsert,
            songsToUpsert: songsToUpsert,
            createdPaths: createdPaths,
            actionSummary: summary
        )

        return BatchPackImportReport(
            packID: targetPack.id,
            packDisplayName: targetPack.displayName,
            didCreatePack: didCreatePack,
            importedSongs: importedReports,
            failedSongs: failedSongs
        )
    }

    /// Scans shared Inbox directories (`Documents/Inbox/` and `Documents/ArcPracticeLibrary/Inbox/`)
    /// accessible via iOS/iPadOS Files App / Finder file sharing and batch-imports every folder or `.zip` archive found inside.
    public func scanSharedInbox(
        additionalInboxDirectories: [URL] = [],
        overrideExistingMetadata: Bool = false
    ) throws -> [BatchPackImportReport] {
        var dirsToScan: [URL] = []
        var seenPaths = Set<String>()
        for dir in additionalInboxDirectories + [repository.inboxDirectory] {
            let stdPath = dir.standardizedFileURL.path
            if !seenPaths.contains(stdPath), FileManager.default.fileExists(atPath: stdPath) {
                seenPaths.insert(stdPath)
                dirsToScan.append(dir)
            }
        }

        var reports: [BatchPackImportReport] = []
        for dir in dirsToScan {
            let items = try visibleDirectoryContents(of: dir)
            for item in items {
                if isDirectory(item) || item.pathExtension.lowercased() == "zip" {
                    let report = try importExternalURL(item, overrideExistingMetadata: overrideExistingMetadata)
                    reports.append(report)
                }
            }
        }
        return reports
    }

    // MARK: - Pack & Song Discovery Helpers

    /// Normalizes pack folder names such as `"- Rotaeno"` or `"- Absolute Nihil"`
    /// into clean display names (`"Rotaeno"`, `"Absolute Nihil"`) and stable IDs (`"rotaeno"`, `"absolute_nihil"`).
    public static func normalizePackName(_ rawName: String) -> (id: String, displayName: String) {
        var display = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
        while display.hasPrefix("-") || display.hasPrefix("_") || display.hasPrefix(" ") {
            display.removeFirst()
        }
        display = display.trimmingCharacters(in: .whitespacesAndNewlines)
        if display.isEmpty {
            return ("imported_pack", "Imported Pack")
        }

        let lower = display.lowercased()
        var slug = ""
        var prevUnderscore = false
        for scalar in lower.unicodeScalars {
            if CharacterSet.alphanumerics.contains(scalar) {
                slug.unicodeScalars.append(scalar)
                prevUnderscore = false
            } else if !prevUnderscore && !slug.isEmpty {
                slug.append("_")
                prevUnderscore = true
            }
        }
        slug = slug.trimmingCharacters(in: CharacterSet(charactersIn: "_"))
        if slug.isEmpty { slug = "imported_pack" }
        return (slug, display)
    }

    private func discoverSongFolders(under root: URL) throws -> [URL] {
        let items = try visibleDirectoryContents(of: root)
        if items.contains(where: { !isDirectory($0) && $0.pathExtension.lowercased() == "aff" }) {
            return [root]
        }

        var discovered: [URL] = []
        for item in items where isDirectory(item) {
            let subItems = try visibleDirectoryContents(of: item)
            if subItems.contains(where: { !isDirectory($0) && $0.pathExtension.lowercased() == "aff" }) {
                discovered.append(item)
            } else {
                // Support 1 extra level of nesting if ZIP wrapped the pack folder
                let nested = try discoverSongFolders(under: item)
                discovered.append(contentsOf: nested)
            }
        }
        return discovered.sorted { $0.lastPathComponent < $1.lastPathComponent }
    }

    private func validateAndStageSongFolder(
        songDir: URL,
        targetPack: PackEntry,
        overrideExistingMetadata: Bool,
        fileManager fm: FileManager
    ) throws -> (SongEntry, ZipImportValidationReport, String?) {
        let candidateFiles = try visibleDirectoryContents(of: songDir).filter { !isDirectory($0) }
        let filesByLowerName = Dictionary(uniqueKeysWithValues: candidateFiles.map { ($0.lastPathComponent.lowercased(), $0) })

        let bundledSong = try parseBundledSongMetadata(in: songDir)
        let songID = sanitizeIdentifier(bundledSong?.id ?? songDir.lastPathComponent)

        // 1. Validate all .aff charts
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
                detectedDifficulties.append(DifficultyEntry(ratingClass: Int(stem) ?? 2))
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

        // 3. Validate jacket image(s)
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
        let existingSong = repository.songlist.songs.first(where: { $0.id == songID })
        let bgName = bundledSong?.bg ?? existingSong?.bg ?? "base_light"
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

        // 5. Copy validated assets into songs/<songID>/
        let destSongDir = repository.songDirectory(for: songID)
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

        // 6. Merge metadata preserving existing song title & artist when updating
        let mergedEntry: SongEntry
        let preservedExisting: Bool
        if let existing = existingSong, !overrideExistingMetadata {
            preservedExisting = true
            var updated = existing
            for diff in detectedDifficulties {
                if !updated.difficulties.contains(where: { $0.ratingClass == diff.ratingClass }) {
                    updated.difficulties.append(diff)
                }
            }
            updated.difficulties.sort { $0.ratingClass < $1.ratingClass }
            mergedEntry = updated
        } else {
            preservedExisting = false
            if var bundled = bundledSong {
                bundled.id = songID
                bundled.set = targetPack.id
                bundled.category = targetPack.category
                if bundled.difficulties.isEmpty {
                    bundled.difficulties = detectedDifficulties
                }
                mergedEntry = bundled
            } else {
                let displayTitle = Self.humanizeSongTitle(songID: songID, packID: targetPack.id)
                mergedEntry = SongEntry(
                    id: songID,
                    titleLocalized: ["en": displayTitle],
                    artist: "Unknown Artist",
                    bpm: String(format: "%.0f", parsedBPMBase),
                    bpmBase: parsedBPMBase,
                    set: targetPack.id,
                    category: targetPack.category,
                    bg: bgName,
                    difficulties: detectedDifficulties
                )
            }
        }

        var warnings: [String] = []
        if !filesByLowerName.keys.contains("1080_base_256.jpg") && !filesByLowerName.keys.contains("base_256.jpg") {
            warnings.append("Missing 256px thumbnail; main jacket will be scaled dynamically.")
        }

        let report = ZipImportValidationReport(
            songID: songID,
            affFiles: affURLs.map(\.lastPathComponent),
            audioFile: validAudioURL.lastPathComponent,
            jacketFiles: jacketURLs.map(\.lastPathComponent),
            backgroundName: mergedEntry.bg,
            preservedExistingMetadata: preservedExisting,
            warnings: warnings
        )

        return (mergedEntry, report, existedBefore ? nil : destSongDir.path)
    }

    private static func humanizeSongTitle(songID: String, packID: String) -> String {
        var core = songID
        let prefixes = ["\(packID)_", "nihil_", "rotaeno_"]
        for prefix in prefixes where core.lowercased().hasPrefix(prefix) {
            core = String(core.dropFirst(prefix.count))
            break
        }
        let words = core.split(separator: "_").map { part -> String in
            guard let first = part.first else { return "" }
            return first.uppercased() + part.dropFirst()
        }
        let joined = words.joined(separator: " ")
        return joined.isEmpty ? songID : joined
    }

    private func verifyNoPathTraversal(inside root: URL) throws {
        let canonicalRoot = root.standardizedFileURL.path
        let enumerator = FileManager.default.enumerator(at: root, includingPropertiesForKeys: nil)
        while let item = enumerator?.nextObject() as? URL {
            if !item.standardizedFileURL.path.hasPrefix(canonicalRoot) {
                throw ZipChartImportError.unsafeArchivePath(item.path)
            }
        }
    }

    private func visibleDirectoryContents(of dir: URL) throws -> [URL] {
        try FileManager.default.contentsOfDirectory(at: dir, includingPropertiesForKeys: [.isDirectoryKey])
            .filter { !$0.lastPathComponent.hasPrefix(".") && $0.lastPathComponent != "__MACOSX" }
    }

    private func isDirectory(_ url: URL) -> Bool {
        (try? url.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) ?? false
    }

    private func parseBundledSongMetadata(in songDir: URL) throws -> SongEntry? {
        for name in ["songlist", "songlist.json", "meta.json"] {
            let url = songDir.appendingPathComponent(name)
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
