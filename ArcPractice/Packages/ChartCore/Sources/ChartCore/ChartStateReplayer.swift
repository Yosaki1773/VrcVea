import Foundation

// MARK: - Restored Visual State Snapshot

public struct CameraTransformState: Equatable, Sendable {
    public var moveX: Double
    public var moveY: Double
    public var moveZ: Double
    public var rotX: Double
    public var rotY: Double
    public var rotZ: Double

    public static let zero = CameraTransformState(moveX: 0, moveY: 0, moveZ: 0, rotX: 0, rotY: 0, rotZ: 0)

    public init(
        moveX: Double = 0,
        moveY: Double = 0,
        moveZ: Double = 0,
        rotX: Double = 0,
        rotY: Double = 0,
        rotZ: Double = 0
    ) {
        self.moveX = moveX
        self.moveY = moveY
        self.moveZ = moveZ
        self.rotX = rotX
        self.rotY = rotY
        self.rotZ = rotZ
    }
}

public struct SceneEffectState: Equatable, Sendable {
    /// Track opacity in `0.0...1.0` (`trackhide`, `trackshow`, `trackdisplay`).
    public var trackAlpha: Double
    /// 6K camera pull-back interpolation in `0.0...1.0` (`enwidencamera`).
    public var enwidenCameraProgress: Double
    /// 6K lane expansion interpolation in `0.0...1.0` (`enwidenlanes`).
    public var enwidenLanesProgress: Double
    /// Arcahv distortion shader weight in `0.0...1.0` (`arcahvdistort`).
    public var arcahvDistortIntensity: Double
    /// Arcahv debris particle opacity in `0.0...1.0` (`arcahvdebris`).
    public var arcahvDebrisIntensity: Double
    /// Remaining intensity of the most recent `redline` flash in `0.0...1.0`.
    public var redlinePulseIntensity: Double
    /// Set of timingGroup IDs currently hidden by `hidegroup`.
    public var hiddenTimingGroupIDs: Set<Int>
    /// Last active value for any custom/unrecognized scenecontrol command.
    public var customStates: [String: Double]

    public static let initial = SceneEffectState(
        trackAlpha: 1.0,
        enwidenCameraProgress: 0.0,
        enwidenLanesProgress: 0.0,
        arcahvDistortIntensity: 0.0,
        arcahvDebrisIntensity: 0.0,
        redlinePulseIntensity: 0.0,
        hiddenTimingGroupIDs: [],
        customStates: [:]
    )

    /// True whenever 6K outer lanes (`0` & `5`) should be visible or transitioning.
    public var isSixKeyActive: Bool {
        enwidenLanesProgress > 0.001
    }

    public init(
        trackAlpha: Double,
        enwidenCameraProgress: Double,
        enwidenLanesProgress: Double,
        arcahvDistortIntensity: Double,
        arcahvDebrisIntensity: Double,
        redlinePulseIntensity: Double,
        hiddenTimingGroupIDs: Set<Int>,
        customStates: [String: Double]
    ) {
        self.trackAlpha = trackAlpha
        self.enwidenCameraProgress = enwidenCameraProgress
        self.enwidenLanesProgress = enwidenLanesProgress
        self.arcahvDistortIntensity = arcahvDistortIntensity
        self.arcahvDebrisIntensity = arcahvDebrisIntensity
        self.redlinePulseIntensity = redlinePulseIntensity
        self.hiddenTimingGroupIDs = hiddenTimingGroupIDs
        self.customStates = customStates
    }
}

/// Complete deterministic snapshot restored at any timestamp `timeMs`.
/// Used for timeline scrubbing, A-B loop restarts, and instant seek without triggering judgment.
public struct ChartVisualSnapshot: Equatable, Sendable {
    public let timeMs: Double
    public let baseBPM: Double
    public let camera: CameraTransformState
    public let scene: SceneEffectState
    /// Whether judgment is currently suspended (e.g. during timeline scrubbing or 3s lead-in).
    public let judgmentSuspended: Bool

    public init(
        timeMs: Double,
        baseBPM: Double,
        camera: CameraTransformState,
        scene: SceneEffectState,
        judgmentSuspended: Bool
    ) {
        self.timeMs = timeMs
        self.baseBPM = baseBPM
        self.camera = camera
        self.scene = scene
        self.judgmentSuspended = judgmentSuspended
    }
}

// MARK: - Deterministic State Replayer

/// Pre-compiles and deterministically replays all `camera` and `scenecontrol` events
/// from chart start (`t = 0`) up to any target `timeMs` in microseconds.
public struct ChartStateReplayer: Sendable {
    private let cameras: [CameraEvent]
    private let sceneControls: [SceneControlEvent]
    private let timingEngine: ChartTimingEngine

    public init(document: ChartDocument, timingEngine: ChartTimingEngine? = nil) {
        self.cameras = document.allCameras
        self.sceneControls = document.allSceneControls
        self.timingEngine = timingEngine ?? ChartTimingEngine(document: document)
    }

    /// Evaluates the exact camera & scenecontrol state at `timeMs`.
    /// When `isScrubbing` is `true`, marks `judgmentSuspended = true` so consumers never fire hits/misses.
    public func evaluate(at timeMs: Double, isScrubbing: Bool = false) -> ChartVisualSnapshot {
        let cam = evaluateCamera(at: timeMs)
        let scene = evaluateSceneControls(at: timeMs)
        let bpm = timingEngine.bpm(at: timeMs, timingGroupID: 0)
        return ChartVisualSnapshot(
            timeMs: timeMs,
            baseBPM: bpm,
            camera: cam,
            scene: scene,
            judgmentSuspended: isScrubbing
        )
    }

    // MARK: - Camera Replay

    public func evaluateCamera(at timeMs: Double) -> CameraTransformState {
        var state = CameraTransformState.zero
        for event in cameras {
            let start = Double(event.timeMs)
            if start > timeMs {
                break
            }
            let duration = Double(max(0, event.durationMs))
            let rawP: Double = duration <= 0 ? 1.0 : min(max((timeMs - start) / duration, 0.0), 1.0)
            let f = event.easing.factor(at: rawP)

            if event.easing == .reset {
                // `reset` returns accumulated camera offset back to zero over `durationMs`.
                let remain = 1.0 - f
                state.moveX *= remain
                state.moveY *= remain
                state.moveZ *= remain
                state.rotX *= remain
                state.rotY *= remain
                state.rotZ *= remain
            } else {
                state.moveX += event.moveX * f
                state.moveY += event.moveY * f
                state.moveZ += event.moveZ * f
                state.rotX += event.rotX * f
                state.rotY += event.rotY * f
                state.rotZ += event.rotZ * f
            }
        }
        return state
    }

    // MARK: - SceneControl Replay

    public func evaluateSceneControls(at timeMs: Double) -> SceneEffectState {
        var trackAlpha = ScalarTransition(value: 1.0)
        var enwidenCamera = ScalarTransition(value: 0.0)
        var enwidenLanes = ScalarTransition(value: 0.0)
        var arcahvDistort = ScalarTransition(value: 0.0)
        var arcahvDebris = ScalarTransition(value: 0.0)

        var redlineIntensity = 0.0
        var hiddenGroups = Set<Int>()
        var customStates: [String: Double] = [:]

        for event in sceneControls {
            let startMs = Double(event.timeMs)
            // Initial `hidegroup` declarations at t == 0 establish starting visibility even during negative lead-in (t < 0).
            if startMs > timeMs {
                if event.timeMs == 0 && timeMs < 0 {
                    if event.kind != .hideGroup { continue }
                } else {
                    break
                }
            }

            switch event.kind {
            case .trackHide:
                trackAlpha.begin(at: startMs, durationMs: 1000.0, target: 0.0)

            case .trackShow:
                trackAlpha.begin(at: startMs, durationMs: 1000.0, target: 1.0)

            case .trackDisplay:
                let durMs = max(0.0, (event.param1 ?? 0.0) * 1000.0)
                let target = clamp01(Double(event.param2 ?? 255) / 255.0)
                trackAlpha.begin(at: startMs, durationMs: durMs, target: target)

            case .enwidenCamera:
                // In AFF (`testify.aff`), param1 is duration in ms, param2 is 1 (enable) or 0 (disable).
                let durMs = max(0.0, event.param1 ?? 0.0)
                let target = (event.param2 ?? 0) != 0 ? 1.0 : 0.0
                enwidenCamera.begin(at: startMs, durationMs: durMs, target: target)

            case .enwidenLanes:
                // In AFF (`testify.aff`), param1 is duration in ms, param2 is 1 (enable 6K) or 0 (4K).
                let durMs = max(0.0, event.param1 ?? 0.0)
                let target = (event.param2 ?? 0) != 0 ? 1.0 : 0.0
                enwidenLanes.begin(at: startMs, durationMs: durMs, target: target)

            case .arcahvDistort:
                // In AFF (`arcahv.aff`), param1 is duration in seconds, param2 is 0...255.
                let durMs = max(0.0, (event.param1 ?? 0.0) * 1000.0)
                let target = clamp01(Double(event.param2 ?? 0) / 255.0)
                arcahvDistort.begin(at: startMs, durationMs: durMs, target: target)

            case .arcahvDebris:
                // In AFF (`arcahv.aff`), param1 is duration in seconds, param2 is 0...255.
                let durMs = max(0.0, (event.param1 ?? 0.0) * 1000.0)
                let target = clamp01(Double(event.param2 ?? 0) / 255.0)
                arcahvDebris.begin(at: startMs, durationMs: durMs, target: target)

            case .redline:
                // Pulse flash that decays linearly over `param1` seconds (`arcahv.aff` uses 1.88s).
                let durMs = max(1.0, (event.param1 ?? 1.0) * 1000.0)
                let elapsed = timeMs - startMs
                if elapsed >= 0 && elapsed < durMs {
                    let decay = 1.0 - (elapsed / durMs)
                    redlineIntensity = max(redlineIntensity, decay)
                }

            case .hideGroup:
                let shouldHide = (event.param2 ?? 0) != 0
                if shouldHide {
                    hiddenGroups.insert(event.timingGroupID)
                } else {
                    hiddenGroups.remove(event.timingGroupID)
                }

            case .custom(let name):
                customStates[name] = Double(event.param2 ?? 0)
            }
        }

        return SceneEffectState(
            trackAlpha: trackAlpha.value(at: timeMs),
            enwidenCameraProgress: enwidenCamera.value(at: timeMs),
            enwidenLanesProgress: enwidenLanes.value(at: timeMs),
            arcahvDistortIntensity: arcahvDistort.value(at: timeMs),
            arcahvDebrisIntensity: arcahvDebris.value(at: timeMs),
            redlinePulseIntensity: redlineIntensity,
            hiddenTimingGroupIDs: hiddenGroups,
            customStates: customStates
        )
    }

    private func clamp01(_ v: Double) -> Double {
        min(max(v, 0.0), 1.0)
    }
}

/// Tracks a smoothly interpolated scalar channel across sequential start/duration/target transitions.
private struct ScalarTransition {
    private var startValue: Double
    private var targetValue: Double
    private var startTimeMs: Double
    private var durationMs: Double

    init(value: Double) {
        self.startValue = value
        self.targetValue = value
        self.startTimeMs = -Double.greatestFiniteMagnitude
        self.durationMs = 0.0
    }

    mutating func begin(at timeMs: Double, durationMs: Double, target: Double) {
        let current = value(at: timeMs)
        self.startValue = current
        self.targetValue = target
        self.startTimeMs = timeMs
        self.durationMs = max(0.0, durationMs)
    }

    func value(at timeMs: Double) -> Double {
        if durationMs <= 0.0 {
            return timeMs >= startTimeMs ? targetValue : startValue
        }
        let p = min(max((timeMs - startTimeMs) / durationMs, 0.0), 1.0)
        return startValue + (targetValue - startValue) * p
    }
}
