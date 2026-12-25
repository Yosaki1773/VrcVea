import Foundation

// MARK: - Header & Document

public struct ChartHeader: Equatable, Sendable {
    public var audioOffsetMs: Int
    public var timingPointDensityFactor: Double
    public var extraHeaders: [String: String]

    public init(
        audioOffsetMs: Int = 0,
        timingPointDensityFactor: Double = 1.0,
        extraHeaders: [String: String] = [:]
    ) {
        self.audioOffsetMs = audioOffsetMs
        self.timingPointDensityFactor = timingPointDensityFactor
        self.extraHeaders = extraHeaders
    }
}

public struct ChartDocument: Equatable, Sendable {
    public let header: ChartHeader
    public let timingGroups: [TimingGroup]
    public let warnings: [AFFParseWarning]

    public init(
        header: ChartHeader,
        timingGroups: [TimingGroup],
        warnings: [AFFParseWarning] = []
    ) {
        self.header = header
        self.timingGroups = timingGroups
        self.warnings = warnings
    }

    public var baseTimingGroup: TimingGroup {
        timingGroups[0]
    }

    public var allTaps: [TapNote] {
        timingGroups.flatMap(\.taps)
    }

    public var allHolds: [HoldNote] {
        timingGroups.flatMap(\.holds)
    }

    public var allArcs: [ArcNote] {
        timingGroups.flatMap(\.arcs)
    }

    public var allCameras: [CameraEvent] {
        timingGroups.flatMap(\.cameras).sorted { $0.timeMs < $1.timeMs }
    }

    public var allSceneControls: [SceneControlEvent] {
        timingGroups.flatMap(\.sceneControls).sorted {
            if $0.timeMs != $1.timeMs { return $0.timeMs < $1.timeMs }
            return $0.sourceLine < $1.sourceLine
        }
    }

    /// True if any tap/hold uses outer 6K lanes (0 or 5) or if an `enwidenlanes` scenecontrol exists.
    public var usesSixKeyLanes: Bool {
        for group in timingGroups {
            if group.taps.contains(where: { $0.lane == 0 || $0.lane == 5 }) { return true }
            if group.holds.contains(where: { $0.lane == 0 || $0.lane == 5 }) { return true }
            if group.sceneControls.contains(where: { $0.kind == .enwidenLanes }) { return true }
        }
        return false
    }

    public var maxTimeMs: Int {
        var result = 0
        for group in timingGroups {
            for t in group.timings { result = max(result, t.timeMs) }
            for tap in group.taps { result = max(result, tap.timeMs) }
            for hold in group.holds { result = max(result, hold.endTimeMs) }
            for arc in group.arcs {
                result = max(result, arc.endTimeMs)
                for at in arc.arcTaps { result = max(result, at.timeMs) }
            }
            for cam in group.cameras { result = max(result, cam.timeMs + cam.durationMs) }
            for sc in group.sceneControls { result = max(result, sc.timeMs) }
        }
        return result
    }

    public var totalArcTapCount: Int {
        timingGroups.reduce(0) { acc, group in
            acc + group.arcs.reduce(0) { $0 + $1.arcTaps.count }
        }
    }

    public var totalJudgableObjectCount: Int {
        var count = 0
        for group in timingGroups where !group.attributes.noInput {
            count += group.taps.count
            count += group.holds.count
            for arc in group.arcs {
                if !arc.isVoid {
                    count += 1
                }
                count += arc.arcTaps.count
            }
        }
        return count
    }
}

// MARK: - Timing Group & Timing

public struct TimingGroupAttributes: Equatable, Sendable {
    public var noInput: Bool
    public var fadingHolds: Bool
    public var angleX: Double?
    public var angleY: Double?
    public var rawTokens: [String]

    public init(
        noInput: Bool = false,
        fadingHolds: Bool = false,
        angleX: Double? = nil,
        angleY: Double? = nil,
        rawTokens: [String] = []
    ) {
        self.noInput = noInput
        self.fadingHolds = fadingHolds
        self.angleX = angleX
        self.angleY = angleY
        self.rawTokens = rawTokens
    }

    public static func parse(_ raw: String) -> TimingGroupAttributes {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return TimingGroupAttributes() }
        let tokens = trimmed
            .split(separator: "_")
            .map { String($0).trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty }

        var attrs = TimingGroupAttributes(rawTokens: tokens)
        for token in tokens {
            let lower = token.lowercased()
            if lower == "noinput" {
                attrs.noInput = true
            } else if lower == "fadingholds" {
                attrs.fadingHolds = true
            } else if lower.hasPrefix("anglex") {
                attrs.angleX = Double(lower.dropFirst("anglex".count))
            } else if lower.hasPrefix("angley") {
                attrs.angleY = Double(lower.dropFirst("angley".count))
            }
        }
        return attrs
    }
}

public struct TimingEvent: Equatable, Sendable {
    public let timeMs: Int
    public let bpm: Double
    public let beatsPerMeasure: Double
    public let sourceLine: Int

    public init(timeMs: Int, bpm: Double, beatsPerMeasure: Double, sourceLine: Int = 0) {
        self.timeMs = timeMs
        self.bpm = bpm
        self.beatsPerMeasure = beatsPerMeasure
        self.sourceLine = sourceLine
    }
}

public struct TimingGroup: Equatable, Sendable {
    public let id: Int
    public let attributes: TimingGroupAttributes
    public let timings: [TimingEvent]
    public let taps: [TapNote]
    public let holds: [HoldNote]
    public let arcs: [ArcNote]
    public let cameras: [CameraEvent]
    public let sceneControls: [SceneControlEvent]

    public init(
        id: Int,
        attributes: TimingGroupAttributes = TimingGroupAttributes(),
        timings: [TimingEvent] = [],
        taps: [TapNote] = [],
        holds: [HoldNote] = [],
        arcs: [ArcNote] = [],
        cameras: [CameraEvent] = [],
        sceneControls: [SceneControlEvent] = []
    ) {
        self.id = id
        self.attributes = attributes
        self.timings = timings
        self.taps = taps
        self.holds = holds
        self.arcs = arcs
        self.cameras = cameras
        self.sceneControls = sceneControls
    }
}

// MARK: - Notes

public struct TapNote: Equatable, Sendable {
    public let timeMs: Int
    /// Standard 4K lanes are 1...4; extended 6K lanes add 0 (far left) and 5 (far right).
    public let lane: Int
    public let timingGroupID: Int
    public let sourceLine: Int

    public init(timeMs: Int, lane: Int, timingGroupID: Int, sourceLine: Int = 0) {
        self.timeMs = timeMs
        self.lane = lane
        self.timingGroupID = timingGroupID
        self.sourceLine = sourceLine
    }

    public var isExtraSixKeyLane: Bool {
        lane == 0 || lane == 5
    }
}

public struct HoldNote: Equatable, Sendable {
    public let startTimeMs: Int
    public let endTimeMs: Int
    /// Standard 4K lanes are 1...4; extended 6K lanes add 0 and 5.
    public let lane: Int
    public let timingGroupID: Int
    public let sourceLine: Int

    public init(startTimeMs: Int, endTimeMs: Int, lane: Int, timingGroupID: Int, sourceLine: Int = 0) {
        self.startTimeMs = startTimeMs
        self.endTimeMs = endTimeMs
        self.lane = lane
        self.timingGroupID = timingGroupID
        self.sourceLine = sourceLine
    }

    public var durationMs: Int {
        max(0, endTimeMs - startTimeMs)
    }

    public var isExtraSixKeyLane: Bool {
        lane == 0 || lane == 5
    }
}

public enum ArcEasing: String, Equatable, Sendable, CaseIterable {
    case s
    case b
    case si
    case so
    case sisi
    case siso
    case sosi
    case soso

    /// Evaluates normalized arc position `(x, y)` at progress `p` in `0...1`.
    public func interpolate(
        startX: Double,
        endX: Double,
        startY: Double,
        endY: Double,
        progress rawP: Double
    ) -> (x: Double, y: Double) {
        let p = min(max(rawP, 0.0), 1.0)
        switch self {
        case .s:
            return (lerp(startX, endX, p), lerp(startY, endY, p))
        case .b:
            let b = cubicBezier(p)
            return (lerp(startX, endX, b), lerp(startY, endY, b))
        case .si:
            return (lerp(startX, endX, sineIn(p)), lerp(startY, endY, p))
        case .so:
            return (lerp(startX, endX, sineOut(p)), lerp(startY, endY, p))
        case .sisi:
            return (lerp(startX, endX, sineIn(p)), lerp(startY, endY, sineIn(p)))
        case .siso:
            return (lerp(startX, endX, sineIn(p)), lerp(startY, endY, sineOut(p)))
        case .sosi:
            return (lerp(startX, endX, sineOut(p)), lerp(startY, endY, sineIn(p)))
        case .soso:
            return (lerp(startX, endX, sineOut(p)), lerp(startY, endY, sineOut(p)))
        }
    }

    private func lerp(_ a: Double, _ b: Double, _ t: Double) -> Double {
        a + (b - a) * t
    }

    /// AFF `si`: fast start, slow end — `sin(pi/2 * p)`
    private func sineIn(_ p: Double) -> Double {
        sin(Double.pi * 0.5 * p)
    }

    /// AFF `so`: slow start, fast end — `1 - cos(pi/2 * p)`
    private func sineOut(_ p: Double) -> Double {
        1.0 - cos(Double.pi * 0.5 * p)
    }

    /// AFF `b`: smoothstep / cubic ease `3p^2 - 2p^3`
    private func cubicBezier(_ p: Double) -> Double {
        p * p * (3.0 - 2.0 * p)
    }
}

public struct ArcTapNote: Equatable, Sendable {
    public let timeMs: Int

    public init(timeMs: Int) {
        self.timeMs = timeMs
    }
}

public struct ArcNote: Equatable, Sendable {
    public let startTimeMs: Int
    public let endTimeMs: Int
    public let startX: Double
    public let endX: Double
    public let easing: ArcEasing
    public let startY: Double
    public let endY: Double
    /// 0 = blue, 1 = red, 2 = green, 3 = white/special (used in charts such as testify.aff)
    public let color: Int
    public let hitSound: String
    /// `true` indicates a skyline/trace (non-playable guide line, may carry ArcTaps).
    public let isVoid: Bool
    public let arcTaps: [ArcTapNote]
    public let timingGroupID: Int
    public let sourceLine: Int

    public init(
        startTimeMs: Int,
        endTimeMs: Int,
        startX: Double,
        endX: Double,
        easing: ArcEasing,
        startY: Double,
        endY: Double,
        color: Int,
        hitSound: String,
        isVoid: Bool,
        arcTaps: [ArcTapNote],
        timingGroupID: Int,
        sourceLine: Int = 0
    ) {
        self.startTimeMs = startTimeMs
        self.endTimeMs = endTimeMs
        self.startX = startX
        self.endX = endX
        self.easing = easing
        self.startY = startY
        self.endY = endY
        self.color = color
        self.hitSound = hitSound
        self.isVoid = isVoid
        self.arcTaps = arcTaps
        self.timingGroupID = timingGroupID
        self.sourceLine = sourceLine
    }

    public var isZeroLength: Bool {
        startTimeMs == endTimeMs
    }

    public func position(at timeMs: Double) -> (x: Double, y: Double) {
        let span = Double(endTimeMs - startTimeMs)
        if span <= 0 {
            return (startX, startY)
        }
        let p = (timeMs - Double(startTimeMs)) / span
        return easing.interpolate(startX: startX, endX: endX, startY: startY, endY: endY, progress: p)
    }
}

// MARK: - Camera & SceneControl

public enum CameraEasing: String, Equatable, Sendable, CaseIterable {
    case l
    case qi
    case qo
    case s
    case reset

    public func factor(at rawP: Double) -> Double {
        let p = min(max(rawP, 0.0), 1.0)
        switch self {
        case .l:
            return p
        case .qi:
            // Cubic ease-in
            return p * p * p
        case .qo:
            // Cubic ease-out
            let inv = 1.0 - p
            return 1.0 - inv * inv * inv
        case .s:
            // Smoothstep (cubic ease-in-out)
            return p * p * (3.0 - 2.0 * p)
        case .reset:
            return p >= 1.0 ? 1.0 : p
        }
    }
}

public struct CameraEvent: Equatable, Sendable {
    public let timeMs: Int
    public let moveX: Double
    public let moveY: Double
    public let moveZ: Double
    public let rotX: Double
    public let rotY: Double
    public let rotZ: Double
    public let easing: CameraEasing
    public let durationMs: Int
    public let timingGroupID: Int
    public let sourceLine: Int

    public init(
        timeMs: Int,
        moveX: Double,
        moveY: Double,
        moveZ: Double,
        rotX: Double,
        rotY: Double,
        rotZ: Double,
        easing: CameraEasing,
        durationMs: Int,
        timingGroupID: Int,
        sourceLine: Int = 0
    ) {
        self.timeMs = timeMs
        self.moveX = moveX
        self.moveY = moveY
        self.moveZ = moveZ
        self.rotX = rotX
        self.rotY = rotY
        self.rotZ = rotZ
        self.easing = easing
        self.durationMs = durationMs
        self.timingGroupID = timingGroupID
        self.sourceLine = sourceLine
    }
}

public enum SceneControlKind: Equatable, Sendable, Hashable {
    case trackHide
    case trackShow
    case trackDisplay
    case redline
    case arcahvDistort
    case arcahvDebris
    case hideGroup
    case enwidenCamera
    case enwidenLanes
    case custom(String)

    public init(rawType: String) {
        switch rawType.lowercased() {
        case "trackhide": self = .trackHide
        case "trackshow": self = .trackShow
        case "trackdisplay": self = .trackDisplay
        case "redline": self = .redline
        case "arcahvdistort": self = .arcahvDistort
        case "arcahvdebris": self = .arcahvDebris
        case "hidegroup": self = .hideGroup
        case "enwidencamera": self = .enwidenCamera
        case "enwidenlanes": self = .enwidenLanes
        default: self = .custom(rawType)
        }
    }

    public var rawName: String {
        switch self {
        case .trackHide: return "trackhide"
        case .trackShow: return "trackshow"
        case .trackDisplay: return "trackdisplay"
        case .redline: return "redline"
        case .arcahvDistort: return "arcahvdistort"
        case .arcahvDebris: return "arcahvdebris"
        case .hideGroup: return "hidegroup"
        case .enwidenCamera: return "enwidencamera"
        case .enwidenLanes: return "enwidenlanes"
        case .custom(let name): return name
        }
    }
}

public struct SceneControlEvent: Equatable, Sendable {
    public let timeMs: Int
    public let kind: SceneControlKind
    public let rawType: String
    /// First numeric parameter (e.g. duration in seconds or ms depending on command).
    public let param1: Double?
    /// Second numeric parameter (e.g. target flag `0`/`1`, or intensity `0...255`).
    public let param2: Int?
    public let timingGroupID: Int
    public let sourceLine: Int

    public init(
        timeMs: Int,
        rawType: String,
        param1: Double?,
        param2: Int?,
        timingGroupID: Int,
        sourceLine: Int = 0
    ) {
        self.timeMs = timeMs
        self.rawType = rawType
        self.kind = SceneControlKind(rawType: rawType)
        self.param1 = param1
        self.param2 = param2
        self.timingGroupID = timingGroupID
        self.sourceLine = sourceLine
    }
}

// MARK: - Diagnostics

public struct AFFParseWarning: Equatable, Sendable {
    public let lineNumber: Int
    public let message: String
    public let rawLine: String

    public init(lineNumber: Int, message: String, rawLine: String) {
        self.lineNumber = lineNumber
        self.message = message
        self.rawLine = rawLine
    }
}

public enum AFFParseError: Error, Equatable, LocalizedError, Sendable {
    case missingHeaderSeparator
    case syntaxError(line: Int, message: String, raw: String)
    case unclosedTimingGroup(startLine: Int)
    case unexpectedTimingGroupClose(line: Int)
    case nestedTimingGroupNotSupported(line: Int)
    case missingInitialTiming(timingGroupID: Int)

    public var errorDescription: String? {
        switch self {
        case .missingHeaderSeparator:
            return "AFF header separator '-' not found."
        case let .syntaxError(line, message, raw):
            return "Line \(line): \(message) [\(raw)]"
        case let .unclosedTimingGroup(startLine):
            return "Unclosed timinggroup starting at line \(startLine)."
        case let .unexpectedTimingGroupClose(line):
            return "Unexpected '};' at line \(line) outside of a timinggroup."
        case let .nestedTimingGroupNotSupported(line):
            return "Nested timinggroup at line \(line) is not supported."
        case let .missingInitialTiming(tgID):
            return "Timing group \(tgID) contains no timing(...) event."
        }
    }
}
