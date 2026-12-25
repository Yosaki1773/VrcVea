import Foundation
import simd
import ChartCore

/// A single textured quad slice representing either the core 4K track or one synthesized 6K outer lane.
public struct TrackQuadSlice: Equatable, Sendable {
    public let label: String
    public let minX: Float
    public let maxX: Float
    public let minU: Float
    public let maxU: Float
    public let alpha: Float

    public init(label: String, minX: Float, maxX: Float, minU: Float, maxU: Float, alpha: Float) {
        self.label = label
        self.minX = minX
        self.maxX = maxX
        self.minU = minU
        self.maxU = maxU
        self.alpha = alpha
    }
}

public struct EffectiveCameraPose: Equatable, Sendable {
    public let position: SIMD3<Float>
    public let rotationDegrees: SIMD3<Float>
    public let fovDegrees: Float
}

public struct SimultaneousConnectionAnchor: Equatable, Sendable {
    public let timeMs: Int
    public let timingGroupID: Int
    public let worldAX: Float
    public let worldAY: Float
    public let worldBX: Float
    public let worldBY: Float
}

/// Computes 4K/6K track layout, replacement-mode 6K UV slicing, camera pose,
/// ray-unprojected multi-touch coordinates, and simultaneous note connection anchors.
public enum TrackGeometry6K {
    public static let laneWidth: Float = 1.0
    public static let trackNearZ: Float = 1.60
    public static let trackFarZ: Float = -28.0
    public static let judgmentLineZ: Float = 0.0
    public static let skyBaseY: Float = 0.36
    public static let skyHeightScale: Float = 1.48

    public static func laneCenterX(lane: Int) -> Float {
        (Float(lane) - 2.5) * laneWidth
    }

    public static func arcWorldXY(affX: Double, affY: Double) -> SIMD2<Float> {
        let wx = Float((affX - 0.5) * 2.0) * laneWidth
        let wy = skyBaseY + Float(affY) * skyHeightScale
        return SIMD2<Float>(wx, wy)
    }

    /// Builds track surface quads for both default tracks and custom 4K replacement tracks.
    public static func buildTrackQuads(
        enwidenLanesProgress: Double,
        trackAlpha: Double,
        isReplacementTrackActive: Bool
    ) -> [TrackQuadSlice] {
        let alpha = Float(min(max(trackAlpha, 0.0), 1.0))
        guard alpha > 0.001 else { return [] }

        let p = Float(min(max(enwidenLanesProgress, 0.0), 1.0))
        var quads: [TrackQuadSlice] = [
            TrackQuadSlice(
                label: "core_4k",
                minX: -2.0 * laneWidth,
                maxX: 2.0 * laneWidth,
                minU: 0.0,
                maxU: 1.0,
                alpha: alpha
            )
        ]

        if p > 0.001 {
            let extWidth = p * laneWidth
            let extAlpha = alpha * p
            if isReplacementTrackActive {
                quads.append(
                    TrackQuadSlice(
                        label: "replacement_ext_lane_0",
                        minX: -2.0 * laneWidth - extWidth,
                        maxX: -2.0 * laneWidth,
                        minU: 0.0,
                        maxU: 0.25,
                        alpha: extAlpha
                    )
                )
                quads.append(
                    TrackQuadSlice(
                        label: "replacement_ext_lane_5",
                        minX: 2.0 * laneWidth,
                        maxX: 2.0 * laneWidth + extWidth,
                        minU: 0.75,
                        maxU: 1.0,
                        alpha: extAlpha
                    )
                )
            } else {
                quads.append(
                    TrackQuadSlice(
                        label: "native_ext_lane_0",
                        minX: -2.0 * laneWidth - extWidth,
                        maxX: -2.0 * laneWidth,
                        minU: 0.0,
                        maxU: 1.0,
                        alpha: extAlpha
                    )
                )
                quads.append(
                    TrackQuadSlice(
                        label: "native_ext_lane_5",
                        minX: 2.0 * laneWidth,
                        maxX: 2.0 * laneWidth + extWidth,
                        minU: 0.0,
                        maxU: 1.0,
                        alpha: extAlpha
                    )
                )
            }
        }

        return quads
    }

    public static func effectiveCameraPose(from snapshot: ChartVisualSnapshot) -> EffectiveCameraPose {
        let ew = Float(min(max(snapshot.scene.enwidenCameraProgress, 0.0), 1.0))
        // Calibrated directly against vulcanus.mp4 (4:3 & 16:9):
        // judgment line at ~79% screen height, Sky Input at ~45%, far horizon fading smoothly at ~15.5%,
        // and near track extending past 100% bottom edge with zero gap.
        let basePos = SIMD3<Float>(0.0, 2.28 + ew * 0.72, 2.25 + ew * 1.15)
        let baseRot = SIMD3<Float>(-25.8 - ew * 1.8, 0.0, 0.0)

        let cam = snapshot.camera
        let pos = basePos + SIMD3<Float>(
            Float(cam.moveX) * 0.01,
            Float(cam.moveY) * 0.01,
            Float(cam.moveZ) * 0.01
        )
        let rot = baseRot + SIMD3<Float>(
            Float(cam.rotX),
            Float(cam.rotY),
            Float(cam.rotZ)
        )
        return EffectiveCameraPose(position: pos, rotationDegrees: rot, fovDegrees: 62.0 + ew * 4.5)
    }

    public static func makeViewProjection(pose: EffectiveCameraPose, aspect: Float) -> simd_float4x4 {
        let fovRad = pose.fovDegrees * .pi / 180.0
        let yScale = 1.0 / tan(fovRad * 0.5)
        let xScale = yScale / max(0.2, aspect)
        let zNear: Float = 0.1
        let zFar: Float = 120.0
        let zRange = zFar - zNear
        let proj = simd_float4x4(columns: (
            SIMD4<Float>(xScale, 0, 0, 0),
            SIMD4<Float>(0, yScale, 0, 0),
            SIMD4<Float>(0, 0, -(zFar + zNear) / zRange, -1),
            SIMD4<Float>(0, 0, -(2 * zFar * zNear) / zRange, 0)
        ))

        let rx = pose.rotationDegrees.x * .pi / 180.0
        let ry = pose.rotationDegrees.y * .pi / 180.0
        let rz = pose.rotationDegrees.z * .pi / 180.0
        let rotX = simd_float4x4(columns: (
            [1, 0, 0, 0],
            [0, cos(-rx), sin(-rx), 0],
            [0, -sin(-rx), cos(-rx), 0],
            [0, 0, 0, 1]
        ))
        let rotY = simd_float4x4(columns: (
            [cos(-ry), 0, -sin(-ry), 0],
            [0, 1, 0, 0],
            [sin(-ry), 0, cos(-ry), 0],
            [0, 0, 0, 1]
        ))
        let rotZ = simd_float4x4(columns: (
            [cos(-rz), sin(-rz), 0, 0],
            [-sin(-rz), cos(-rz), 0, 0],
            [0, 0, 1, 0],
            [0, 0, 0, 1]
        ))
        let trans = simd_float4x4(columns: (
            [1, 0, 0, 0],
            [0, 1, 0, 0],
            [0, 0, 1, 0],
            [-pose.position.x, -pose.position.y, -pose.position.z, 1]
        ))
        return proj * rotZ * rotX * rotY * trans
    }

    /// Unprojects a normalized screen touch `(normX in 0...1, normY in 0...1)` against:
    /// 1. The ground plane (`y = 0`) to resolve ground lane `1...4` (or `0...5` when 6K is active).
    /// 2. The judgment plane (`z = 0`) to resolve 2D `(skyWorldX, skyWorldY)` for ArcTap & Arc tracking.
    public static func unprojectTouch(
        touchID: Int,
        normX: Double,
        normY: Double,
        isNewTouchDown: Bool,
        inverseViewProjection: simd_float4x4,
        isSixKeyActive: Bool
    ) -> TouchContactSample {
        let ndcX = Float(normX * 2.0 - 1.0)
        let ndcY = Float(1.0 - normY * 2.0)

        func unproject(ndcZ: Float) -> SIMD3<Float> {
            let clip = SIMD4<Float>(ndcX, ndcY, ndcZ, 1.0)
            let world = inverseViewProjection * clip
            let invW = abs(world.w) > 1e-6 ? (1.0 / world.w) : 1.0
            return SIMD3<Float>(world.x * invW, world.y * invW, world.z * invW)
        }

        let nearPt = unproject(ndcZ: -1.0)
        let farPt = unproject(ndcZ: 1.0)
        let dir = simd_normalize(farPt - nearPt)

        // 1. Intersect judgment plane `z = 0` for sky input
        var skyX: Double = Double(ndcX * 3.0)
        var skyY: Double = Double(max(0.0, (1.0 - normY) * 2.8))
        if abs(dir.z) > 1e-5 {
            let tZ = -nearPt.z / dir.z
            if tZ > 0 {
                let hitZ = nearPt + dir * tZ
                skyX = Double(hitZ.x)
                skyY = Double(hitZ.y)
            }
        }

        // 2. Intersect ground track plane `y = 0` for lane resolution
        var resolvedLane: Int? = nil
        if abs(dir.y) > 1e-5 {
            let tY = -nearPt.y / dir.y
            if tY > 0 {
                let hitY = nearPt + dir * tY
                let rawLaneFloat = (hitY.x / laneWidth) + 2.5
                let laneCandidate = Int(floor(rawLaneFloat + 0.5))
                if isSixKeyActive {
                    if (0...5).contains(laneCandidate) && hitY.z >= -8.0 && hitY.z <= 5.5 {
                        resolvedLane = laneCandidate
                    }
                } else {
                    if (1...4).contains(laneCandidate) && hitY.z >= -8.0 && hitY.z <= 5.5 {
                        resolvedLane = laneCandidate
                    }
                }
            }
        }

        return TouchContactSample(
            touchID: touchID,
            groundLane: resolvedLane,
            skyWorldX: skyX,
            skyWorldY: skyY,
            isNewTouchDown: isNewTouchDown
        )
    }

    /// Precomputes simultaneous note pairs (`Tap+Tap`, `Tap+ArcTap`, `ArcTap+ArcTap` at equal timestamps)
    /// to render crisp double-hit connection lines (天地双押连线).
    public static func buildSimultaneousConnections(from document: ChartDocument) -> [SimultaneousConnectionAnchor] {
        struct PointItem {
            let timeMs: Int
            let groupID: Int
            let wx: Float
            let wy: Float
        }

        var byTime: [Int: [PointItem]] = [:]
        for group in document.timingGroups where !group.attributes.noInput {
            for tap in group.taps {
                let wx = laneCenterX(lane: tap.lane)
                byTime[tap.timeMs, default: []].append(PointItem(timeMs: tap.timeMs, groupID: group.id, wx: wx, wy: 0.06))
            }
            for arc in group.arcs {
                for at in arc.arcTaps {
                    let pos = arc.position(at: Double(at.timeMs))
                    let w = arcWorldXY(affX: pos.x, affY: pos.y)
                    byTime[at.timeMs, default: []].append(PointItem(timeMs: at.timeMs, groupID: group.id, wx: w.x, wy: w.y))
                }
            }
        }

        var result: [SimultaneousConnectionAnchor] = []
        for timeMs in byTime.keys.sorted() {
            guard let pts = byTime[timeMs], pts.count >= 2 else { continue }
            let sortedPts = pts.sorted { $0.wx < $1.wx }
            for i in 0..<(sortedPts.count - 1) {
                let a = sortedPts[i]
                let b = sortedPts[i + 1]
                result.append(
                    SimultaneousConnectionAnchor(
                        timeMs: timeMs,
                        timingGroupID: a.groupID,
                        worldAX: a.wx,
                        worldAY: a.wy,
                        worldBX: b.wx,
                        worldBY: b.wy
                    )
                )
            }
        }
        return result
    }

    public static func arcColorRGBA(
        _ colorIndex: Int,
        isVoid: Bool,
        trackingState: ArcTrackingVisualState = .idle
    ) -> SIMD4<Float> {
        if isVoid {
            return SIMD4<Float>(0.78, 0.84, 0.94, 0.40)
        }
        if trackingState == .redConflict {
            return SIMD4<Float>(0.98, 0.14, 0.18, 0.96)
        }
        let boost: Float = (trackingState == .active) ? 1.12 : 0.76
        let alpha: Float = (trackingState == .active) ? 0.96 : 0.72
        switch colorIndex {
        case 0: return SIMD4<Float>(min(1.0, 0.18 * boost), min(1.0, 0.72 * boost), min(1.0, 0.98 * boost), alpha)
        case 1: return SIMD4<Float>(min(1.0, 0.96 * boost), min(1.0, 0.28 * boost), min(1.0, 0.56 * boost), alpha)
        case 2: return SIMD4<Float>(min(1.0, 0.24 * boost), min(1.0, 0.88 * boost), min(1.0, 0.52 * boost), alpha)
        case 3: return SIMD4<Float>(min(1.0, 0.95 * boost), min(1.0, 0.92 * boost), min(1.0, 0.98 * boost), alpha)
        default: return SIMD4<Float>(0.65 * boost, 0.65 * boost, 0.95 * boost, alpha)
        }
    }
}
