import Foundation

/// Playback speed configuration with exact 0.01x steps.
public struct PlaybackSpeedConfig: Equatable, Sendable {
    public static let minRateCenti = 25   // 0.25x
    public static let maxRateCenti = 200  // 2.00x

    /// Integer rate in hundredths (e.g. 100 = 1.00x, 75 = 0.75x, 123 = 1.23x).
    public private(set) var rateCenti: Int
    /// `true` keeps original pitch; `false` shifts pitch proportionally with speed (Varispeed).
    public var preservePitch: Bool
    /// `true` lets visual scroll speed scale with playback rate; `false` compensates to keep absolute approach time constant.
    public var scrollFollowsRate: Bool
    /// User configured base note scroll speed (e.g. 1.0 ... 6.5).
    public var baseScrollSpeed: Double

    public init(
        rateCenti: Int = 100,
        preservePitch: Bool = true,
        scrollFollowsRate: Bool = true,
        baseScrollSpeed: Double = 4.5
    ) {
        self.rateCenti = Self.clamp(rateCenti)
        self.preservePitch = preservePitch
        self.scrollFollowsRate = scrollFollowsRate
        self.baseScrollSpeed = baseScrollSpeed
    }

    public var playbackRate: Double {
        Double(rateCenti) / 100.0
    }

    public var isNativeOriginalSpeed: Bool {
        rateCenti == 100
    }

    public var formattedRate: String {
        String(format: "%.2f×", playbackRate)
    }

    public mutating func setRateCenti(_ value: Int) {
        rateCenti = Self.clamp(value)
    }

    public mutating func step(by deltaCenti: Int) {
        rateCenti = Self.clamp(rateCenti + deltaCenti)
    }

    /// Effective scroll multiplier applied to floor-position deltas.
    public var effectiveScrollSpeed: Double {
        if scrollFollowsRate {
            return baseScrollSpeed
        }
        return baseScrollSpeed / playbackRate
    }

    /// Chart-time starting point for an absolute wall-clock lead-in (default 3.000 seconds).
    public func leadInStartChartTimeMs(segmentStartMs: Double, absoluteLeadInSeconds: Double = 3.0) -> Double {
        segmentStartMs - absoluteLeadInSeconds * 1000.0 * playbackRate
    }

    private static func clamp(_ value: Int) -> Int {
        min(max(value, minRateCenti), maxRateCenti)
    }
}

/// Piecewise-linear BPM integrator for a single `TimingGroup`.
/// Supports negative BPM (backward scroll), 0 BPM (stop), extreme BPM jumps, and negative query times.
public struct TimingGroupIntegrator: Sendable {
    public let timingGroupID: Int
    public let timings: [TimingEvent]
    /// Cumulative floor position in `bpm * seconds` at each timing event boundary.
    private let cumulativePositions: [Double]

    public init(timingGroup: TimingGroup) {
        self.timingGroupID = timingGroup.id
        let sorted = timingGroup.timings.sorted {
            if $0.timeMs != $1.timeMs { return $0.timeMs < $1.timeMs }
            return $0.sourceLine < $1.sourceLine
        }
        self.timings = sorted

        var cum: [Double] = []
        cum.reserveCapacity(sorted.count)
        if sorted.isEmpty {
            self.cumulativePositions = []
            return
        }

        cum.append(0.0)
        for i in 1..<sorted.count {
            let prev = sorted[i - 1]
            let curr = sorted[i]
            let dtSec = Double(curr.timeMs - prev.timeMs) / 1000.0
            cum.append(cum[i - 1] + prev.bpm * dtSec)
        }
        self.cumulativePositions = cum
    }

    /// O(log N) exact floor position in `bpm * seconds` at any timestamp `timeMs` (including negative lead-in times).
    public func floorPosition(at timeMs: Double) -> Double {
        guard let first = timings.first else { return 0.0 }
        if timeMs <= Double(first.timeMs) {
            let dtSec = (timeMs - Double(first.timeMs)) / 1000.0
            return first.bpm * dtSec
        }

        let idx = lastTimingIndex(atOrBefore: timeMs)
        let base = timings[idx]
        let dtSec = (timeMs - Double(base.timeMs)) / 1000.0
        return cumulativePositions[idx] + base.bpm * dtSec
    }

    /// Active BPM at `timeMs`.
    public func bpm(at timeMs: Double) -> Double {
        guard let first = timings.first else { return 120.0 }
        if timeMs < Double(first.timeMs) {
            return first.bpm
        }
        return timings[lastTimingIndex(atOrBefore: timeMs)].bpm
    }

    /// Relative scroll distance between `noteTimeMs` and `currentTimeMs`, scaled by `PlaybackSpeedConfig`.
    /// Positive values mean the note is ahead of the judgment line; negative values mean past it (unless reversed by negative BPM).
    public func visualDeltaZ(
        noteTimeMs: Double,
        currentTimeMs: Double,
        speedConfig: PlaybackSpeedConfig,
        unitScale: Double = 1.0
    ) -> Double {
        let fpNote = floorPosition(at: noteTimeMs)
        let fpNow = floorPosition(at: currentTimeMs)
        return (fpNote - fpNow) * speedConfig.effectiveScrollSpeed * unitScale
    }

    /// Upper-bound binary search: finds largest index `i` where `timings[i].timeMs <= timeMs`.
    private func lastTimingIndex(atOrBefore timeMs: Double) -> Int {
        var lo = 0
        var hi = timings.count - 1
        var ans = 0
        while lo <= hi {
            let mid = (lo + hi) >> 1
            if Double(timings[mid].timeMs) <= timeMs {
                ans = mid
                lo = mid + 1
            } else {
                hi = mid - 1
            }
        }
        return ans
    }
}

/// Manages integrators for every `TimingGroup` in a `ChartDocument`.
public struct ChartTimingEngine: Sendable {
    private let integratorsByGroupID: [Int: TimingGroupIntegrator]

    public init(document: ChartDocument) {
        var map: [Int: TimingGroupIntegrator] = [:]
        map.reserveCapacity(document.timingGroups.count)
        for group in document.timingGroups {
            map[group.id] = TimingGroupIntegrator(timingGroup: group)
        }
        self.integratorsByGroupID = map
    }

    public func integrator(for timingGroupID: Int) -> TimingGroupIntegrator? {
        integratorsByGroupID[timingGroupID]
    }

    public func floorPosition(at timeMs: Double, timingGroupID: Int = 0) -> Double {
        integratorsByGroupID[timingGroupID]?.floorPosition(at: timeMs) ?? 0.0
    }

    public func bpm(at timeMs: Double, timingGroupID: Int = 0) -> Double {
        integratorsByGroupID[timingGroupID]?.bpm(at: timeMs) ?? 120.0
    }

    public func visualDeltaZ(
        noteTimeMs: Double,
        currentTimeMs: Double,
        timingGroupID: Int = 0,
        speedConfig: PlaybackSpeedConfig,
        unitScale: Double = 1.0
    ) -> Double {
        guard let integrator = integratorsByGroupID[timingGroupID] else { return 0.0 }
        return integrator.visualDeltaZ(
            noteTimeMs: noteTimeMs,
            currentTimeMs: currentTimeMs,
            speedConfig: speedConfig,
            unitScale: unitScale
        )
    }
}
