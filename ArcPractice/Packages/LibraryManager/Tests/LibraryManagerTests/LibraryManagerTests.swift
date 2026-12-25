import XCTest
@testable import LibraryManager

final class LibraryManagerTests: XCTestCase {
    func testFourSpaceUTF8SonglistSerializationAndUndo() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: tmp, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tmp) }

        let repo = try LibraryRepository(rootDirectory: tmp)
        try repo.createCategory(id: "pack_cat", title: "联动曲包")
        try repo.createPack(PackEntry(id: "nihil", nameLocalized: ["en": "Absolute Nihil"], category: "pack_cat"))

        let song = SongEntry(
            id: "nihil_alterego",
            titleLocalized: ["en": "ALTER EGO", "zh-Hans": "ALTER EGO"],
            artist: "Yuta Imai vs Qlarabelle",
            bpm: "195",
            bpmBase: 195.0,
            set: "nihil",
            category: "pack_cat",
            bg: "nihil_conflict",
            difficulties: [DifficultyEntry(ratingClass: 2, rating: 10), DifficultyEntry(ratingClass: 4, rating: 11)]
        )
        try repo.upsertSong(song)

        // Verify strict UTF-8 (no BOM), 4-space indentation, and unescaped `/`
        let rawData = try Data(contentsOf: repo.songlistURL)
        XCTAssertFalse(rawData.starts(with: [0xEF, 0xBB, 0xBF]), "songlist must not contain UTF-8 BOM")
        let text = try XCTUnwrap(String(data: rawData, encoding: .utf8))
        XCTAssertTrue(text.contains("\n    \"songs\": [\n        {\n            \"id\": \"nihil_alterego\""))

        // Move song -> verify -> Undo last change -> restored!
        try repo.moveSong(id: "nihil_alterego", toPack: "base")
        XCTAssertEqual(repo.songlist.songs.first?.set, "base")
        XCTAssertTrue(repo.canUndoLastChange)

        try repo.undoLastChange()
        XCTAssertEqual(repo.songlist.songs.first?.set, "nihil")
        XCTAssertFalse(repo.canUndoLastChange)
    }

    func testAspectFillCropUpscaleAndCenterCrop() {
        // Small portrait image (128x200) -> 512x512 target must upscale by 4.0x and center crop vertically
        let small = AspectFillCropRect.compute(sourceWidth: 128, sourceHeight: 200, targetWidth: 512, targetHeight: 512)
        XCTAssertEqual(small.scaleFactor, 4.0, accuracy: 1e-6)
        XCTAssertEqual(small.scaledWidth, 512.0, accuracy: 1e-6)
        XCTAssertEqual(small.scaledHeight, 800.0, accuracy: 1e-6)
        XCTAssertEqual(small.drawOriginX, 0.0, accuracy: 1e-6)
        XCTAssertEqual(small.drawOriginY, -144.0, accuracy: 1e-6)

        // Wide landscape image (1920x1080) -> 512x512 target must center crop horizontally
        let wide = AspectFillCropRect.compute(sourceWidth: 1920, sourceHeight: 1080, targetWidth: 512, targetHeight: 512)
        XCTAssertEqual(wide.scaledHeight, 512.0, accuracy: 1e-6)
        XCTAssertGreaterThan(wide.scaledWidth, 512.0)
        XCTAssertEqual(wide.drawOriginY, 0.0, accuracy: 1e-6)
        XCTAssertLessThan(wide.drawOriginX, 0.0)

        // Standard 403x717 portrait pack card default dimensions
        let portraitCard = AspectFillCropRect.compute(sourceWidth: 512, sourceHeight: 512)
        XCTAssertEqual(portraitCard.scaledHeight, 717.0, accuracy: 1e-6)
        XCTAssertGreaterThan(portraitCard.scaledWidth, 403.0)
        XCTAssertLessThan(portraitCard.drawOriginX, 0.0)
    }

    func testThemeOverrideReplaceAndRestore() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tmp) }

        let mgr = ThemeOverrideManager(overridesDirectory: tmp)
        XCTAssertFalse(mgr.state.isGlobalBackgroundOverrideEnabled)
        XCTAssertFalse(mgr.state.isGlobalTrackOverrideEnabled)

        try mgr.replaceGlobalBackground(withImageData: Data([0x89, 0x50, 0x4E, 0x47]))
        try mgr.replaceGlobalTrack(withImageData: Data([0x89, 0x50, 0x4E, 0x47]))
        XCTAssertTrue(mgr.state.isGlobalBackgroundOverrideEnabled)
        XCTAssertTrue(mgr.resolvedTrackTexture(defaultTrackURL: nil).isReplacementMode)

        mgr.restoreAllOverrides()
        XCTAssertFalse(mgr.state.isGlobalBackgroundOverrideEnabled)
        XCTAssertFalse(mgr.state.isGlobalTrackOverrideEnabled)
        XCTAssertFalse(mgr.resolvedTrackTexture(defaultTrackURL: nil).isReplacementMode)
    }

    func testBatchPackFolderImportAndSingleStepUndo() throws {
        // Pack name normalization
        let r = BatchPackImporter.normalizePackName("- Rotaeno")
        XCTAssertEqual(r.id, "rotaeno")
        XCTAssertEqual(r.displayName, "Rotaeno")

        let n = BatchPackImporter.normalizePackName("- Absolute Nihil")
        XCTAssertEqual(n.id, "absolute_nihil")
        XCTAssertEqual(n.displayName, "Absolute Nihil")

        // Real workspace pack folder test (skips gracefully in CI when media packs aren't committed)
        let workspaceRoot = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent() // LibraryManagerTests
            .deletingLastPathComponent() // Tests
            .deletingLastPathComponent() // LibraryManager
            .deletingLastPathComponent() // Packages
            .deletingLastPathComponent() // ArcPractice
            .deletingLastPathComponent() // Practice root
        let rotaenoDir = workspaceRoot.appendingPathComponent("- Rotaeno", isDirectory: true)
        try XCTSkipUnless(FileManager.default.fileExists(atPath: rotaenoDir.path), "- Rotaeno pack not present")

        let tmpLib = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tmpLib) }

        struct NoOpExtractor: ZipExtracting {
            func extractZip(at archiveURL: URL, to destinationDirectory: URL) throws {}
        }

        let repo = try LibraryRepository(rootDirectory: tmpLib)
        let importer = BatchPackImporter(repository: repo, extractor: NoOpExtractor())

        let report = try importer.importExternalURL(rotaenoDir)
        XCTAssertEqual(report.packID, "rotaeno")
        XCTAssertEqual(report.packDisplayName, "Rotaeno")
        XCTAssertTrue(report.didCreatePack)
        XCTAssertEqual(report.importedSongs.count, 5)
        XCTAssertEqual(report.totalAFFCount, 18)
        XCTAssertTrue(report.failedSongs.isEmpty)
        XCTAssertEqual(repo.songlist.songs.count, 5)

        // Single-step Undo rolls back the entire 5-song pack import and copied song folders
        XCTAssertTrue(repo.canUndoLastChange)
        try repo.undoLastChange()
        XCTAssertEqual(repo.songlist.songs.count, 0)
        XCTAssertFalse(repo.packlist.packs.contains(where: { $0.id == "rotaeno" }))
    }

    func testAssetSkinManagerSideResolutionAndDocumentsUnwrapping() throws {
        XCTAssertEqual(ChartVisualSide.resolve(songSide: 0, bgName: "base_light"), .light)
        XCTAssertEqual(ChartVisualSide.resolve(songSide: 1, bgName: "base_conflict"), .conflict)
        XCTAssertEqual(ChartVisualSide.resolve(songSide: 2, bgName: "epilogue"), .colorless)
        XCTAssertEqual(ChartVisualSide.resolve(songSide: 0, bgName: "alterego"), .conflict)

        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tmp) }

        // Create a mock `assets/Documents/` tree with Light + Conflict track, tap.wav, arc.wav
        let mockAssets = tmp.appendingPathComponent("assets/Documents", isDirectory: true)
        let imgDir = mockAssets.appendingPathComponent("img", isDirectory: true)
        let audioDir = mockAssets.appendingPathComponent("audio", isDirectory: true)
        let bg1080Dir = mockAssets.appendingPathComponent("img/bg/1080", isDirectory: true)
        try FileManager.default.createDirectory(at: imgDir, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: audioDir, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: bg1080Dir, withIntermediateDirectories: true)
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("track_dark.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("note_dark.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("skylabel.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("burst_mini.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("touch_effect.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("hp_bar_overflow.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("hp_bar_course_grid.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("bgshape-pause.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("shutter_l.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("shutter_r.png"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: imgDir.appendingPathComponent("clear_pure.png"))
        let gradeDir = imgDir.appendingPathComponent("grade", isDirectory: true)
        try FileManager.default.createDirectory(at: gradeDir, withIntermediateDirectories: true)
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: gradeDir.appendingPathComponent("explus.png"))
        try Data([0xFF, 0xD8, 0xFF]).write(to: bg1080Dir.appendingPathComponent("aegleseeker.jpg"))
        try Data([0xFF, 0xD8, 0xFF]).write(to: bg1080Dir.appendingPathComponent("vulcanus.jpg"))
        try Data([0x89, 0x50, 0x4E, 0x47]).write(to: bg1080Dir.appendingPathComponent("vulcanus_clear.png"))
        try Data("RIFF".utf8).write(to: audioDir.appendingPathComponent("tap.wav"))
        try Data("RIFF".utf8).write(to: audioDir.appendingPathComponent("arc.wav"))
        try Data("RIFF".utf8).write(to: audioDir.appendingPathComponent("track_pure.wav"))
        try Data("RIFF".utf8).write(to: audioDir.appendingPathComponent("shutter_close.wav"))
        try Data("RIFF".utf8).write(to: audioDir.appendingPathComponent("shutter_open.wav"))

        let libRoot = tmp.appendingPathComponent("Lib", isDirectory: true)
        let skinMgr = AssetSkinManager(libraryRootDirectory: libRoot, bundledSkinDirectory: nil)
        try skinMgr.importSkinSource(at: tmp.appendingPathComponent("assets", isDirectory: true))
        XCTAssertTrue(skinMgr.statusSummary.isExternalOrBundledSkinActive)
        XCTAssertTrue(skinMgr.statusSummary.hasNativeTapAndArcSFX)
        XCTAssertTrue(skinMgr.availableBackgroundNames().contains("aegleseeker"))

        let overrides = ThemeOverrideManager(overridesDirectory: tmp.appendingPathComponent("Overrides", isDirectory: true))
        let conflictSong = SongEntry(id: "alterego", titleLocalized: ["en": "ALTER EGO"], artist: "Yuta", side: 1, bg: "alterego")
        let resolved = skinMgr.resolveGameplaySkin(for: conflictSong, songDirectory: tmp, themeOverrides: overrides)
        XCTAssertEqual(resolved.side, .conflict)
        XCTAssertEqual(resolved.trackURL?.lastPathComponent, "track_dark.png")
        XCTAssertEqual(resolved.tapNoteURL?.lastPathComponent, "note_dark.png")
        XCTAssertEqual(resolved.skyLabelURL?.lastPathComponent, "skylabel.png")
        XCTAssertEqual(resolved.burstFlareURL?.lastPathComponent, "burst_mini.png")
        XCTAssertEqual(resolved.touchEffectSheetURL?.lastPathComponent, "touch_effect.png")
        XCTAssertEqual(resolved.hpBarFillURL?.lastPathComponent, "hp_bar_overflow.png")
        XCTAssertEqual(resolved.hpBarGridURL?.lastPathComponent, "hp_bar_course_grid.png")
        XCTAssertEqual(resolved.pauseBackingURL?.lastPathComponent, "bgshape-pause.png")
        XCTAssertEqual(resolved.shutterLeftURL?.lastPathComponent, "shutter_l.png")
        XCTAssertEqual(resolved.shutterRightURL?.lastPathComponent, "shutter_r.png")
        XCTAssertEqual(resolved.clearPureBannerURL?.lastPathComponent, "clear_pure.png")
        XCTAssertEqual(resolved.tapAudioURL?.lastPathComponent, "tap.wav")
        XCTAssertEqual(resolved.arcAudioURL?.lastPathComponent, "arc.wav")
        XCTAssertEqual(resolved.trackPureAudioURL?.lastPathComponent, "track_pure.wav")
        XCTAssertEqual(resolved.shutterCloseAudioURL?.lastPathComponent, "shutter_close.wav")
        XCTAssertEqual(resolved.shutterOpenAudioURL?.lastPathComponent, "shutter_open.wav")
        XCTAssertEqual(skinMgr.resolveGradeImageURL(forScore: 10_001_542)?.lastPathComponent, "explus.png")

        let vulcanusSong = SongEntry(id: "vulcanus", titleLocalized: ["en": "Vulcanus"], artist: "Team Grimoire", side: 0, bg: "vulcanus")
        let resolvedVulcanus = skinMgr.resolveGameplaySkin(for: vulcanusSong, songDirectory: tmp, themeOverrides: overrides)
        XCTAssertEqual(resolvedVulcanus.backgroundURL?.lastPathComponent, "vulcanus.jpg")
        XCTAssertEqual(resolvedVulcanus.backgroundOverlayURL?.lastPathComponent, "vulcanus_clear.png")
    }
}
