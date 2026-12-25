import Foundation

public struct TimelineDensityBucket: Equatable, Sendable {
    public let index: Int
    public let startTimeMs: Int
    public let endTimeMs: Int
    public var tapCount: Int
    public var holdCount: Int
    public var arcCount: Int
    public var arcTapCount: Int
    public var hasSixKeyNotes: Bool

    public var totalWeight: Int {
        tapCount + holdCount + arcCount + arcTapCount
    }
}

public struct TimelineBPMMarker: Equatable, Sendable {
    public let timeMs: Int
    public let bpm: Double
    public let timingGroupID: Int
    public let isNegative: Bool
    public let isZeroStop: Bool
    public let isExtremeJump: Bool
}

public struct TimelineSixKeyInterval: Equatable, Sendable {
    public let startTimeMs: Int
    public let endTimeMs: Int
}

public struct ChartTimelineModel: Equatable, Sendable {
    public let durationMs: Int
    public let buckets: [TimelineDensityBucket]
    public let maxBucketWeight: Int
    public let bpmMarkers: [TimelineBPMMarker]
    public let sixKeyIntervals: [TimelineSixKeyInterval]
    public let cameraCount: Int
    public let sceneControlCount: Int
}

/// Builds summary data for the native chart timeline visualizer (density histogram, BPM markers, 6K spans).
public enum TimelineBuilder {
    public static func build(from document: ChartDocument, bucketCount: Int = 160) -> ChartTimelineModel {
        let durationMs = max(1, document.maxTimeMs)
        let safeBuckets = max(1, bucketCount)
        let stepMs = Double(durationMs) / Double(safeBuckets)

        var buckets: [TimelineDensityBucket] = (0..<safeBuckets).map { i in
            TimelineDensityBucket(
                index: i,
                startTimeMs: Int(Double(i) * stepMs),
                endTimeMs: Int(Double(i + 1) * stepMs),
                tapCount: 0,
                holdCount: 0,
                arcCount: 0,
                arcTapCount: 0,
                hasSixKeyNotes: false
            )
        }

        func bucketIndex(for timeMs: Int) -> Int {
            let raw = Int(Double(max(0, timeMs)) / stepMs)
            return min(max(raw, 0), safeBuckets - 1)
        }

        for group in document.timingGroups {
            for tap in group.taps {
                let idx = bucketIndex(for: tap.timeMs)
                buckets[idx].tapCount += 1
                if tap.isExtraSixKeyLane {
                    buckets[idx].hasSixKeyNotes = true
                }
            }
            for hold in group.holds {
                let startIdx = bucketIndex(for: hold.startTimeMs)
                let endIdx = bucketIndex(for: hold.endTimeMs)
                for idx in startIdx...endIdx {
                    buckets[idx].holdCount += 1
                    if hold.isExtraSixKeyLane {
                        buckets[idx].hasSixKeyNotes = true
                    }
                }
            }
            for arc in group.arcs {
                if !arc.isVoid {
                    let startIdx = bucketIndex(for: arc.startTimeMs)
                    let endIdx = bucketIndex(for: arc.endTimeMs)
                    for idx in startIdx...endIdx {
                        buckets[idx].arcCount += 1
                    }
                }
                for at in arc.arcTaps {
                    let idx = bucketIndex(for: at.timeMs)
                    buckets[idx].arcTapCount += 1
                }
            }
        }

        let maxWeight = buckets.map(\.totalWeight).max() ?? 1

        // Collect BPM change markers across all timing groups (preserving group ID for gimmick inspection)
        var bpmMarkers: [TimelineBPMMarker] = []
        for group in document.timingGroups {
            var prevBPM: Double?
            for timing in group.timings {
                if prevBPM == nil || abs(timing.bpm - prevBPM!) > 0.001 {
                    bpmMarkers.append(
                        TimelineBPMMarker(
                            timeMs: timing.timeMs,
                            bpm: timing.bpm,
                            timingGroupID: group.id,
                            isNegative: timing.bpm < 0,
                            isZeroStop: abs(timing.bpm) < 1e-6,
                            isExtremeJump: abs(timing.bpm) >= 1000.0
                        )
                    )
                    prevBPM = timing.bpm
                }
            }
        }
        bpmMarkers.sort {
            if $0.timeMs != $1.timeMs { return $0.timeMs < $1.timeMs }
            return $0.timingGroupID < $1.timingGroupID
        }

        // Compute 6K intervals from `enwidenlanes` events
        var sixKeyIntervals: [TimelineSixKeyInterval] = []
        var activeStart: Int?
        for sc in document.allSceneControls where sc.kind == .enwidenLanes {
            let enabled = (sc.param2 ?? 0) != 0
            if enabled && activeStart == nil {
                activeStart = sc.timeMs
            } else if !enabled, let start = activeStart {
                let end = sc.timeMs + Int(sc.param1 ?? 0)
                sixKeyIntervals.append(TimelineSixKeyInterval(startTimeMs: start, endTimeMs: end))
                activeStart = nil
            }
        }
        if let start = activeStart {
            sixKeyIntervals.append(TimelineSixKeyInterval(startTimeMs: start, endTimeMs: durationMs))
        }

        return ChartTimelineModel(
            durationMs: durationMs,
            buckets: buckets,
            maxBucketWeight: max(1, maxWeight),
            bpmMarkers: bpmMarkers,
            sixKeyIntervals: sixKeyIntervals,
            cameraCount: document.allCameras.count,
            sceneControlCount: document.allSceneControls.count
        )
    }
}
