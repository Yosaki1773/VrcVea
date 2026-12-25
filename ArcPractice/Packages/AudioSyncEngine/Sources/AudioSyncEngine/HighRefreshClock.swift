import Foundation
import ChartCore

// MARK: - Clock State & Telemetry

public enum ClockPhase: Equatable, Sendable {
    case idle
    /// Absolute wall-clock lead-in (default 3.000s regardless of playback speed).
    case leadIn(segmentStartMs: Double, remainingWallSec: Double)
    case playing
    case paused
    case scrubbing
}

public struct ClockFrameSample: Equatable, Sendable {
    public let phase: ClockPhase
    /// Current chart timeline position in milliseconds (may be negative during lead-in or negative offset).
    public let chartTimeMs: Double
    /// Remaining wall-clock seconds in lead-in (`0` when not in lead-in).
    public let leadInRemainingSec: Double
    /// `true` on the exact frame where lead-in completes and audio playback should start.
    public let didCompleteLeadIn: Bool
    /// `true` during scrubbing or lead-in when judgment must be suppressed.
    public let judgmentSuspended: Bool
}

public struct ClockSyncTelemetry: Equatable, Sendable {
    public var totalFramesSampled: Int = 0
    public var audioBufferQueries: Int = 0
    public var driftCorrectionsApplied: Int = 0
    public var staleSamplesRejected: Int = 0
    public var lastMeasuredDriftMs: Double = 0.0
    public var maxObservedDriftMs: Double = 0.0
}

public struct HighRefreshClockConfig: Equatable, Sendable {
    /// Absolute wall-clock duration of segment lead-in (seconds).
    public var absoluteLeadInSeconds: Double
    /// Active post-start / post-resume sync convergence window (wall-clock seconds).
    public var startupSyncWindowSeconds: Double
    /// Poll interval inside the startup sync window (default 0.032s = 32ms; never per-frame at 120/144Hz).
    public var startupPollIntervalSeconds: Double
    /// Low-frequency background drift check interval after startup window expires (seconds).
    public var steadyStatePollIntervalSeconds: Double
    /// Optional grace period right after start/resume before first audio buffer poll (seconds).
    public var postStartSettlingSeconds: Double
    /// Base 1.00× audio-block deadband (wall-clock ms). Scaled by `playbackRate` into chart-ms (`24.0 * rate`).
    public var baseAudioBlockMarginMs: Double
    /// Maximum fraction of forward motion slewed per frame (`0.08` preserves >= 92% forward motion, zero stalls/reversals).
    public var maxSlewRateFraction: Double

    public init(
        absoluteLeadInSeconds: Double = 3.0,
        startupSyncWindowSeconds: Double = 3.0,
        startupPollIntervalSeconds: Double = 0.032,
        steadyStatePollIntervalSeconds: Double = 0.85,
        postStartSettlingSeconds: Double = 0.064,
        baseAudioBlockMarginMs: Double = 24.0,
        maxSlewRateFraction: Double = 0.08
    ) {
        self.absoluteLeadInSeconds = absoluteLeadInSeconds
        self.startupSyncWindowSeconds = startupSyncWindowSeconds
        self.startupPollIntervalSeconds = startupPollIntervalSeconds
        self.steadyStatePollIntervalSeconds = steadyStatePollIntervalSeconds
        self.postStartSettlingSeconds = postStartSettlingSeconds
        self.baseAudioBlockMarginMs = baseAudioBlockMarginMs
        self.maxSlewRateFraction = min(max(maxSlewRateFraction, 0.01), 0.25)
    }
}

/// High-refresh-rate (60Hz–240Hz) monotonic audio-visual clock incorporating:
///
/// 1. **Base-Rate Device Offset Calibration**:
///    - `chartAudioOffsetMs` (from AFF `AudioOffset`) is in chart-ms and does NOT scale with playback rate.
///    - `userAudioOffsetBaseMs` + `hardwareOutputLatencyMs` represent 1.00× wall-clock device delay;
///      they convert to chart-ms via `round((userAudioOffsetBaseMs + hardwareOutputLatencyMs) * playbackRate)`
///      without ever overwriting the user's saved 1.00× setting.
/// 2. **Rate-Adaptive Stale-Seek Gate & 8% Slew Convergence**:
///    - Accepts startup buffer offsets within `max(120.0, 250.0 * playbackRate)` chart-ms (preventing fast rates
///      like `1.50×–2.00×` from falsely rejecting legitimate startup latency) while discarding stale async seeks.
///    - Ignores sub-block jitter inside `±(baseAudioBlockMarginMs * playbackRate)` and slews excess drift at most
///      `8%` of forward frame motion — guaranteeing zero repeated frames and zero backward time steps.
public final class HighRefreshClock {
    public let config: HighRefreshClockConfig
    public private(set) var speedConfig: PlaybackSpeedConfig
    /// AFF `AudioOffset` (unscaled chart milliseconds).
    public private(set) var chartAudioOffsetMs: Double
    /// User-configured 1.00× audio offset setting (wall-clock milliseconds, never overwritten by rate scaling).
    public private(set) var userAudioOffsetBaseMs: Double
    /// Measured hardware audio output latency (wall-clock milliseconds).
    public private(set) var hardwareOutputLatencyMs: Double
    public private(set) var telemetry = ClockSyncTelemetry()

    private enum InternalState {
        case idle
        case leadIn(segmentStartMs: Double, startHostSec: Double)
        case playing(anchorHostSec: Double, anchorChartMs: Double, startedAtHostSec: Double)
        case paused(chartMs: Double)
        case scrubbing(chartMs: Double)
    }

    private var state: InternalState = .idle
    private var lastPollHostSec: Double = -.greatestFiniteMagnitude
    private var lastSampleHostSec: Double?
    private var pendingSlewChartMs: Double = 0.0

    public init(
        config: HighRefreshClockConfig = HighRefreshClockConfig(),
        speedConfig: PlaybackSpeedConfig = PlaybackSpeedConfig(),
        chartAudioOffsetMs: Double = 0.0,
        userAudioOffsetBaseMs: Double = 0.0,
        hardwareOutputLatencyMs: Double = 0.0
    ) {
        self.config = config
        self.speedConfig = speedConfig
        self.chartAudioOffsetMs = chartAudioOffsetMs
        self.userAudioOffsetBaseMs = userAudioOffsetBaseMs
        self.hardwareOutputLatencyMs = hardwareOutputLatencyMs
    }

    /// Device calibration offset converted to chart milliseconds at the active playback rate:
    /// `round((userAudioOffsetBaseMs + hardwareOutputLatencyMs) * playbackRate)`.
    public var scaledDeviceCalibrationChartMs: Double {
        ((userAudioOffsetBaseMs + hardwareOutputLatencyMs) * speedConfig.playbackRate).rounded()
    }

    /// Effective combined offset in chart milliseconds (`AFF AudioOffset + scaledDeviceCalibrationChartMs`).
    public var effectiveTotalOffsetChartMs: Double {
        chartAudioOffsetMs + scaledDeviceCalibrationChartMs
    }

    /// Rate-adaptive stale-seek cutoff in chart milliseconds: `max(120.0, 250.0 * playbackRate)`.
    public var staleSeekCutoffChartMs: Double {
        max(120.0, 250.0 * speedConfig.playbackRate)
    }

    /// Rate-scaled single audio-block deadband in chart milliseconds: `baseAudioBlockMarginMs * playbackRate`.
    public var audioBlockDeadbandChartMs: Double {
        config.baseAudioBlockMarginMs * speedConfig.playbackRate
    }

    public func updateSpeedConfig(_ newConfig: PlaybackSpeedConfig, atHostTime hostSec: Double) {
        let currentChartMs = currentChartTimeMs(atHostTime: hostSec)
        self.speedConfig = newConfig
        pendingSlewChartMs = 0.0
        if case .playing(_, _, let startedAt) = state {
            state = .playing(anchorHostSec: hostSec, anchorChartMs: currentChartMs, startedAtHostSec: startedAt)
            lastPollHostSec = hostSec
            lastSampleHostSec = hostSec
        }
    }

    public func updateAudioOffsetMs(_ offsetMs: Double) {
        self.chartAudioOffsetMs = offsetMs
    }

    /// Updates user's 1.00× base audio calibration setting without altering `chartAudioOffsetMs`.
    public func updateUserAudioOffsetBaseMs(_ baseOffsetMs: Double) {
        self.userAudioOffsetBaseMs = baseOffsetMs
    }

    public func updateHardwareOutputLatencyMs(_ latencyMs: Double) {
        self.hardwareOutputLatencyMs = latencyMs
    }

    public func resetTelemetry() {
        telemetry = ClockSyncTelemetry()
    }

    /// Starts a strict wall-clock 3.000s lead-in targeting `segmentStartMs`.
    public func startLeadIn(toSegmentStartMs segmentStartMs: Double, atHostTime hostSec: Double) {
        state = .leadIn(segmentStartMs: segmentStartMs, startHostSec: hostSec)
        lastPollHostSec = hostSec
        lastSampleHostSec = hostSec
        pendingSlewChartMs = 0.0
    }

    /// Starts or resumes playback directly at `chartTimeMs` with a single host-time anchor.
    public func startPlaying(fromChartTimeMs chartTimeMs: Double, atHostTime hostSec: Double) {
        state = .playing(anchorHostSec: hostSec, anchorChartMs: chartTimeMs, startedAtHostSec: hostSec)
        lastPollHostSec = hostSec
        lastSampleHostSec = hostSec
        pendingSlewChartMs = 0.0
    }

    /// Pauses playback cleanly at the exact monotonic timestamp.
    public func pause(atHostTime hostSec: Double) {
        let current = currentChartTimeMs(atHostTime: hostSec)
        state = .paused(chartMs: current)
        pendingSlewChartMs = 0.0
    }

    /// Resumes from pause with a single fresh monotonic anchor.
    public func resume(atHostTime hostSec: Double) -> Double {
        let resumeChartMs: Double
        switch state {
        case .paused(let chartMs), .scrubbing(let chartMs):
            resumeChartMs = chartMs
        default:
            resumeChartMs = currentChartTimeMs(atHostTime: hostSec)
        }
        state = .playing(anchorHostSec: hostSec, anchorChartMs: resumeChartMs, startedAtHostSec: hostSec)
        lastPollHostSec = hostSec
        lastSampleHostSec = hostSec
        pendingSlewChartMs = 0.0
        return resumeChartMs
    }

    /// Enters scrubbing mode (judgment suspended, audio stopped).
    public func scrub(toChartTimeMs chartTimeMs: Double) {
        state = .scrubbing(chartMs: chartTimeMs)
        pendingSlewChartMs = 0.0
    }

    public func stop() {
        state = .idle
        pendingSlewChartMs = 0.0
    }

    /// Converts chart time (ms) to the corresponding playback position (ms) inside the active audio buffer.
    public func audioBufferTimeMs(forChartTimeMs chartTimeMs: Double, usingPreRenderedSpeedCache: Bool) -> Double {
        let rawSongMs = chartTimeMs - chartAudioOffsetMs + (userAudioOffsetBaseMs * speedConfig.playbackRate).rounded()
        if usingPreRenderedSpeedCache && !speedConfig.isNativeOriginalSpeed {
            return rawSongMs / speedConfig.playbackRate
        }
        return rawSongMs
    }

    /// Inverse mapping: converts an observed audio buffer time (ms) back into calibrated chart time (ms).
    public func chartTimeMs(forAudioBufferTimeMs audioBufferMs: Double, usingPreRenderedSpeedCache: Bool) -> Double {
        let rawSongMs: Double
        if usingPreRenderedSpeedCache && !speedConfig.isNativeOriginalSpeed {
            rawSongMs = audioBufferMs * speedConfig.playbackRate
        } else {
            rawSongMs = audioBufferMs
        }
        return rawSongMs + chartAudioOffsetMs - scaledDeviceCalibrationChartMs
    }

    /// Called once per display frame (60Hz–240Hz).
    public func sample(
        atHostTime hostSec: Double,
        usingPreRenderedSpeedCache: Bool,
        audioTimeProvider: (() -> Double?)? = nil
    ) -> ClockFrameSample {
        telemetry.totalFramesSampled += 1
        let prevHost = lastSampleHostSec ?? hostSec
        let frameWallElapsedMs = min(max((hostSec - prevHost) * 1000.0, 0.0), 50.0)
        lastSampleHostSec = hostSec

        switch state {
        case .idle:
            return ClockFrameSample(
                phase: .idle,
                chartTimeMs: 0.0,
                leadInRemainingSec: 0.0,
                didCompleteLeadIn: false,
                judgmentSuspended: true
            )

        case let .leadIn(segmentStartMs, startHostSec):
            let elapsed = max(0.0, hostSec - startHostSec)
            let remaining = config.absoluteLeadInSeconds - elapsed
            if remaining <= 0.0 {
                let exactEndHostSec = startHostSec + config.absoluteLeadInSeconds
                let overshootChartMs = (hostSec - exactEndHostSec) * 1000.0 * speedConfig.playbackRate
                let currentChartMs = segmentStartMs + overshootChartMs
                state = .playing(
                    anchorHostSec: exactEndHostSec,
                    anchorChartMs: segmentStartMs,
                    startedAtHostSec: exactEndHostSec
                )
                lastPollHostSec = hostSec
                pendingSlewChartMs = 0.0
                return ClockFrameSample(
                    phase: .playing,
                    chartTimeMs: currentChartMs,
                    leadInRemainingSec: 0.0,
                    didCompleteLeadIn: true,
                    judgmentSuspended: false
                )
            } else {
                let chartMs = segmentStartMs - remaining * 1000.0 * speedConfig.playbackRate
                return ClockFrameSample(
                    phase: .leadIn(segmentStartMs: segmentStartMs, remainingWallSec: remaining),
                    chartTimeMs: chartMs,
                    leadInRemainingSec: remaining,
                    didCompleteLeadIn: false,
                    judgmentSuspended: true
                )
            }

        case .playing(let anchorHostSec, var anchorChartMs, let startedAtHostSec):
            let rate = speedConfig.playbackRate
            var chartMs = anchorChartMs + (hostSec - anchorHostSec) * 1000.0 * rate

            let timeSinceStart = hostSec - startedAtHostSec
            let inStartupWindow = timeSinceStart < config.startupSyncWindowSeconds
            let activePollInterval = inStartupWindow
                ? config.startupPollIntervalSeconds
                : config.steadyStatePollIntervalSeconds

            if let provider = audioTimeProvider,
               timeSinceStart >= config.postStartSettlingSeconds,
               (hostSec - lastPollHostSec) >= activePollInterval {
                lastPollHostSec = hostSec
                telemetry.audioBufferQueries += 1

                if let observedAudioMs = provider() {
                    let expectedChartFromAudio = chartTimeMs(
                        forAudioBufferTimeMs: observedAudioMs,
                        usingPreRenderedSpeedCache: usingPreRenderedSpeedCache
                    )
                    let errorMs = expectedChartFromAudio - chartMs
                    telemetry.lastMeasuredDriftMs = errorMs
                    telemetry.maxObservedDriftMs = max(telemetry.maxObservedDriftMs, abs(errorMs))

                    if abs(errorMs) > staleSeekCutoffChartMs {
                        // Reject stale async seek position outside max(120, 250 * rate)
                        pendingSlewChartMs = 0.0
                        telemetry.staleSamplesRejected += 1
                    } else {
                        let margin = audioBlockDeadbandChartMs
                        let clampedInsideMargin = min(max(errorMs, -margin), margin)
                        pendingSlewChartMs = errorMs - clampedInsideMargin
                    }
                }
            }

            // Apply smooth 8%-bounded slew per frame (guarantees >= 92% forward motion, never stalls or reverses)
            if abs(pendingSlewChartMs) > 1e-6 && frameWallElapsedMs > 0.0 {
                let maxStep = frameWallElapsedMs * rate * config.maxSlewRateFraction
                let step = min(max(pendingSlewChartMs, -maxStep), maxStep)
                pendingSlewChartMs -= step
                anchorChartMs += step
                chartMs += step
                state = .playing(
                    anchorHostSec: anchorHostSec,
                    anchorChartMs: anchorChartMs,
                    startedAtHostSec: startedAtHostSec
                )
                telemetry.driftCorrectionsApplied += 1
            }

            return ClockFrameSample(
                phase: .playing,
                chartTimeMs: chartMs,
                leadInRemainingSec: 0.0,
                didCompleteLeadIn: false,
                judgmentSuspended: false
            )

        case .paused(let chartMs):
            return ClockFrameSample(
                phase: .paused,
                chartTimeMs: chartMs,
                leadInRemainingSec: 0.0,
                didCompleteLeadIn: false,
                judgmentSuspended: true
            )

        case .scrubbing(let chartMs):
            return ClockFrameSample(
                phase: .scrubbing,
                chartTimeMs: chartMs,
                leadInRemainingSec: 0.0,
                didCompleteLeadIn: false,
                judgmentSuspended: true
            )
        }
    }

    public func currentChartTimeMs(atHostTime hostSec: Double) -> Double {
        switch state {
        case .idle:
            return 0.0
        case let .leadIn(segmentStartMs, startHostSec):
            let remaining = max(0.0, config.absoluteLeadInSeconds - max(0.0, hostSec - startHostSec))
            return segmentStartMs - remaining * 1000.0 * speedConfig.playbackRate
        case let .playing(anchorHostSec, anchorChartMs, _):
            return anchorChartMs + (hostSec - anchorHostSec) * 1000.0 * speedConfig.playbackRate
        case .paused(let chartMs), .scrubbing(let chartMs):
            return chartMs
        }
    }
}
