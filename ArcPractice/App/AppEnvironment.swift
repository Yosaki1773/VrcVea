import Foundation
import Combine
import ChartCore
import AudioSyncEngine
import LibraryManager

#if canImport(ZIPFoundation)
import ZIPFoundation

/// ZIPFoundation-backed archive extractor when linked via SwiftPM in Xcode.
public struct ZIPFoundationExtractor: ZipExtracting {
    public init() {}

    public func extractZip(at archiveURL: URL, to destinationDirectory: URL) throws {
        try FileManager.default.unzipItem(at: archiveURL, to: destinationDirectory)
    }
}
#else
/// Fallback ZIP extractor stub when building without `ZIPFoundation`; wire `ZIPFoundation` in `project.yml`.
public struct FallbackZipExtractor: ZipExtracting {
    public init() {}

    public func extractZip(at archiveURL: URL, to destinationDirectory: URL) throws {
        throw ZipChartImportError.unsafeArchivePath("Link ZIPFoundation in Xcode to enable .zip extraction.")
    }
}
#endif

/// Central dependency container shared across SwiftUI scenes.
@MainActor
public final class AppEnvironment: ObservableObject {
    public let sharedDocumentsDirectory: URL
    public let sharedInboxDirectory: URL
    public let sharedSkinDirectory: URL
    public let documentsRoot: URL
    public let repository: LibraryRepository
    public let themeOverrides: ThemeOverrideManager
    public let preferences: PracticePreferencesStore
    public let audioCache: SpeedAudioCacheStore
    public let zipImporter: ZipChartImporter
    public let batchImporter: BatchPackImporter
    public let skinManager: AssetSkinManager
    #if canImport(UIKit)
    public let packCovers: PackCoverManager
    #endif

    public init() {
        let fm = FileManager.default
        let docs = fm.urls(for: .documentDirectory, in: .userDomainMask).first
            ?? fm.temporaryDirectory
        self.sharedDocumentsDirectory = docs
        let topInbox = docs.appendingPathComponent("Inbox", isDirectory: true)
        let topSkin = docs.appendingPathComponent("SkinAssets", isDirectory: true)
        self.sharedInboxDirectory = topInbox
        self.sharedSkinDirectory = topSkin

        // Create visible top-level folders + README.txt so iPadOS/iOS Files.app immediately indexes `我的 iPad / ArcPractice`
        try? fm.createDirectory(at: topInbox, withIntermediateDirectories: true)
        try? fm.createDirectory(at: topSkin, withIntermediateDirectories: true)
        let readmeURL = docs.appendingPathComponent("使用说明.txt")
        if !fm.fileExists(atPath: readmeURL.path) {
            let guide = """
            ArcPractice 共享目录说明
            1. 曲包导入：把曲包文件夹（如 - Rotaeno）或 .zip 放入 Inbox/ 目录，打开 App 点「导入 → 扫描 Files 共享目录」。
            2. 皮肤包导入：把解压后的 img / audio / Fonts / models / particle 放入 SkinAssets/ 目录，或在 App 内「皮肤与主题」导入 ArcPractice-SkinPack.zip。
            """
            try? Data(guide.utf8).write(to: readmeURL, options: .atomic)
        }

        let root = docs.appendingPathComponent("ArcPracticeLibrary", isDirectory: true)
        self.documentsRoot = root

        let repo = try! LibraryRepository(rootDirectory: root)
        self.repository = repo
        self.themeOverrides = ThemeOverrideManager(
            overridesDirectory: root.appendingPathComponent("Overrides", isDirectory: true)
        )
        self.preferences = PracticePreferencesStore()

        let cachesDir = fm.urls(for: .cachesDirectory, in: .userDomainMask).first
            ?? fm.temporaryDirectory
        #if canImport(AVFoundation)
        let renderer: OfflineSpeedRendering = SignalsmithOfflineSpeedRenderer()
        #else
        fatalError("AVFoundation required on iOS/macOS")
        #endif
        self.audioCache = SpeedAudioCacheStore(
            cacheDirectory: cachesDir.appendingPathComponent("AudioSpeedCache", isDirectory: true),
            maxCacheBytes: 512 * 1024 * 1024,
            renderer: renderer,
            oggDecoder: StbVorbisOggDecoder()
        )

        #if canImport(ZIPFoundation)
        let extractor: ZipExtracting = ZIPFoundationExtractor()
        #else
        let extractor: ZipExtracting = FallbackZipExtractor()
        #endif
        let skinMgr = AssetSkinManager(
            libraryRootDirectory: root,
            sharedSkinDirectory: topSkin,
            extractor: extractor
        )
        self.skinManager = skinMgr
        self.zipImporter = ZipChartImporter(
            repository: repo,
            extractor: extractor,
            dynamicBackgroundNamesProvider: { skinMgr.availableBackgroundNames() }
        )
        self.batchImporter = BatchPackImporter(
            repository: repo,
            extractor: extractor,
            dynamicBackgroundNamesProvider: { skinMgr.availableBackgroundNames() }
        )

        #if canImport(UIKit)
        self.packCovers = PackCoverManager(coversDirectory: repo.packCoversDirectory)
        #endif
    }
}
