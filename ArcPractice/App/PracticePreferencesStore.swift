import Foundation
import Combine
import ChartCore

/// Persists practice UI opacity settings, playback preferences, and separated audio/judgment offsets in `UserDefaults`.
public final class PracticePreferencesStore: ObservableObject {
    private enum Keys {
        static let panelOpacity = "arc_practice_panel_opacity"
        static let entryButtonOpacity = "arc_practice_entry_button_opacity"
        static let rateCenti = "arc_practice_rate_centi"
        static let preservePitch = "arc_practice_preserve_pitch"
        static let scrollFollowsRate = "arc_practice_scroll_follows_rate"
        static let baseScrollSpeed = "arc_practice_base_scroll_speed"
        static let autoPlay = "arc_practice_auto_play"
        static let userAudioOffsetBaseMs = "arc_practice_user_audio_offset_base_ms"
        static let judgeOffsetBaseMs = "arc_practice_judge_offset_base_ms"
        static let showEarlyLateHints = "arc_practice_show_early_late_hints"
    }

    private let defaults: UserDefaults

    @Published public var panelOpacity: Double {
        didSet {
            let clamped = min(max(panelOpacity, 0.15), 1.0)
            if clamped != panelOpacity { panelOpacity = clamped; return }
            defaults.set(clamped, forKey: Keys.panelOpacity)
        }
    }

    @Published public var entryButtonOpacity: Double {
        didSet {
            let clamped = min(max(entryButtonOpacity, 0.10), 1.0)
            if clamped != entryButtonOpacity { entryButtonOpacity = clamped; return }
            defaults.set(clamped, forKey: Keys.entryButtonOpacity)
        }
    }

    @Published public var speedConfig: PlaybackSpeedConfig {
        didSet {
            defaults.set(speedConfig.rateCenti, forKey: Keys.rateCenti)
            defaults.set(speedConfig.preservePitch, forKey: Keys.preservePitch)
            defaults.set(speedConfig.scrollFollowsRate, forKey: Keys.scrollFollowsRate)
            defaults.set(speedConfig.baseScrollSpeed, forKey: Keys.baseScrollSpeed)
        }
    }

    @Published public var autoPlayEnabled: Bool {
        didSet { defaults.set(autoPlayEnabled, forKey: Keys.autoPlay) }
    }

    /// 1.00× base-rate device audio offset (ms). Scaled dynamically by `round(base * rate)` at runtime without overwriting this setting.
    @Published public var userAudioOffsetBaseMs: Int {
        didSet {
            let clamped = min(max(userAudioOffsetBaseMs, -500), 500)
            if clamped != userAudioOffsetBaseMs { userAudioOffsetBaseMs = clamped; return }
            defaults.set(clamped, forKey: Keys.userAudioOffsetBaseMs)
        }
    }

    /// Separate touch judgment timing offset (real wall-clock ms) so visual sync and tap feel calibrate independently.
    @Published public var judgeOffsetBaseMs: Int {
        didSet {
            let clamped = min(max(judgeOffsetBaseMs, -300), 300)
            if clamped != judgeOffsetBaseMs { judgeOffsetBaseMs = clamped; return }
            defaults.set(clamped, forKey: Keys.judgeOffsetBaseMs)
        }
    }

    /// Displays floating `EARLY` / `LATE` timing tags directly above non-Shiny Pure & Far badges.
    @Published public var showEarlyLateHints: Bool {
        didSet { defaults.set(showEarlyLateHints, forKey: Keys.showEarlyLateHints) }
    }

    public init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        let storedPanel = defaults.object(forKey: Keys.panelOpacity) as? Double ?? 0.86
        let storedEntry = defaults.object(forKey: Keys.entryButtonOpacity) as? Double ?? 0.72
        let rateCenti = defaults.object(forKey: Keys.rateCenti) as? Int ?? 100
        let preservePitch = defaults.object(forKey: Keys.preservePitch) as? Bool ?? true
        let scrollFollows = defaults.object(forKey: Keys.scrollFollowsRate) as? Bool ?? true
        let baseSpeed = defaults.object(forKey: Keys.baseScrollSpeed) as? Double ?? 4.5
        let autoPlay = defaults.object(forKey: Keys.autoPlay) as? Bool ?? false
        let audioOff = defaults.object(forKey: Keys.userAudioOffsetBaseMs) as? Int ?? 0
        let judgeOff = defaults.object(forKey: Keys.judgeOffsetBaseMs) as? Int ?? 0
        let showEL = defaults.object(forKey: Keys.showEarlyLateHints) as? Bool ?? true

        self.panelOpacity = min(max(storedPanel, 0.15), 1.0)
        self.entryButtonOpacity = min(max(storedEntry, 0.10), 1.0)
        self.speedConfig = PlaybackSpeedConfig(
            rateCenti: rateCenti,
            preservePitch: preservePitch,
            scrollFollowsRate: scrollFollows,
            baseScrollSpeed: baseSpeed
        )
        self.autoPlayEnabled = autoPlay
        self.userAudioOffsetBaseMs = min(max(audioOff, -500), 500)
        self.judgeOffsetBaseMs = min(max(judgeOff, -300), 300)
        self.showEarlyLateHints = showEL
    }
}
