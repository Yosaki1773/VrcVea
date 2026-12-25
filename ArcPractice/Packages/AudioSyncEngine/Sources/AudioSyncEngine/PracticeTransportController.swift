import Foundation
import ChartCore

public struct LoopRange: Equatable, Sendable {
    public var startMs: Double
    public var endMs: Double
    public var isEnabled: Bool

    public init(startMs: Double = 0.0, endMs: Double = 0.0, isEnabled: Bool = false) {
        self.startMs = startMs
        self.endMs = max(startMs, endMs)
        self.isEnabled = isEnabled
    }

    /// Enforces minimum 1000ms loop span matching PracticeTimeline A/B handle behavior.
    public var isValid: Bool {
        isEnabled && endMs >= startMs + 1000.0
    }
}

public enum AutoPlayTriggerKind: Equatable, Sendable {
    case tap(lane: Int)
    case holdStart(lane: Int)
    case arcTap
}

public struct AutoPlayTrigger: Equatable, Sendable {
    public let timeMs: Int
    public let kind: AutoPlayTriggerKind
    public let timingGroupID: Int
}

public struct PracticeFrameOutput: Equatable, Sendable {
    public let clockSample: ClockFrameSample
    public let visualSnapshot: ChartVisualSnapshot
    public let judgment: JudgmentFrameResult
    public let autoPlayTriggers: [AutoPlayTrigger]
    public let didLoopRestart: Bool
    public let loopIterationCount: Int
}

/// High-level practice transport orchestrating:
/// - 0.01× speed switching (1.00× direct original bypass / non-1.00× Signalsmith 32-bit float cached audio)
/// - Base-rate device offset calibration & 8%-slew high-refresh monotonic sync
/// - Strict 3.000s wall-clock segment lead-in
/// - Multi-touch `JudgmentEngine` + AutoPlay + low-latency hit SFX dispatch
/// - A-B segment loop & instant replay with deterministic `camera`/`scenecontrol` & judgment reset
/// - Timeline scrubbing with zero judgment and instant visual state restoration
public final class PracticeTransportController {
    public let document: ChartDocument
    public let timingEngine: ChartTimingEngine
    public let stateReplayer: ChartStateReplayer
    public let judgmentEngine: JudgmentEngine
    public let clock: HighRefreshClock
    public let backend: AudioPlaybackBackend

    public var isAutoPlayEnabled: Bool = false
    public var loopRange: LoopRange = LoopRange()
    public private(set) var activeAsset: ResolvedAudioAsset?
    public private(set) var loopIterationCount: Int = 0

    private let judgableTriggers: [AutoPlayTrigger]
    private var nextAutoPlayIndex: Int = 0
    private var pendingTouches: [TouchContactSample] = []

    public init(
        document: ChartDocument,
        backend: AudioPlaybackBackend,
        clockConfig: HighRefreshClockConfig = HighRefreshClockConfig(),
        speedConfig: PlaybackSpeedConfig = PlaybackSpeedConfig(),
        userAudioOffsetBaseMs: Double = 0.0,
        judgeOffsetBaseMs: Double = 0.0
    ) {
        self.document = document
        let tEngine = ChartTimingEngine(document: document)
        self.timingEngine = tEngine
        self.stateReplayer = ChartStateReplayer(document: document, timingEngine: tEngine)
        let jEngine = JudgmentEngine(document: document, timingEngine: tEngine)
        jEngine.judgeOffsetBaseMs = judgeOffsetBaseMs
        self.judgmentEngine = jEngine
        self.backend = backend
        self.clock = HighRefreshClock(
            config: clockConfig,
            speedConfig: speedConfig,
            chartAudioOffsetMs: Double(document.header.audioOffsetMs),
            userAudioOffsetBaseMs: userAudioOffsetBaseMs,
            hardwareOutputLatencyMs: backend.hardwareOutputLatencyMs
        )
        self.judgableTriggers = Self.buildJudgableTriggers(from: document)
    }

    public func updateCalibration(userAudioOffsetBaseMs: Double, judgeOffsetBaseMs: Double) {
        clock.updateUserAudioOffsetBaseMs(userAudioOffsetBaseMs)
        judgmentEngine.judgeOffsetBaseMs = judgeOffsetBaseMs
    }

    /// Updates active multi-touch contacts projected from `InteractiveMetalTrackView`.
    public func setTouchContacts(_ contacts: [TouchContactSample]) {
        self.pendingTouches = contacts
    }

    /// Loads a resolved audio asset (from `SpeedAudioCacheStore`) into the playback backend.
    public func attachResolvedAudio(_ asset: ResolvedAudioAsset, speedConfig: PlaybackSpeedConfig, atHostTime hostSec: Double) throws {
        self.activeAsset = asset
        self.clock.updateSpeedConfig(speedConfig, atHostTime: hostSec)
        self.clock.updateHardwareOutputLatencyMs(backend.hardwareOutputLatencyMs)
        try backend.load(audioURL: asset.playbackURL)
    }

    /// Starts practice from `segmentStartMs` with an absolute 3.000s wall-clock lead-in.
    public func startWithLeadIn(atSegmentStartMs segmentStartMs: Double, atHostTime hostSec: Double) {
        backend.stop()
        resetCursorsAndJudgment(toChartTimeMs: segmentStartMs)
        clock.startLeadIn(toSegmentStartMs: segmentStartMs, atHostTime: hostSec)
    }

    /// Instant replay from loop start (when A-B loop is valid) or from 0ms.
    public func replay(atHostTime hostSec: Double) {
        let targetStart = loopRange.isValid ? loopRange.startMs : 0.0
        startWithLeadIn(atSegmentStartMs: targetStart, atHostTime: hostSec)
    }

    public func pause(atHostTime hostSec: Double) {
        clock.pause(atHostTime: hostSec)
        backend.stop()
    }

    /// Resumes from pause with a single audio start call and a fresh monotonic anchor.
    public func resume(atHostTime hostSec: Double) throws {
        let resumeChartMs = clock.resume(atHostTime: hostSec)
        let audioMs = clock.audioBufferTimeMs(
            forChartTimeMs: resumeChartMs,
            usingPreRenderedSpeedCache: activeAsset?.isPreRenderedSpeedFile ?? false
        )
        try backend.play(fromAudioBufferMs: audioMs)
    }

    /// Timeline scrubbing: immediately halts audio, suspends judgment, resets future notes, and returns restored visual state.
    public func scrub(toChartTimeMs chartTimeMs: Double) -> ChartVisualSnapshot {
        backend.stop()
        clock.scrub(toChartTimeMs: chartTimeMs)
        resetCursorsAndJudgment(toChartTimeMs: chartTimeMs)
        return stateReplayer.evaluate(at: chartTimeMs, isScrubbing: true)
    }

    /// Finishes scrubbing and either enters the 3.000s lead-in or stays paused at the scrubbed position.
    public func endScrub(
        atChartTimeMs chartTimeMs: Double,
        startLeadIn: Bool,
        atHostTime hostSec: Double
    ) {
        if startLeadIn {
            startWithLeadIn(atSegmentStartMs: chartTimeMs, atHostTime: hostSec)
        } else {
            backend.stop()
            clock.scrub(toChartTimeMs: chartTimeMs)
            clock.pause(atHostTime: hostSec)
            resetCursorsAndJudgment(toChartTimeMs: chartTimeMs)
        }
    }

    /// Drives one display frame (60Hz / 120Hz).
    public func tick(atHostTime hostSec: Double) throws -> PracticeFrameOutput {
        let usingSpeedCache = activeAsset?.isPreRenderedSpeedFile ?? false
        var sample = clock.sample(
            atHostTime: hostSec,
            usingPreRenderedSpeedCache: usingSpeedCache,
            audioTimeProvider: { [weak backend] in
                backend?.queryCurrentAudioBufferMs()
            }
        )

        if sample.didCompleteLeadIn {
            let audioMs = clock.audioBufferTimeMs(
                forChartTimeMs: sample.chartTimeMs,
                usingPreRenderedSpeedCache: usingSpeedCache
            )
            try backend.play(fromAudioBufferMs: audioMs)
        }

        var didLoop = false
        if loopRange.isValid, sample.phase == .playing, sample.chartTimeMs >= loopRange.endMs {
            didLoop = true
            loopIterationCount += 1
            startWithLeadIn(atSegmentStartMs: loopRange.startMs, atHostTime: hostSec)
            sample = clock.sample(
                atHostTime: hostSec,
                usingPreRenderedSpeedCache: usingSpeedCache,
                audioTimeProvider: nil
            )
        }

        var firedTriggers: [AutoPlayTrigger] = []
        if isAutoPlayEnabled && !sample.judgmentSuspended && sample.phase == .playing {
            while nextAutoPlayIndex < judgableTriggers.count {
                let trigger = judgableTriggers[nextAutoPlayIndex]
                if Double(trigger.timeMs) <= sample.chartTimeMs {
                    firedTriggers.append(trigger)
                    nextAutoPlayIndex += 1
                } else {
                    break
                }
            }
        }

        // Consume one-frame `isNewTouchDown` flags after passing to JudgmentEngine
        let frameTouches = pendingTouches
        if pendingTouches.contains(where: \.isNewTouchDown) {
            pendingTouches = pendingTouches.map {
                TouchContactSample(
                    touchID: $0.touchID,
                    groundLane: $0.groundLane,
                    skyWorldX: $0.skyWorldX,
                    skyWorldY: $0.skyWorldY,
                    isNewTouchDown: false
                )
            }
        }

        let judgmentResult = judgmentEngine.update(
            chartTimeMs: sample.chartTimeMs,
            hostRealSec: hostSec,
            playbackRate: clock.speedConfig.playbackRate,
            isAutoPlay: isAutoPlayEnabled,
            judgmentSuspended: sample.judgmentSuspended || sample.phase != .playing,
            touches: frameTouches
        )

        for sfx in judgmentResult.soundTriggers {
            switch sfx {
            case .tap: backend.playHitSound(.tap)
            case .skyTap: backend.playHitSound(.skyTap)
            case .arcTick: backend.playHitSound(.arcTick)
            case .custom(let name): backend.playHitSound(.custom(name))
            }
        }

        let snapshot = stateReplayer.evaluate(
            at: sample.chartTimeMs,
            isScrubbing: sample.judgmentSuspended
        )

        return PracticeFrameOutput(
            clockSample: sample,
            visualSnapshot: snapshot,
            judgment: judgmentResult,
            autoPlayTriggers: firedTriggers,
            didLoopRestart: didLoop,
            loopIterationCount: loopIterationCount
        )
    }

    // MARK: - Helpers

    private func resetCursorsAndJudgment(toChartTimeMs chartTimeMs: Double) {
        judgmentEngine.reset(toChartTimeMs: chartTimeMs)
        var lo = 0
        var hi = judgableTriggers.count
        while lo < hi {
            let mid = (lo + hi) >> 1
            if Double(judgableTriggers[mid].timeMs) < chartTimeMs {
                lo = mid + 1
            } else {
                hi = mid
            }
        }
        nextAutoPlayIndex = lo
    }

    private static func buildJudgableTriggers(from document: ChartDocument) -> [AutoPlayTrigger] {
        var triggers: [AutoPlayTrigger] = []
        for group in document.timingGroups where !group.attributes.noInput {
            for tap in group.taps {
                triggers.append(AutoPlayTrigger(timeMs: tap.timeMs, kind: .tap(lane: tap.lane), timingGroupID: group.id))
            }
            for hold in group.holds {
                triggers.append(AutoPlayTrigger(timeMs: hold.startTimeMs, kind: .holdStart(lane: hold.lane), timingGroupID: group.id))
            }
            for arc in group.arcs {
                for at in arc.arcTaps {
                    triggers.append(AutoPlayTrigger(timeMs: at.timeMs, kind: .arcTap, timingGroupID: group.id))
                }
            }
        }
        triggers.sort { $0.timeMs < $1.timeMs }
        return triggers
    }
}
