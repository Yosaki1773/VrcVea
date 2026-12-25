import Foundation

public struct AFFParserOptions: Equatable, Sendable {
    /// When `true`, unknown statements throw `AFFParseError`; when `false`, they are recorded as warnings.
    public var strictMode: Bool

    public init(strictMode: Bool = true) {
        self.strictMode = strictMode
    }
}

/// Pure-Swift AFF (Arcaea File Format) parser.
/// Supports headers, timinggroups, negative/extreme BPM, 4K/6K lanes (0...5),
/// zero-length & color-3 arcs, arctaps, camera events, and scenecontrol commands.
public struct AFFParser: Sendable {
    public let options: AFFParserOptions

    public init(options: AFFParserOptions = AFFParserOptions()) {
        self.options = options
    }

    public func parse(fileURL: URL) throws -> ChartDocument {
        let content = try String(contentsOf: fileURL, encoding: .utf8)
        return try parse(content)
    }

    public func parse(_ content: String) throws -> ChartDocument {
        // Normalize CRLF / CR into LF while preserving 1-based line numbers
        let normalized = content
            .replacingOccurrences(of: "\r\n", with: "\n")
            .replacingOccurrences(of: "\r", with: "\n")
        let lines = normalized.components(separatedBy: "\n")

        var header = ChartHeader()
        var bodyStartIndex: Int?

        for (idx, rawLine) in lines.enumerated() {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            if line == "-" {
                bodyStartIndex = idx + 1
                break
            }
            if line.isEmpty { continue }
            if let colon = line.firstIndex(of: ":") {
                let key = String(line[..<colon]).trimmingCharacters(in: .whitespaces)
                let val = String(line[line.index(after: colon)...]).trimmingCharacters(in: .whitespaces)
                switch key {
                case "AudioOffset":
                    if let intVal = Int(val) {
                        header.audioOffsetMs = intVal
                    } else {
                        throw AFFParseError.syntaxError(line: idx + 1, message: "Invalid AudioOffset", raw: rawLine)
                    }
                case "TimingPointDensityFactor":
                    if let dblVal = Double(val) {
                        header.timingPointDensityFactor = dblVal
                    } else {
                        throw AFFParseError.syntaxError(line: idx + 1, message: "Invalid TimingPointDensityFactor", raw: rawLine)
                    }
                default:
                    header.extraHeaders[key] = val
                }
            }
        }

        guard let startIdx = bodyStartIndex else {
            throw AFFParseError.missingHeaderSeparator
        }

        var builders: [TimingGroupBuilder] = [TimingGroupBuilder(id: 0, attributes: TimingGroupAttributes())]
        var currentGroupIndex = 0
        var openGroupStartLine: Int?
        var warnings: [AFFParseWarning] = []

        for idx in startIdx..<lines.count {
            let lineNo = idx + 1
            let trimmed = lines[idx].trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty { continue }

            // Timing group open: `timinggroup(attrs){` or `timinggroup(){`
            if trimmed.hasPrefix("timinggroup(") {
                if openGroupStartLine != nil {
                    throw AFFParseError.nestedTimingGroupNotSupported(line: lineNo)
                }
                guard let openParen = trimmed.firstIndex(of: "("),
                      let closeParen = trimmed.lastIndex(of: ")"),
                      closeParen > openParen else {
                    throw AFFParseError.syntaxError(line: lineNo, message: "Malformed timinggroup header", raw: trimmed)
                }
                let attrRaw = String(trimmed[trimmed.index(after: openParen)..<closeParen])
                let newID = builders.count
                builders.append(TimingGroupBuilder(id: newID, attributes: TimingGroupAttributes.parse(attrRaw)))
                currentGroupIndex = newID
                openGroupStartLine = lineNo
                continue
            }

            if trimmed == "{" {
                continue
            }

            if trimmed == "};" || trimmed == "}" {
                guard openGroupStartLine != nil else {
                    throw AFFParseError.unexpectedTimingGroupClose(line: lineNo)
                }
                currentGroupIndex = 0
                openGroupStartLine = nil
                continue
            }

            let tgID = builders[currentGroupIndex].id

            if trimmed.hasPrefix("timing(") {
                let event = try parseTiming(trimmed, lineNo: lineNo)
                builders[currentGroupIndex].timings.append(event)
            } else if trimmed.hasPrefix("(") {
                let tap = try parseTap(trimmed, timingGroupID: tgID, lineNo: lineNo)
                builders[currentGroupIndex].taps.append(tap)
            } else if trimmed.hasPrefix("hold(") {
                let hold = try parseHold(trimmed, timingGroupID: tgID, lineNo: lineNo)
                builders[currentGroupIndex].holds.append(hold)
            } else if trimmed.hasPrefix("arc(") {
                let arc = try parseArc(trimmed, timingGroupID: tgID, lineNo: lineNo)
                builders[currentGroupIndex].arcs.append(arc)
            } else if trimmed.hasPrefix("camera(") {
                let cam = try parseCamera(trimmed, timingGroupID: tgID, lineNo: lineNo)
                builders[currentGroupIndex].cameras.append(cam)
            } else if trimmed.hasPrefix("scenecontrol(") {
                let sc = try parseSceneControl(trimmed, timingGroupID: tgID, lineNo: lineNo)
                builders[currentGroupIndex].sceneControls.append(sc)
            } else if options.strictMode {
                throw AFFParseError.syntaxError(line: lineNo, message: "Unrecognized AFF statement", raw: trimmed)
            } else {
                warnings.append(AFFParseWarning(lineNumber: lineNo, message: "Ignored unrecognized statement", rawLine: trimmed))
            }
        }

        if let openLine = openGroupStartLine {
            throw AFFParseError.unclosedTimingGroup(startLine: openLine)
        }

        var groups: [TimingGroup] = []
        groups.reserveCapacity(builders.count)
        for builder in builders {
            if builder.timings.isEmpty {
                throw AFFParseError.missingInitialTiming(timingGroupID: builder.id)
            }
            groups.append(builder.buildSorted())
        }

        return ChartDocument(header: header, timingGroups: groups, warnings: warnings)
    }

    // MARK: - Statement Parsers

    private func parseTiming(_ line: String, lineNo: Int) throws -> TimingEvent {
        let args = try extractArguments(line, prefix: "timing(", lineNo: lineNo)
        guard args.count == 3,
              let t = Int(args[0]),
              let bpm = Double(args[1]),
              let beats = Double(args[2]) else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Invalid timing(...) arguments", raw: line)
        }
        return TimingEvent(timeMs: t, bpm: bpm, beatsPerMeasure: beats, sourceLine: lineNo)
    }

    private func parseTap(_ line: String, timingGroupID: Int, lineNo: Int) throws -> TapNote {
        let args = try extractArguments(line, prefix: "(", lineNo: lineNo)
        guard args.count == 2,
              let t = Int(args[0]),
              let lane = Int(args[1]) else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Invalid tap (t,lane); arguments", raw: line)
        }
        return TapNote(timeMs: t, lane: lane, timingGroupID: timingGroupID, sourceLine: lineNo)
    }

    private func parseHold(_ line: String, timingGroupID: Int, lineNo: Int) throws -> HoldNote {
        let args = try extractArguments(line, prefix: "hold(", lineNo: lineNo)
        guard args.count == 3,
              let t1 = Int(args[0]),
              let t2 = Int(args[1]),
              let lane = Int(args[2]) else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Invalid hold(t1,t2,lane); arguments", raw: line)
        }
        return HoldNote(startTimeMs: t1, endTimeMs: t2, lane: lane, timingGroupID: timingGroupID, sourceLine: lineNo)
    }

    private func parseArc(_ line: String, timingGroupID: Int, lineNo: Int) throws -> ArcNote {
        // Format: arc(t1,t2,x1,x2,easing,y1,y2,color,fx,isVoid)[arctap(t),...];
        guard let closeParen = line.firstIndex(of: ")") else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Missing ')' in arc statement", raw: line)
        }
        let arcHead = String(line[..<line.index(after: closeParen)]) + ";"
        let args = try extractArguments(arcHead, prefix: "arc(", lineNo: lineNo)
        guard args.count == 10,
              let t1 = Int(args[0]),
              let t2 = Int(args[1]),
              let x1 = Double(args[2]),
              let x2 = Double(args[3]),
              let easing = ArcEasing(rawValue: args[4]),
              let y1 = Double(args[5]),
              let y2 = Double(args[6]),
              let color = Int(args[7]),
              let isVoid = parseBool(args[9]) else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Invalid arc(...) arguments", raw: line)
        }

        let remainder = String(line[line.index(after: closeParen)...])
        var arcTaps: [ArcTapNote] = []
        if let openBracket = remainder.firstIndex(of: "["),
           let closeBracket = remainder.lastIndex(of: "]"),
           closeBracket > openBracket {
            let inner = String(remainder[remainder.index(after: openBracket)..<closeBracket])
            if !inner.trimmingCharacters(in: .whitespaces).isEmpty {
                let items = inner.split(separator: ",")
                arcTaps.reserveCapacity(items.count)
                for item in items {
                    let token = item.trimmingCharacters(in: .whitespaces)
                    guard token.hasPrefix("arctap("), token.hasSuffix(")") else {
                        throw AFFParseError.syntaxError(line: lineNo, message: "Invalid arctap token '\(token)'", raw: line)
                    }
                    let numStr = String(token.dropFirst("arctap(".count).dropLast())
                    guard let tapTime = Int(numStr.trimmingCharacters(in: .whitespaces)) else {
                        throw AFFParseError.syntaxError(line: lineNo, message: "Invalid arctap timestamp '\(numStr)'", raw: line)
                    }
                    arcTaps.append(ArcTapNote(timeMs: tapTime))
                }
                arcTaps.sort { $0.timeMs < $1.timeMs }
            }
        }

        return ArcNote(
            startTimeMs: t1,
            endTimeMs: t2,
            startX: x1,
            endX: x2,
            easing: easing,
            startY: y1,
            endY: y2,
            color: color,
            hitSound: args[8],
            isVoid: isVoid,
            arcTaps: arcTaps,
            timingGroupID: timingGroupID,
            sourceLine: lineNo
        )
    }

    private func parseCamera(_ line: String, timingGroupID: Int, lineNo: Int) throws -> CameraEvent {
        let args = try extractArguments(line, prefix: "camera(", lineNo: lineNo)
        guard args.count == 9,
              let t = Int(args[0]),
              let mx = Double(args[1]),
              let my = Double(args[2]),
              let mz = Double(args[3]),
              let rx = Double(args[4]),
              let ry = Double(args[5]),
              let rz = Double(args[6]),
              let easing = CameraEasing(rawValue: args[7].lowercased()),
              let duration = Int(args[8]) else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Invalid camera(...) arguments", raw: line)
        }
        return CameraEvent(
            timeMs: t,
            moveX: mx,
            moveY: my,
            moveZ: mz,
            rotX: rx,
            rotY: ry,
            rotZ: rz,
            easing: easing,
            durationMs: duration,
            timingGroupID: timingGroupID,
            sourceLine: lineNo
        )
    }

    private func parseSceneControl(_ line: String, timingGroupID: Int, lineNo: Int) throws -> SceneControlEvent {
        let args = try extractArguments(line, prefix: "scenecontrol(", lineNo: lineNo)
        guard args.count == 2 || args.count == 4,
              let t = Int(args[0]) else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Invalid scenecontrol(...) arguments", raw: line)
        }
        let typeName = args[1]
        var p1: Double?
        var p2: Int?
        if args.count == 4 {
            guard let d1 = Double(args[2]), let i2 = Int(args[3]) else {
                throw AFFParseError.syntaxError(line: lineNo, message: "Invalid scenecontrol numeric parameters", raw: line)
            }
            p1 = d1
            p2 = i2
        }
        return SceneControlEvent(
            timeMs: t,
            rawType: typeName,
            param1: p1,
            param2: p2,
            timingGroupID: timingGroupID,
            sourceLine: lineNo
        )
    }

    // MARK: - Helpers

    private func extractArguments(_ line: String, prefix: String, lineNo: Int) throws -> [String] {
        guard line.hasPrefix(prefix) else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Expected prefix '\(prefix)'", raw: line)
        }
        var body = line.dropFirst(prefix.count)
        if body.hasSuffix(";") {
            body = body.dropLast()
        }
        guard body.hasSuffix(")") else {
            throw AFFParseError.syntaxError(line: lineNo, message: "Missing closing ')'", raw: line)
        }
        body = body.dropLast()
        return body.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }
    }

    private func parseBool(_ token: String) -> Bool? {
        switch token.lowercased() {
        case "true": return true
        case "false": return false
        default: return nil
        }
    }
}

private struct TimingGroupBuilder {
    let id: Int
    let attributes: TimingGroupAttributes
    var timings: [TimingEvent] = []
    var taps: [TapNote] = []
    var holds: [HoldNote] = []
    var arcs: [ArcNote] = []
    var cameras: [CameraEvent] = []
    var sceneControls: [SceneControlEvent] = []

    func buildSorted() -> TimingGroup {
        TimingGroup(
            id: id,
            attributes: attributes,
            timings: timings.sorted {
                if $0.timeMs != $1.timeMs { return $0.timeMs < $1.timeMs }
                return $0.sourceLine < $1.sourceLine
            },
            taps: taps.sorted {
                if $0.timeMs != $1.timeMs { return $0.timeMs < $1.timeMs }
                if $0.lane != $1.lane { return $0.lane < $1.lane }
                return $0.sourceLine < $1.sourceLine
            },
            holds: holds.sorted {
                if $0.startTimeMs != $1.startTimeMs { return $0.startTimeMs < $1.startTimeMs }
                if $0.lane != $1.lane { return $0.lane < $1.lane }
                return $0.sourceLine < $1.sourceLine
            },
            arcs: arcs.sorted {
                if $0.startTimeMs != $1.startTimeMs { return $0.startTimeMs < $1.startTimeMs }
                return $0.sourceLine < $1.sourceLine
            },
            cameras: cameras.sorted {
                if $0.timeMs != $1.timeMs { return $0.timeMs < $1.timeMs }
                return $0.sourceLine < $1.sourceLine
            },
            sceneControls: sceneControls.sorted {
                if $0.timeMs != $1.timeMs { return $0.timeMs < $1.timeMs }
                return $0.sourceLine < $1.sourceLine
            }
        )
    }
}
