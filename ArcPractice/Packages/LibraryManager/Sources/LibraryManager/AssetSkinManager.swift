import Foundation
import Combine
#if canImport(CoreText)
import CoreText
#endif

public enum ChartVisualSide: Int, Equatable, Sendable {
    case light = 0
    case conflict = 1
    case colorless = 2
    case lephon = 3

    public static func resolve(songSide: Int, bgName: String) -> ChartVisualSide {
        let lowerBG = bgName.lowercased()
        if songSide == 2 || lowerBG.contains("colorless") || lowerBG.contains("epilogue") {
            return .colorless
        }
        if songSide >= 3 || lowerBG.contains("lephon") || lowerBG.contains("designant") {
            return .lephon
        }
        if songSide == 1
            || lowerBG.contains("conflict")
            || lowerBG.contains("dark")
            || lowerBG.contains("tempest")
            || lowerBG.contains("grievous")
            || lowerBG.contains("finale")
            || lowerBG.contains("alterego")
            || lowerBG.contains("pentiment")
            || lowerBG.contains("arcana") {
            return .conflict
        }
        return .light
    }

    public var isDarkTrackStyle: Bool {
        switch self {
        case .conflict, .lephon:
            return true
        case .light, .colorless:
            return false
        }
    }
}

public struct ResolvedGameplaySkin: Equatable, Sendable {
    public let side: ChartVisualSide
    public let backgroundURL: URL?
    public let backgroundOverlayURL: URL?
    public let bgDarkenOverlayURL: URL?
    public let arcahvDebrisOverlayURL: URL?

    public let trackURL: URL?
    public let isReplacementFourKeyTrack: Bool
    public let extraLaneURL: URL?
    public let criticalLineURL: URL?
    public let criticalExtraURL: URL?
    public let laneDividerURL: URL?
    public let laneHitURL: URL?

    public let tapNoteURL: URL?
    public let holdNoteURL: URL?
    public let holdNoteHighlightURL: URL?

    public let arcBodyURL: URL?
    public let arcBodyHighlightURL: URL?
    public let arcCapURL: URL?
    public let arcTapBoxURL: URL?
    public let arcTapSfxBoxURL: URL?
    public let airInputLineURL: URL?
    public let skyLabelURL: URL?
    public let heightIndicatorURL: URL?

    public let hitParticleSheetURL: URL?
    public let touchEffectSheetURL: URL?
    public let arcHoldParticleURL: URL?
    public let burstFlareURL: URL?
    public let hitPureBadgeURL: URL?
    public let hitFarBadgeURL: URL?
    public let hitLostBadgeURL: URL?

    public let pmDotURL: URL?
    public let frDotURL: URL?
    public let hpBarFillURL: URL?
    public let hpBarClearFillURL: URL?
    public let hpBarGridURL: URL?
    public let hpBarGradeOverlayURL: URL?
    public let pauseBackingURL: URL?
    public let clearPureBannerURL: URL?
    public let clearFullBannerURL: URL?
    public let clearNormalBannerURL: URL?
    public let gradeDiamondBackURL: URL?
    public let shutterLeftURL: URL?
    public let shutterRightURL: URL?
    public let songLoadShadowURL: URL?
    public let jacketShadowURL: URL?

    public let tapAudioURL: URL?
    public let arcAudioURL: URL?
    public let trackPureAudioURL: URL?
    public let trackClearAudioURL: URL?
    public let gradeAppearAudioURL: URL?
    public let songConfirmAudioURL: URL?
    public let shutterCloseAudioURL: URL?
    public let shutterOpenAudioURL: URL?
}

public struct SkinPackStatusSummary: Equatable, Sendable {
    public var isExternalOrBundledSkinActive: Bool
    public var activeRootDescription: String
    public var loadedTextureCount: Int
    public var loadedBackgroundCount: Int
    public var loadedFontNames: [String]
    public var hasNativeTapAndArcSFX: Bool
}

/// Manages external or locally bundled `assets` skin packs (`img/`, `audio/`, `Fonts/`, `models/`, `particle/`),
/// supporting both direct `assets/` roots and `assets/Documents/` hierarchies, while falling back cleanly
/// to built-in procedural textures whenever no external assets are installed.
public final class AssetSkinManager: ObservableObject {
    public let importedSkinDirectory: URL
    public let sharedSkinDirectory: URL?
    public let bundledSkinDirectory: URL?
    public let extractor: ZipExtracting?

    @Published public private(set) var skinRevision: Int = 0
    @Published public private(set) var statusSummary = SkinPackStatusSummary(
        isExternalOrBundledSkinActive: false,
        activeRootDescription: "内置程序化高清皮肤",
        loadedTextureCount: 0,
        loadedBackgroundCount: 0,
        loadedFontNames: [],
        hasNativeTapAndArcSFX: false
    )

    private let fileManager = FileManager.default
    private var registeredFontURLs = Set<URL>()

    public init(
        libraryRootDirectory: URL,
        sharedSkinDirectory: URL? = nil,
        bundledSkinDirectory: URL? = Bundle.main.resourceURL?.appendingPathComponent("BundledSkinAssets", isDirectory: true),
        extractor: ZipExtracting? = nil
    ) {
        self.importedSkinDirectory = libraryRootDirectory.appendingPathComponent("SkinAssets", isDirectory: true)
        self.sharedSkinDirectory = sharedSkinDirectory
        self.bundledSkinDirectory = bundledSkinDirectory
        self.extractor = extractor
        try? fileManager.createDirectory(at: importedSkinDirectory, withIntermediateDirectories: true)
        if let sharedSkinDirectory {
            try? fileManager.createDirectory(at: sharedSkinDirectory, withIntermediateDirectories: true)
        }
        refreshSkinStateAndRegisterFonts()
    }

    /// Imports an external `assets` folder (such as `assets/` or `assets/Documents/`) or a `SkinPack.zip` archive.
    public func importSkinSource(at sourceURL: URL) throws {
        var isDir: ObjCBool = false
        guard fileManager.fileExists(atPath: sourceURL.path, isDirectory: &isDir) else {
            throw LibraryError.notFound(sourceURL.lastPathComponent)
        }

        let staging = fileManager.temporaryDirectory.appendingPathComponent("arc_skin_\(UUID().uuidString)", isDirectory: true)
        try fileManager.createDirectory(at: staging, withIntermediateDirectories: true)
        defer { try? fileManager.removeItem(at: staging) }

        let extractedRoot: URL
        if isDir.boolValue {
            extractedRoot = Self.locateAssetsContentRoot(inside: sourceURL)
        } else if sourceURL.pathExtension.lowercased() == "zip" {
            guard let extractor else {
                throw LibraryError.invalidOperation("ZIP extractor unavailable.")
            }
            try extractor.extractZip(at: sourceURL, to: staging)
            extractedRoot = Self.locateAssetsContentRoot(inside: staging)
        } else {
            throw LibraryError.invalidOperation("请选择包含 img / audio / Fonts 的皮肤文件夹或 .zip 包")
        }

        let requiredCheck = extractedRoot.appendingPathComponent("img")
        guard fileManager.fileExists(atPath: requiredCheck.path) else {
            throw LibraryError.invalidOperation("未在所选目录中找到有效的 img 资源目录")
        }

        // Copy curated gameplay subdirectories (`audio`, `Fonts`, `img`, `models`, `particle`)
        let targetTemp = fileManager.temporaryDirectory.appendingPathComponent("arc_skin_commit_\(UUID().uuidString)", isDirectory: true)
        try fileManager.createDirectory(at: targetTemp, withIntermediateDirectories: true)

        for folder in ["audio", "Fonts", "img", "models", "particle"] {
            let srcSub = extractedRoot.appendingPathComponent(folder, isDirectory: true)
            if fileManager.fileExists(atPath: srcSub.path) {
                let dstSub = targetTemp.appendingPathComponent(folder, isDirectory: true)
                try fileManager.copyItem(at: srcSub, to: dstSub)
            }
        }

        if fileManager.fileExists(atPath: importedSkinDirectory.path) {
            try fileManager.removeItem(at: importedSkinDirectory)
        }
        try fileManager.moveItem(at: targetTemp, to: importedSkinDirectory)
        refreshSkinStateAndRegisterFonts()
    }

    /// Removes user-imported runtime skin files and reverts to bundled or procedural defaults.
    public func clearImportedSkin() {
        try? fileManager.removeItem(at: importedSkinDirectory)
        try? fileManager.createDirectory(at: importedSkinDirectory, withIntermediateDirectories: true)
        refreshSkinStateAndRegisterFonts()
    }

    /// Resolves all textures and audio files for a given `SongEntry` and `ThemeOverrideManager` configuration.
    public func resolveGameplaySkin(
        for song: SongEntry,
        songDirectory: URL,
        themeOverrides: ThemeOverrideManager
    ) -> ResolvedGameplaySkin {
        let side = ChartVisualSide.resolve(songSide: song.side, bgName: song.bg)

        // 1. Background resolution: Global Override -> Song Folder custom bg -> Skin `img/bg/1080/<bg>.jpg` -> Side fallback
        let defaultBG = resolveBackground(named: song.bg, side: side, songDirectory: songDirectory)
        let activeBG = themeOverrides.resolvedBackgroundURL(defaultSongBackgroundURL: defaultBG)
        let bgOverlay = themeOverrides.state.isGlobalBackgroundOverrideEnabled
            ? nil
            : resolveBackgroundOverlay(forBackgroundURL: activeBG, bgName: song.bg)

        // 2. Track resolution: Global Override -> Special thematic track -> Side track (`track.png` / `track_dark.png` / `track_colorless.png`)
        let defaultTrack = resolveTrackTexture(bgName: song.bg, side: side)
        let trackChoice = themeOverrides.resolvedTrackTexture(defaultTrackURL: defaultTrack)
        let useDarkExtras = trackChoice.isReplacementMode ? true : side.isDarkTrackStyle

        let extraLaneName = useDarkExtras ? "img/track_extralane_dark.png" : "img/track_extralane_light.png"
        let critLineName = (side == .colorless) ? "img/track_critical_line_colorless.png" : "img/track_critical_line.png"
        let critExtraName = useDarkExtras ? "img/track_critical_extra_dark.png" : "img/track_critical_extra_light.png"

        let tapName = side.isDarkTrackStyle ? "img/note_dark.png" : "img/note.png"
        let holdName = side.isDarkTrackStyle ? "img/note_hold_dark.png" : "img/note_hold.png"
        let holdHiName = side.isDarkTrackStyle ? "img/note_hold_dark_hi.png" : "img/note_hold_hi.png"

        let arcTapModelTex = side.isDarkTrackStyle ? "models/tap_d.png" : "models/tap_l.png"
        let arcTapSfxTex = side.isDarkTrackStyle ? "models/sfx_d_note.jpg" : "models/sfx_l_note.jpg"

        let particleName: String
        switch side {
        case .colorless: particleName = "particle/note_colorless.png"
        case .conflict, .lephon: particleName = "particle/note_conflict.png"
        case .light: particleName = "particle/note_light.png"
        }

        return ResolvedGameplaySkin(
            side: side,
            backgroundURL: activeBG,
            backgroundOverlayURL: bgOverlay,
            bgDarkenOverlayURL: assetURL("img/bg/bg_darken.png") ?? assetURL("img/t_bg_darken.png"),
            arcahvDebrisOverlayURL: assetURL("img/bg/1080/arcahv-debris.png"),
            trackURL: trackChoice.url,
            isReplacementFourKeyTrack: trackChoice.isReplacementMode,
            extraLaneURL: assetURL(extraLaneName),
            criticalLineURL: assetURL(critLineName) ?? assetURL("img/track_critical_line.png"),
            criticalExtraURL: assetURL(critExtraName),
            laneDividerURL: assetURL("img/track_lane_divider.png"),
            laneHitURL: assetURL("img/lane_hit.png"),
            tapNoteURL: assetURL(tapName),
            holdNoteURL: assetURL(holdName),
            holdNoteHighlightURL: assetURL(holdHiName),
            arcBodyURL: assetURL("img/arc_body.png"),
            arcBodyHighlightURL: assetURL("img/arc_body_hi.png"),
            arcCapURL: assetURL("img/arc_cap.png"),
            arcTapBoxURL: assetURL(arcTapModelTex),
            arcTapSfxBoxURL: assetURL(arcTapSfxTex),
            airInputLineURL: assetURL("img/air_input.png"),
            skyLabelURL: assetURL("img/skylabel.png"),
            heightIndicatorURL: assetURL("img/height_indicator.png"),
            hitParticleSheetURL: assetURL(particleName) ?? assetURL("particle/note_light.png"),
            touchEffectSheetURL: assetURL("img/touch_effect.png"),
            arcHoldParticleURL: assetURL("particle/particle_arc.png"),
            burstFlareURL: assetURL("img/burst_mini.png") ?? assetURL("img/burst.png"),
            hitPureBadgeURL: assetURL("img/hit_pure.png"),
            hitFarBadgeURL: assetURL("img/hit_far.png"),
            hitLostBadgeURL: assetURL("img/hit_lost.png"),
            pmDotURL: assetURL("img/dot_pm.png"),
            frDotURL: assetURL("img/dot_fr.png"),
            hpBarFillURL: assetURL("img/hp_bar_overflow.png") ?? assetURL("img/hp_bar_easy.png"),
            hpBarClearFillURL: assetURL("img/hp_bar_overflow_clear.png") ?? assetURL("img/hp_bar_easy_clear.png"),
            hpBarGridURL: assetURL("img/hp_bar_course_grid.png") ?? assetURL("img/hp_grid_beyond.png"),
            hpBarGradeOverlayURL: assetURL("img/hp_bar_grade.png"),
            pauseBackingURL: assetURL("img/bgshape-pause.png"),
            clearPureBannerURL: assetURL("img/clear_pure.png"),
            clearFullBannerURL: assetURL("img/clear_full.png"),
            clearNormalBannerURL: assetURL("img/clear_normal.png"),
            gradeDiamondBackURL: side.isDarkTrackStyle
                ? (assetURL("img/grade_diamond_back.png") ?? assetURL("img/grade_diamond_back_light.png"))
                : (assetURL("img/grade_diamond_back_light.png") ?? assetURL("img/grade_diamond_back.png")),
            shutterLeftURL: assetURL("img/shutter_l.png"),
            shutterRightURL: assetURL("img/shutter_r.png"),
            songLoadShadowURL: assetURL("img/songload_shadow.png"),
            jacketShadowURL: assetURL("img/jacket_shadow.png"),
            tapAudioURL: assetURL("audio/tap.wav"),
            arcAudioURL: assetURL("audio/arc.wav"),
            trackPureAudioURL: assetURL("audio/track_pure.wav"),
            trackClearAudioURL: assetURL("audio/track_clear.wav"),
            gradeAppearAudioURL: assetURL("audio/grade_appear.wav"),
            songConfirmAudioURL: assetURL("audio/song_confirm.wav"),
            shutterCloseAudioURL: assetURL("audio/shutter_close.wav"),
            shutterOpenAudioURL: assetURL("audio/shutter_open.wav")
        )
    }

    /// Resolves authentic `img/grade/*.png` (`explus`, `ex`, `aa`, `a`, `b`, `c`, `d`) for a given 10M score.
    public func resolveGradeImageURL(forScore score: Int) -> URL? {
        let name: String
        if score >= 9_900_000 { name = "explus" }
        else if score >= 9_800_000 { name = "ex" }
        else if score >= 9_500_000 { name = "aa" }
        else if score >= 9_200_000 { name = "a" }
        else if score >= 8_900_000 { name = "b" }
        else if score >= 8_600_000 { name = "c" }
        else { name = "d" }
        return assetURL("img/grade/\(name).png")
    }

    /// Returns the union of all background names (file stems without extension) present in `img/bg/1080/` and `img/bg/`
    /// across active imported and bundled skin roots so chart ZIP/folder validation recognizes every installed background.
    public func availableBackgroundNames() -> Set<String> {
        var names = Set<String>()
        for root in activeSearchRoots() {
            for relDir in ["img/bg/1080", "img/bg"] {
                let dirURL = root.appendingPathComponent(relDir, isDirectory: true)
                guard let items = try? fileManager.contentsOfDirectory(at: dirURL, includingPropertiesForKeys: nil) else {
                    continue
                }
                for item in items {
                    let ext = item.pathExtension.lowercased()
                    if ext == "jpg" || ext == "jpeg" || ext == "png" {
                        names.insert(item.deletingPathExtension().lastPathComponent)
                    }
                }
            }
        }
        return names
    }

    /// Resolves UI card frame or status icon from active skin if present.
    public func assetURL(_ relativePath: String) -> URL? {
        for root in activeSearchRoots() {
            let candidate = root.appendingPathComponent(relativePath)
            if fileManager.fileExists(atPath: candidate.path) {
                return candidate
            }
        }
        return nil
    }

    /// Resolves song jacket thumbnail URL (`1080_base_256.jpg` -> `base_256.jpg` -> `1080_base.jpg` -> `base.jpg`).
    public func resolveSongJacketURL(in songDirectory: URL) -> URL? {
        let candidates = [
            "1080_base_256.jpg", "1080_base_256.png",
            "base_256.jpg", "base_256.png",
            "1080_base.jpg", "1080_base.png",
            "base.jpg", "base.png"
        ]
        for name in candidates {
            let url = songDirectory.appendingPathComponent(name)
            if fileManager.fileExists(atPath: url.path) {
                return url
            }
        }
        return nil
    }

    /// Resolves per-arc custom SFX `.wav` (`arc(..., fx, ...)`) from song directory or skin `audio/` directory.
    public func resolveCustomArcSFX(named rawName: String, songDirectory: URL) -> URL? {
        let trimmed = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, trimmed.lowercased() != "none" else { return nil }
        let base = trimmed.replacingOccurrences(of: "_wav", with: "")
        let candidates = [
            songDirectory.appendingPathComponent("\(trimmed)"),
            songDirectory.appendingPathComponent("\(trimmed).wav"),
            songDirectory.appendingPathComponent("\(base).wav")
        ]
        for url in candidates where fileManager.fileExists(atPath: url.path) {
            return url
        }
        return assetURL("audio/\(trimmed).wav") ?? assetURL("audio/\(base).wav")
    }

    public func refreshSkinStateAndRegisterFonts() {
        registerAvailableFonts()

        let roots = activeSearchRoots()
        let probeFiles = [
            "img/track.png", "img/track_dark.png", "img/note.png", "img/note_dark.png",
            "img/note_hold.png", "img/note_hold_hi.png", "img/arc_body.png", "img/arc_cap.png",
            "models/tap_l.png", "models/tap_d.png", "particle/note_light.png", "particle/note_conflict.png",
            "img/hit_pure.png", "img/hit_far.png", "img/hit_lost.png"
        ]
        let foundTextures = probeFiles.filter { assetURL($0) != nil }.count

        var bgCount = 0
        for root in roots {
            let bg1080 = root.appendingPathComponent("img/bg/1080", isDirectory: true)
            if let items = try? fileManager.contentsOfDirectory(atPath: bg1080.path) {
                bgCount = max(bgCount, items.filter { $0.hasSuffix(".jpg") || $0.hasSuffix(".png") }.count)
            }
        }

        let hasSFX = (assetURL("audio/tap.wav") != nil && assetURL("audio/arc.wav") != nil)
        let activeDesc: String
        if let shared = sharedSkinDirectory,
           fileManager.fileExists(atPath: Self.locateAssetsContentRoot(inside: shared).appendingPathComponent("img").path) {
            activeDesc = "已启用共享目录皮肤包 (Documents/SkinAssets)"
        } else if fileManager.fileExists(atPath: Self.locateAssetsContentRoot(inside: importedSkinDirectory).appendingPathComponent("img").path) {
            activeDesc = "已启用导入外部皮肤包 (SkinAssets)"
        } else if let bundled = bundledSkinDirectory,
                  fileManager.fileExists(atPath: Self.locateAssetsContentRoot(inside: bundled).appendingPathComponent("img").path) {
            activeDesc = "已启用内置打包皮肤包 (BundledSkinAssets)"
        } else {
            activeDesc = "内置程序化高清皮肤（可随时导入原版 assets）"
        }

        let summary = SkinPackStatusSummary(
            isExternalOrBundledSkinActive: foundTextures > 0,
            activeRootDescription: activeDesc,
            loadedTextureCount: foundTextures,
            loadedBackgroundCount: bgCount,
            loadedFontNames: registeredFontURLs.map { $0.deletingPathExtension().lastPathComponent }.sorted(),
            hasNativeTapAndArcSFX: hasSFX
        )
        if Thread.isMainThread {
            self.statusSummary = summary
            self.skinRevision += 1
        } else {
            DispatchQueue.main.sync {
                self.statusSummary = summary
                self.skinRevision += 1
            }
        }
    }

    // MARK: - Helpers

    private func activeSearchRoots() -> [URL] {
        var roots: [URL] = []
        if let shared = sharedSkinDirectory {
            let sharedResolved = Self.locateAssetsContentRoot(inside: shared)
            if fileManager.fileExists(atPath: sharedResolved.appendingPathComponent("img").path) {
                roots.append(sharedResolved)
            }
        }
        let importedResolved = Self.locateAssetsContentRoot(inside: importedSkinDirectory)
        if fileManager.fileExists(atPath: importedResolved.appendingPathComponent("img").path) {
            roots.append(importedResolved)
        }
        if let bundled = bundledSkinDirectory {
            let bundledResolved = Self.locateAssetsContentRoot(inside: bundled)
            if fileManager.fileExists(atPath: bundledResolved.appendingPathComponent("img").path) {
                roots.append(bundledResolved)
            }
        }
        return roots
    }

    private func resolveBackground(named bgName: String, side: ChartVisualSide, songDirectory: URL) -> URL? {
        for ext in ["jpg", "png"] {
            let songLocal = songDirectory.appendingPathComponent("\(bgName).\(ext)")
            if fileManager.fileExists(atPath: songLocal.path) { return songLocal }
            if let hit1080 = assetURL("img/bg/1080/\(bgName).\(ext)") { return hit1080 }
            if let hitBase = assetURL("img/bg/\(bgName).\(ext)") { return hitBase }
        }
        switch side {
        case .colorless:
            return assetURL("img/bg/1080/epilogue.jpg") ?? assetURL("img/bg_colorless.jpg") ?? assetURL("img/bg/1080/base_light.jpg")
        case .conflict, .lephon:
            return assetURL("img/bg/1080/base_conflict.jpg") ?? assetURL("img/bg_byd_dark.jpg")
        case .light:
            return assetURL("img/bg/1080/base_light.jpg") ?? assetURL("img/bg_light.jpg")
        }
    }

    /// Resolves companion foreground layer (`<stem>_clear.png`, `<stem>-clear.png`, `<stem>_diamond.png`)
    /// matching Arcaea's two-layer breathing background artwork (e.g. `vulcanus.jpg` + `vulcanus_clear.png`).
    private func resolveBackgroundOverlay(forBackgroundURL bgURL: URL?, bgName: String) -> URL? {
        let stem = bgURL?.deletingPathExtension().lastPathComponent ?? bgName
        let suffixes = ["_clear.png", "-clear.png", "_diamond.png", "_.png"]
        for suffix in suffixes {
            if let hit = assetURL("img/bg/1080/\(stem)\(suffix)") {
                return hit
            }
        }
        return nil
    }

    private func resolveTrackTexture(bgName: String, side: ChartVisualSide) -> URL? {
        let lower = bgName.lowercased()
        if lower.contains("finale") { return assetURL("img/track_finale.png") ?? assetURL("img/track_dark.png") }
        if lower.contains("tempest") { return assetURL("img/track_tempestissimo.png") ?? assetURL("img/track_dark.png") }
        if lower.contains("pentiment") { return assetURL("img/track_pentiment.png") ?? assetURL("img/track_dark.png") }
        if lower.contains("arcana") { return assetURL("img/track_arcana.png") ?? assetURL("img/track_dark.png") }
        if lower.contains("rei") { return assetURL("img/track_rei.png") ?? assetURL("img/track.png") }
        switch side {
        case .colorless:
            return assetURL("img/track_colorless.png") ?? assetURL("img/track.png")
        case .conflict, .lephon:
            return assetURL("img/track_dark.png") ?? assetURL("img/track_dark_vs.png")
        case .light:
            return assetURL("img/track.png")
        }
    }

    private func registerAvailableFonts() {
        #if canImport(CoreText)
        for root in activeSearchRoots() {
            let fontsDir = root.appendingPathComponent("Fonts", isDirectory: true)
            guard let items = try? fileManager.contentsOfDirectory(at: fontsDir, includingPropertiesForKeys: nil) else {
                continue
            }
            for url in items {
                let ext = url.pathExtension.lowercased()
                guard ext == "ttf" || ext == "otf", !registeredFontURLs.contains(url) else { continue }
                if CTFontManagerRegisterFontsForURL(url as CFURL, .process, nil) {
                    registeredFontURLs.insert(url)
                }
            }
        }
        #endif
    }

    /// Automatically unwraps `assets/Documents/` or a single top-level wrapper folder.
    public static func locateAssetsContentRoot(inside root: URL) -> URL {
        let fm = FileManager.default
        if fm.fileExists(atPath: root.appendingPathComponent("img").path) {
            return root
        }
        let docs = root.appendingPathComponent("Documents", isDirectory: true)
        if fm.fileExists(atPath: docs.appendingPathComponent("img").path) {
            return docs
        }
        if let children = try? fm.contentsOfDirectory(at: root, includingPropertiesForKeys: [.isDirectoryKey])
            .filter({ !$0.lastPathComponent.hasPrefix(".") && $0.lastPathComponent != "__MACOSX" }),
           children.count == 1 {
            let only = children[0]
            if fm.fileExists(atPath: only.appendingPathComponent("img").path) {
                return only
            }
            let nestedDocs = only.appendingPathComponent("Documents", isDirectory: true)
            if fm.fileExists(atPath: nestedDocs.appendingPathComponent("img").path) {
                return nestedDocs
            }
        }
        return root
    }
}
