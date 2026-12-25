import Foundation

// MARK: - Judgment Grades, Touch Input & VFX Events

public enum JudgmentGrade: String, Equatable, Sendable {
    case shinyPure
    case pure
    case far
    case lost
}

public enum TimingBias: String, Equatable, Sendable {
    case exact
    case early
    case late
}

public enum ArcTrackingVisualState: Equatable, Sendable {
    case idle
    case active
    case redConflict
}

public struct TouchContactSample: Equatable, Sendable {
    public let touchID: Int
    /// Projected ground lane (`0...5`) if the touch ray intersects near the ground track.
    public let groundLane: Int?
    /// Projected world X at the judgment plane (`z = 0`).
    public let skyWorldX: Double
    /// Projected world Y at the judgment plane (`z = 0`).
    public let skyWorldY: Double
    /// `true` only on the frame when this finger first touched down (`touchesBegan`).
    public let isNewTouchDown: Bool

    public init(
        touchID: Int,
        groundLane: Int?,
        skyWorldX: Double,
        skyWorldY: Double,
        isNewTouchDown: Bool
    ) {
        self.touchID = touchID
        self.groundLane = groundLane
        self.skyWorldX = skyWorldX
        self.skyWorldY = skyWorldY
        self.isNewTouchDown = isNewTouchDown
    }
}

public struct HitEffectEvent: Equatable, Sendable {
    public let grade: JudgmentGrade
    public let bias: TimingBias
    public let worldX: Double
    public let worldY: Double
    public let spawnChartTimeMs: Double
    public let isSkyHit: Bool
    /// `true` for continuous Hold/Arc ticks (floating PURE badge only; no full tap shockwave explosion).
    public let isContinuousTick: Bool

    public init(
        grade: JudgmentGrade,
        bias: TimingBias,
        worldX: Double,
        worldY: Double,
        spawnChartTimeMs: Double,
        isSkyHit: Bool,
        isContinuousTick: Bool = false
    ) {
        self.grade = grade
        self.bias = bias
        self.worldX = worldX
        self.worldY = worldY
        self.spawnChartTimeMs = spawnChartTimeMs
        self.isSkyHit = isSkyHit
        self.isContinuousTick = isContinuousTick
    }
}

public struct JudgmentStats: Equatable, Sendable {
    public var totalObjects: Int = 0
    public var shinyPureCount: Int = 0
    public var pureCount: Int = 0       // Includes shinyPureCount
    public var pureEarlyCount: Int = 0
    public var pureLateCount: Int = 0
    public var farEarlyCount: Int = 0
    public var farLateCount: Int = 0
    public var lostCount: Int = 0
    public var combo: Int = 0
    public var maxCombo: Int = 0
    public var tapSampleCount: Int = 0
    public var cumulativeTapOffsetRealMs: Double = 0.0

    public init(totalObjects: Int = 0) {
        self.totalObjects = totalObjects
    }

    public var farCount: Int { farEarlyCount + farLateCount }

    /// Mean real-world tap offset in milliseconds (negative = Early, positive = Late).
    public var meanTapOffsetMs: Double {
        tapSampleCount > 0 ? (cumulativeTapOffsetRealMs / Double(tapSampleCount)) : 0.0
    }

    /// Standard 10,000,000 normalized score + Shiny Pure (+1 each).
    public var score: Int {
        guard totalObjects > 0 else { return 0 }
        let weighted = Double(pureCount) + Double(farCount) * 0.5
        let base = Int((10_000_000.0 * weighted / Double(totalObjects)).rounded(.down))
        return base + shinyPureCount
    }

    public var isPureMemory: Bool {
        totalObjects > 0 && farCount == 0 && lostCount == 0 && pureCount > 0
    }

    public var isFullRecall: Bool {
        totalObjects > 0 && lostCount == 0 && (pureCount + farCount) > 0
    }
}

public enum JudgedSoundTrigger: Equatable, Sendable {
    case tap
    case skyTap
    case arcTick
    case custom(String)
}

public struct JudgmentFrameResult: Equatable, Sendable {
    public let stats: JudgmentStats
    public let soundTriggers: [JudgedSoundTrigger]
    public let activeHitEffects: [HitEffectEvent]
    public let pressedLanes: Set<Int>
    public let consumedTapIndices: Set<Int>
    public let consumedArcTapKeys: Set<Int64>
    public let holdActiveStates: [Int: Bool]
    public let arcVisualStates: [Int: ArcTrackingVisualState]
}

// MARK: - Multi-Touch Judgment Engine

/// Full multi-touch & AutoPlay judgment engine supporting:
/// - Real wall-clock judgment windows (`±25ms` Shiny Pure, `±50ms` Pure, `±100ms` Far, `>100ms` Lost)
/// - Separate `judgeOffsetBaseMs` calibration (real wall-clock ms)
/// - Ground Tap + Sky ArcTap spatial/temporal arbitration (prevents double-hitting or swallowing notes)
/// - Hold & Arc BPM-scaled tick schedules, multi-finger color locking, Red-Arc collision, and 100ms grace window
public final class JudgmentEngine {
    public static let shinyPureWindowMs: Double = 25.0
    public static let pureWindowMs: Double = 50.0
    public static let farWindowMs: Double = 100.0
    public static let holdArcGraceRealMs: Double = 105.0
    public static let hitEffectLifetimeRealMs: Double = 340.0

    private struct IndexedTap {
        let globalIndex: Int
        let note: TapNote
        let worldX: Double
    }

    private struct IndexedArcTap {
        let key: Int64
        let timeMs: Int
        let worldX: Double
        let worldY: Double
        let customHitSound: String?
    }

    private struct IndexedHold {
        let globalIndex: Int
        let note: HoldNote
        let worldX: Double
        let ticksMs: [Int]
    }

    private struct IndexedArc {
        let globalIndex: Int
        let note: ArcNote
        let ticksMs: [Int]
    }

    private let taps: [IndexedTap]
    private let arcTaps: [IndexedArcTap]
    private let holds: [IndexedHold]
    private let arcs: [IndexedArc]

    public var judgeOffsetBaseMs: Double = 0.0

    private(set) public var stats = JudgmentStats()
    private var consumedTaps = Set<Int>()
    private var consumedArcTaps = Set<Int64>()
    private var holdNextTickIndex: [Int: Int] = [:]
    private var holdLastHeldRealSec: [Int: Double] = [:]
    private var holdActive: [Int: Bool] = [:]

    private var arcNextTickIndex: [Int: Int] = [:]
    private var arcLastHeldRealSec: [Int: Double] = [:]
    private var arcRedConflictUntilRealSec: [Int: Double] = [:]
    private var arcVisualState: [Int: ArcTrackingVisualState] = [:]
    private var fingerColorLock: [Int: Int] = [:] // touchID -> arc color

    private var activeEffects: [(event: HitEffectEvent, spawnRealSec: Double)] = []

    public init(document: ChartDocument, timingEngine: ChartTimingEngine? = nil) {
        let engine = timingEngine ?? ChartTimingEngine(document: document)
        let density = max(0.25, document.header.timingPointDensityFactor)

        var builtTaps: [IndexedTap] = []
        var builtArcTaps: [IndexedArcTap] = []
        var builtHolds: [IndexedHold] = []
        var builtArcs: [IndexedArc] = []

        var tapIdx = 0
        var holdIdx = 0
        var arcIdx = 0
        var totalObjects = 0

        for group in document.timingGroups where !group.attributes.noInput {
            for t in group.taps {
                let wx = (Double(t.lane) - 2.5) * 1.0
                builtTaps.append(IndexedTap(globalIndex: tapIdx, note: t, worldX: wx))
                tapIdx += 1
                totalObjects += 1
            }
            for h in group.holds {
                let wx = (Double(h.lane) - 2.5) * 1.0
                let ticks = Self.generateTicks(
                    startMs: h.startTimeMs,
                    endMs: h.endTimeMs,
                    groupID: group.id,
                    timingEngine: engine,
                    densityFactor: density
                )
                builtHolds.append(IndexedHold(globalIndex: holdIdx, note: h, worldX: wx, ticksMs: ticks))
                holdIdx += 1
                totalObjects += ticks.count
            }
            for a in group.arcs {
                let ticks: [Int]
                if !a.isVoid && !a.isZeroLength {
                    ticks = Self.generateTicks(
                        startMs: a.startTimeMs,
                        endMs: a.endTimeMs,
                        groupID: group.id,
                        timingEngine: engine,
                        densityFactor: density
                    )
                } else {
                    ticks = []
                }
                builtArcs.append(IndexedArc(globalIndex: arcIdx, note: a, ticksMs: ticks))
                totalObjects += ticks.count

                let customFx: String? = (a.hitSound.isEmpty || a.hitSound.lowercased() == "none") ? nil : a.hitSound
                for (subIdx, at) in a.arcTaps.enumerated() {
                    let pos = a.position(at: Double(at.timeMs))
                    let wx = (pos.x - 0.5) * 2.0
                    let wy = 0.36 + pos.y * 1.48
                    let key = (Int64(arcIdx) << 20) | Int64(subIdx)
                    builtArcTaps.append(IndexedArcTap(key: key, timeMs: at.timeMs, worldX: wx, worldY: wy, customHitSound: customFx))
                    totalObjects += 1
                }
                arcIdx += 1
            }
        }

        self.taps = builtTaps.sorted { $0.note.timeMs < $1.note.timeMs }
        self.arcTaps = builtArcTaps.sorted { $0.timeMs < $1.timeMs }
        self.holds = builtHolds
        self.arcs = builtArcs

        self.stats.totalObjects = totalObjects
    }

    /// Resets judgment state to `startChartTimeMs` (marking strictly earlier notes as skipped without counting hits/losses).
    public func reset(toChartTimeMs startChartTimeMs: Double) {
        let total = stats.totalObjects
        stats = JudgmentStats(totalObjects: total)
        consumedTaps.removeAll()
        consumedArcTaps.removeAll()
        holdNextTickIndex.removeAll()
        holdLastHeldRealSec.removeAll()
        holdActive.removeAll()
        arcNextTickIndex.removeAll()
        arcLastHeldRealSec.removeAll()
        arcRedConflictUntilRealSec.removeAll()
        arcVisualState.removeAll()
        fingerColorLock.removeAll()
        activeEffects.removeAll()

        // Mark notes strictly before segment start as pre-passed so they don't immediately miss
        for t in taps where Double(t.note.timeMs) < startChartTimeMs - 5.0 {
            consumedTaps.insert(t.globalIndex)
        }
        for at in arcTaps where Double(at.timeMs) < startChartTimeMs - 5.0 {
            consumedArcTaps.insert(at.key)
        }
        for h in holds {
            let firstPending = h.ticksMs.firstIndex { Double($0) >= startChartTimeMs - 5.0 } ?? h.ticksMs.count
            holdNextTickIndex[h.globalIndex] = firstPending
        }
        for a in arcs {
            let firstPending = a.ticksMs.firstIndex { Double($0) >= startChartTimeMs - 5.0 } ?? a.ticksMs.count
            arcNextTickIndex[a.globalIndex] = firstPending
        }
    }

    /// Advances judgment by one frame. When `judgmentSuspended` is `true` (scrubbing or lead-in), does nothing.
    public func update(
        chartTimeMs: Double,
        hostRealSec: Double,
        playbackRate: Double,
        isAutoPlay: Bool,
        judgmentSuspended: Bool,
        touches: [TouchContactSample]
    ) -> JudgmentFrameResult {
        let safeRate = max(0.25, playbackRate)
        let calibratedChartMs = chartTimeMs - judgeOffsetBaseMs * safeRate

        // Prune expired hit burst VFX
        let lifetimeSec = Self.hitEffectLifetimeRealMs / 1000.0
        activeEffects.removeAll { (hostRealSec - $0.spawnRealSec) > lifetimeSec }

        let activeTouchIDs = Set(touches.map(\.touchID))
        fingerColorLock = fingerColorLock.filter { activeTouchIDs.contains($0.key) }

        var pressedLanes = Set<Int>()
        for t in touches {
            if let lane = t.groundLane {
                pressedLanes.insert(lane)
            }
        }

        if judgmentSuspended {
            return JudgmentFrameResult(
                stats: stats,
                soundTriggers: [],
                activeHitEffects: activeEffects.map(\.event),
                pressedLanes: pressedLanes,
                consumedTapIndices: consumedTaps,
                consumedArcTapKeys: consumedArcTaps,
                holdActiveStates: holdActive,
                arcVisualStates: arcVisualState
            )
        }

        var sounds: [JudgedSoundTrigger] = []

        if isAutoPlay {
            runAutoPlayStep(chartTimeMs: chartTimeMs, hostRealSec: hostRealSec, sounds: &sounds, pressedLanes: &pressedLanes)
        } else {
            runManualTouchStep(
                calibratedChartMs: calibratedChartMs,
                rawChartMs: chartTimeMs,
                hostRealSec: hostRealSec,
                playbackRate: safeRate,
                touches: touches,
                sounds: &sounds
            )
        }

        return JudgmentFrameResult(
            stats: stats,
            soundTriggers: sounds,
            activeHitEffects: activeEffects.map(\.event),
            pressedLanes: pressedLanes,
            consumedTapIndices: consumedTaps,
            consumedArcTapKeys: consumedArcTaps,
            holdActiveStates: holdActive,
            arcVisualStates: arcVisualState
        )
    }

    // MARK: - AutoPlay Step

    private func runAutoPlayStep(
        chartTimeMs: Double,
        hostRealSec: Double,
        sounds: inout [JudgedSoundTrigger],
        pressedLanes: inout Set<Int>
    ) {
        for t in taps where !consumedTaps.contains(t.globalIndex) {
            if Double(t.note.timeMs) <= chartTimeMs {
                consumedTaps.insert(t.globalIndex)
                recordHit(grade: .shinyPure, realOffsetMs: 0.0, isTap: true)
                sounds.append(.tap)
                spawnEffect(grade: .shinyPure, bias: .exact, wx: t.worldX, wy: 0.05, chartMs: chartTimeMs, realSec: hostRealSec, isSky: false)
            } else {
                break
            }
        }

        for at in arcTaps where !consumedArcTaps.contains(at.key) {
            if Double(at.timeMs) <= chartTimeMs {
                consumedArcTaps.insert(at.key)
                recordHit(grade: .shinyPure, realOffsetMs: 0.0, isTap: true)
                if let custom = at.customHitSound {
                    sounds.append(.custom(custom))
                } else {
                    sounds.append(.skyTap)
                }
                spawnEffect(grade: .shinyPure, bias: .exact, wx: at.worldX, wy: at.worldY, chartMs: chartTimeMs, realSec: hostRealSec, isSky: true)
            } else {
                break
            }
        }

        for h in holds {
            let activeNow = Double(h.note.startTimeMs) <= chartTimeMs && chartTimeMs <= Double(h.note.endTimeMs)
            holdActive[h.globalIndex] = activeNow
            if activeNow { pressedLanes.insert(h.note.lane) }
            var idx = holdNextTickIndex[h.globalIndex] ?? 0
            while idx < h.ticksMs.count && Double(h.ticksMs[idx]) <= chartTimeMs {
                recordHit(grade: .shinyPure, realOffsetMs: 0.0, isTap: false)
                spawnEffect(grade: .shinyPure, bias: .exact, wx: h.worldX, wy: 0.05, chartMs: chartTimeMs, realSec: hostRealSec, isSky: false, isContinuousTick: true)
                idx += 1
            }
            holdNextTickIndex[h.globalIndex] = idx
        }

        for a in arcs where !a.note.isVoid && !a.note.isZeroLength {
            let activeNow = Double(a.note.startTimeMs) <= chartTimeMs && chartTimeMs <= Double(a.note.endTimeMs)
            arcVisualState[a.globalIndex] = activeNow ? .active : .idle
            var idx = arcNextTickIndex[a.globalIndex] ?? 0
            while idx < a.ticksMs.count && Double(a.ticksMs[idx]) <= chartTimeMs {
                let tickT = Double(a.ticksMs[idx])
                let pos = a.note.position(at: tickT)
                let wx = (pos.x - 0.5) * 2.0
                let wy = 0.36 + pos.y * 1.48
                recordHit(grade: .shinyPure, realOffsetMs: 0.0, isTap: false)
                spawnEffect(grade: .shinyPure, bias: .exact, wx: wx, wy: wy, chartMs: chartTimeMs, realSec: hostRealSec, isSky: true, isContinuousTick: true)
                idx += 1
            }
            arcNextTickIndex[a.globalIndex] = idx
        }
    }

    // MARK: - Manual Multi-Touch Step

    private func runManualTouchStep(
        calibratedChartMs: Double,
        rawChartMs: Double,
        hostRealSec: Double,
        playbackRate: Double,
        touches: [TouchContactSample],
        sounds: inout [JudgedSoundTrigger]
    ) {
        let farChartWindow = Self.farWindowMs * playbackRate

        // 1. Arbitrate new touch-down events across Ground Taps & Sky ArcTaps
        for touch in touches where touch.isNewTouchDown {
            struct Candidate {
                let isSky: Bool
                let id: Int64
                let timeMs: Int
                let realOffsetMs: Double
                let spatialDist: Double
                let wx: Double
                let wy: Double
                let customHitSound: String?
            }

            var best: Candidate?

            if let lane = touch.groundLane {
                for t in taps where !consumedTaps.contains(t.globalIndex) {
                    let dtChart = calibratedChartMs - Double(t.note.timeMs)
                    if dtChart < -farChartWindow { break }
                    if abs(dtChart) <= farChartWindow && t.note.lane == lane {
                        let realOff = dtChart / playbackRate
                        let cand = Candidate(
                            isSky: false,
                            id: Int64(t.globalIndex),
                            timeMs: t.note.timeMs,
                            realOffsetMs: realOff,
                            spatialDist: abs(touch.skyWorldX - t.worldX) * 0.25,
                            wx: t.worldX,
                            wy: 0.05,
                            customHitSound: nil
                        )
                        if best == nil || cand.timeMs < best!.timeMs {
                            best = cand
                        }
                        break
                    }
                }
            }

            for at in arcTaps where !consumedArcTaps.contains(at.key) {
                let dtChart = calibratedChartMs - Double(at.timeMs)
                if dtChart < -farChartWindow { break }
                if abs(dtChart) <= farChartWindow {
                    let dx = abs(touch.skyWorldX - at.worldX)
                    let dy = abs(touch.skyWorldY - at.worldY)
                    if dx <= 0.78 && dy <= 0.82 {
                        let realOff = dtChart / playbackRate
                        let dist = hypot(dx, dy)
                        let cand = Candidate(
                            isSky: true,
                            id: at.key,
                            timeMs: at.timeMs,
                            realOffsetMs: realOff,
                            spatialDist: dist,
                            wx: at.worldX,
                            wy: at.worldY,
                            customHitSound: at.customHitSound
                        )
                        if let cur = best {
                            if cand.timeMs < cur.timeMs - 8 || (abs(cand.timeMs - cur.timeMs) <= 8 && cand.spatialDist < cur.spatialDist) {
                                best = cand
                            }
                        } else {
                            best = cand
                        }
                    }
                }
            }

            if let hit = best {
                let (grade, bias) = Self.classifyTapOffset(realOffsetMs: hit.realOffsetMs)
                if hit.isSky {
                    consumedArcTaps.insert(hit.id)
                    if let custom = hit.customHitSound {
                        sounds.append(.custom(custom))
                    } else {
                        sounds.append(.skyTap)
                    }
                } else {
                    consumedTaps.insert(Int(hit.id))
                    sounds.append(.tap)
                }
                recordHit(grade: grade, realOffsetMs: hit.realOffsetMs, isTap: true)
                spawnEffect(grade: grade, bias: bias, wx: hit.wx, wy: hit.wy, chartMs: rawChartMs, realSec: hostRealSec, isSky: hit.isSky)
            }
        }

        // 2. Expire overdue unhit Taps & ArcTaps -> Lost
        for t in taps where !consumedTaps.contains(t.globalIndex) {
            if calibratedChartMs - Double(t.note.timeMs) > farChartWindow {
                consumedTaps.insert(t.globalIndex)
                recordLost()
                spawnEffect(grade: .lost, bias: .late, wx: t.worldX, wy: 0.05, chartMs: rawChartMs, realSec: hostRealSec, isSky: false)
            } else if Double(t.note.timeMs) - calibratedChartMs > farChartWindow {
                break
            }
        }

        for at in arcTaps where !consumedArcTaps.contains(at.key) {
            if calibratedChartMs - Double(at.timeMs) > farChartWindow {
                consumedArcTaps.insert(at.key)
                recordLost()
                spawnEffect(grade: .lost, bias: .late, wx: at.worldX, wy: at.worldY, chartMs: rawChartMs, realSec: hostRealSec, isSky: true)
            } else if Double(at.timeMs) - calibratedChartMs > farChartWindow {
                break
            }
        }

        // 3. Hold tracking with 105ms wall-clock grace window
        let graceSec = Self.holdArcGraceRealMs / 1000.0
        for h in holds {
            let inWindow = calibratedChartMs >= Double(h.note.startTimeMs) - farChartWindow
                && calibratedChartMs <= Double(h.note.endTimeMs) + farChartWindow
            if inWindow && touches.contains(where: { $0.groundLane == h.note.lane }) {
                holdLastHeldRealSec[h.globalIndex] = hostRealSec
            }
            let lastHeld = holdLastHeldRealSec[h.globalIndex] ?? -.greatestFiniteMagnitude
            let isHeld = (hostRealSec - lastHeld) <= graceSec
            let currentlySpanning = Double(h.note.startTimeMs) <= rawChartMs && rawChartMs <= Double(h.note.endTimeMs)
            holdActive[h.globalIndex] = currentlySpanning && isHeld

            var idx = holdNextTickIndex[h.globalIndex] ?? 0
            while idx < h.ticksMs.count {
                let tickMs = Double(h.ticksMs[idx])
                if isHeld && calibratedChartMs >= tickMs {
                    recordHit(grade: .shinyPure, realOffsetMs: 0.0, isTap: false)
                    spawnEffect(grade: .shinyPure, bias: .exact, wx: h.worldX, wy: 0.05, chartMs: rawChartMs, realSec: hostRealSec, isSky: false, isContinuousTick: true)
                    idx += 1
                } else if !isHeld && calibratedChartMs - tickMs > farChartWindow {
                    recordLost()
                    idx += 1
                } else {
                    break
                }
            }
            holdNextTickIndex[h.globalIndex] = idx
        }

        // 4. Arc multi-finger color binding, Red-Arc collision detection & 105ms grace window
        var activeArcIndices: [Int] = []
        for (arrIdx, a) in arcs.enumerated() where !a.note.isVoid && !a.note.isZeroLength {
            if calibratedChartMs >= Double(a.note.startTimeMs) - 60.0 && calibratedChartMs <= Double(a.note.endTimeMs) + 60.0 {
                activeArcIndices.append(arrIdx)
            } else {
                arcVisualState[a.globalIndex] = .idle
            }
        }

        for arrIdx in activeArcIndices {
            let a = arcs[arrIdx]
            let pos = a.note.position(at: calibratedChartMs)
            let wx = (pos.x - 0.5) * 2.0
            let wy = 0.36 + pos.y * 1.48

            var matchingTouches: [TouchContactSample] = []
            for touch in touches {
                if abs(touch.skyWorldX - wx) <= 0.88 && abs(touch.skyWorldY - wy) <= 0.92 {
                    matchingTouches.append(touch)
                }
            }

            var hasValidFinger = false
            var triggeredConflict = false

            for touch in matchingTouches {
                if let lockedColor = fingerColorLock[touch.touchID], lockedColor != a.note.color {
                    // Finger already locked to a different active arc color -> Red-Arc collision!
                    triggeredConflict = true
                } else {
                    fingerColorLock[touch.touchID] = a.note.color
                    hasValidFinger = true
                }
            }

            if triggeredConflict && !hasValidFinger {
                arcRedConflictUntilRealSec[a.globalIndex] = hostRealSec + 0.22
                arcLastHeldRealSec[a.globalIndex] = -.greatestFiniteMagnitude
            } else if hasValidFinger {
                arcLastHeldRealSec[a.globalIndex] = hostRealSec
            }

            let inConflict = hostRealSec < (arcRedConflictUntilRealSec[a.globalIndex] ?? -.greatestFiniteMagnitude)
            let lastHeld = arcLastHeldRealSec[a.globalIndex] ?? -.greatestFiniteMagnitude
            let isHeldWithGrace = !inConflict && ((hostRealSec - lastHeld) <= graceSec)

            if inConflict {
                arcVisualState[a.globalIndex] = .redConflict
            } else if isHeldWithGrace {
                arcVisualState[a.globalIndex] = .active
            } else {
                arcVisualState[a.globalIndex] = .idle
            }

            var idx = arcNextTickIndex[a.globalIndex] ?? 0
            while idx < a.ticksMs.count {
                let tickMs = Double(a.ticksMs[idx])
                if isHeldWithGrace && calibratedChartMs >= tickMs {
                    recordHit(grade: .shinyPure, realOffsetMs: 0.0, isTap: false)
                    spawnEffect(grade: .shinyPure, bias: .exact, wx: wx, wy: wy, chartMs: rawChartMs, realSec: hostRealSec, isSky: true, isContinuousTick: true)
                    idx += 1
                } else if !isHeldWithGrace && calibratedChartMs - tickMs > farChartWindow {
                    recordLost()
                    idx += 1
                } else {
                    break
                }
            }
            arcNextTickIndex[a.globalIndex] = idx
        }
    }

    // MARK: - Scoring & Tick Helpers

    private static func classifyTapOffset(realOffsetMs: Double) -> (JudgmentGrade, TimingBias) {
        let absMs = abs(realOffsetMs)
        let bias: TimingBias = absMs < 1.0 ? .exact : (realOffsetMs < 0 ? .early : .late)
        if absMs <= shinyPureWindowMs {
            return (.shinyPure, bias)
        } else if absMs <= pureWindowMs {
            return (.pure, bias)
        } else {
            return (.far, bias)
        }
    }

    private func recordHit(grade: JudgmentGrade, realOffsetMs: Double, isTap: Bool) {
        switch grade {
        case .shinyPure:
            stats.shinyPureCount += 1
            stats.pureCount += 1
            stats.combo += 1
        case .pure:
            stats.pureCount += 1
            if realOffsetMs < 0 { stats.pureEarlyCount += 1 } else { stats.pureLateCount += 1 }
            stats.combo += 1
        case .far:
            if realOffsetMs < 0 { stats.farEarlyCount += 1 } else { stats.farLateCount += 1 }
            stats.combo += 1
        case .lost:
            recordLost()
            return
        }
        stats.maxCombo = max(stats.maxCombo, stats.combo)
        if isTap {
            stats.tapSampleCount += 1
            stats.cumulativeTapOffsetRealMs += realOffsetMs
        }
    }

    private func recordLost() {
        stats.lostCount += 1
        stats.combo = 0
    }

    private func spawnEffect(
        grade: JudgmentGrade,
        bias: TimingBias,
        wx: Double,
        wy: Double,
        chartMs: Double,
        realSec: Double,
        isSky: Bool,
        isContinuousTick: Bool = false
    ) {
        let ev = HitEffectEvent(
            grade: grade,
            bias: bias,
            worldX: wx,
            worldY: wy,
            spawnChartTimeMs: chartMs,
            isSkyHit: isSky,
            isContinuousTick: isContinuousTick
        )
        activeEffects.append((ev, realSec))
    }

    private static func generateTicks(
        startMs: Int,
        endMs: Int,
        groupID: Int,
        timingEngine: ChartTimingEngine,
        densityFactor: Double
    ) -> [Int] {
        guard endMs > startMs else { return [] }
        let rawBPM = abs(timingEngine.bpm(at: Double(startMs), timingGroupID: groupID))
        let clampedBPM = min(max(rawBPM, 30.0), 400.0)
        // Standard half-beat tick interval scaled by TimingPointDensityFactor
        let stepMs = max(35.0, (30_000.0 / clampedBPM) / densityFactor)

        var ticks: [Int] = []
        var cursor = Double(startMs) + stepMs * 0.5
        let limit = Double(endMs) - 12.0
        while cursor <= limit {
            ticks.append(Int(cursor.rounded()))
            cursor += stepMs
        }
        if ticks.isEmpty {
            ticks.append((startMs + endMs) / 2)
        }
        return ticks
    }
}
