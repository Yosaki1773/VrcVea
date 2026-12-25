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
        let skinMgr = AssetSkinManager(libraryRootDirectory: root, extractor: extractor)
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
