import Foundation
import Combine

public struct GlobalThemeOverrideState: Equatable, Codable, Sendable {
    public var isGlobalBackgroundOverrideEnabled: Bool
    public var globalBackgroundFileName: String?
    public var isGlobalTrackOverrideEnabled: Bool
    public var globalTrackFileName: String?
    /// When replacing a 4K custom track texture, enables synthesized 6K outer lane extension (`lane 0` & `lane 5`).
    public var enableSixKeyReplacementCompatibility: Bool

    public init(
        isGlobalBackgroundOverrideEnabled: Bool = false,
        globalBackgroundFileName: String? = nil,
        isGlobalTrackOverrideEnabled: Bool = false,
        globalTrackFileName: String? = nil,
        enableSixKeyReplacementCompatibility: Bool = true
    ) {
        self.isGlobalBackgroundOverrideEnabled = isGlobalBackgroundOverrideEnabled
        self.globalBackgroundFileName = globalBackgroundFileName
        self.isGlobalTrackOverrideEnabled = isGlobalTrackOverrideEnabled
        self.globalTrackFileName = globalTrackFileName
        self.enableSixKeyReplacementCompatibility = enableSixKeyReplacementCompatibility
    }
}

/// Manages full-library background & track replacement and instant one-tap restoration,
/// storing override assets separately so original song backgrounds and default tracks are never mutated.
public final class ThemeOverrideManager: ObservableObject {
    public let overridesDirectory: URL
    public let backgroundOverrideURL: URL
    public let trackOverrideURL: URL
    private let stateFileURL: URL
    private let fileManager = FileManager.default

    @Published public private(set) var state: GlobalThemeOverrideState = GlobalThemeOverrideState()
    @Published public private(set) var assetRevision: Int = 0

    public init(overridesDirectory: URL) {
        self.overridesDirectory = overridesDirectory
        self.backgroundOverrideURL = overridesDirectory.appendingPathComponent("global_background.png")
        self.trackOverrideURL = overridesDirectory.appendingPathComponent("global_track.png")
        self.stateFileURL = overridesDirectory.appendingPathComponent("theme_override_state.json")
        try? fileManager.createDirectory(at: overridesDirectory, withIntermediateDirectories: true)
        loadState()
    }

    public func replaceGlobalBackground(withImageData data: Data) throws {
        try fileManager.createDirectory(at: overridesDirectory, withIntermediateDirectories: true)
        try data.write(to: backgroundOverrideURL, options: .atomic)
        state.isGlobalBackgroundOverrideEnabled = true
        state.globalBackgroundFileName = backgroundOverrideURL.lastPathComponent
        saveState()
        assetRevision += 1
    }

    public func replaceGlobalTrack(withImageData data: Data) throws {
        try fileManager.createDirectory(at: overridesDirectory, withIntermediateDirectories: true)
        try data.write(to: trackOverrideURL, options: .atomic)
        state.isGlobalTrackOverrideEnabled = true
        state.globalTrackFileName = trackOverrideURL.lastPathComponent
        saveState()
        assetRevision += 1
    }

    public func setSixKeyReplacementCompatibility(_ enabled: Bool) {
        state.enableSixKeyReplacementCompatibility = enabled
        saveState()
    }

    public func restoreGlobalBackground() {
        try? fileManager.removeItem(at: backgroundOverrideURL)
        state.isGlobalBackgroundOverrideEnabled = false
        state.globalBackgroundFileName = nil
        saveState()
        assetRevision += 1
    }

    public func restoreGlobalTrack() {
        try? fileManager.removeItem(at: trackOverrideURL)
        state.isGlobalTrackOverrideEnabled = false
        state.globalTrackFileName = nil
        saveState()
        assetRevision += 1
    }

    public func restoreAllOverrides() {
        restoreGlobalBackground()
        restoreGlobalTrack()
    }

    /// Resolves the active background image URL for a song (returns global override if enabled, else song default).
    public func resolvedBackgroundURL(defaultSongBackgroundURL: URL?) -> URL? {
        if state.isGlobalBackgroundOverrideEnabled && fileManager.fileExists(atPath: backgroundOverrideURL.path) {
            return backgroundOverrideURL
        }
        return defaultSongBackgroundURL
    }

    /// Resolves the active track texture URL and whether 6K replacement compatibility slicing should activate.
    public func resolvedTrackTexture(defaultTrackURL: URL?) -> (url: URL?, isReplacementMode: Bool) {
        if state.isGlobalTrackOverrideEnabled && fileManager.fileExists(atPath: trackOverrideURL.path) {
            return (trackOverrideURL, state.enableSixKeyReplacementCompatibility)
        }
        return (defaultTrackURL, false)
    }

    private func loadState() {
        guard fileManager.fileExists(atPath: stateFileURL.path),
              let data = try? Data(contentsOf: stateFileURL),
              let decoded = try? JSONDecoder().decode(GlobalThemeOverrideState.self, from: data) else {
            return
        }
        state = decoded
    }

    private func saveState() {
        guard let data = try? JSONEncoder().encode(state) else { return }
        try? data.write(to: stateFileURL, options: .atomic)
    }
}
