using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ArcPractice.Chart
{
    public readonly struct AffParserOptions
    {
        /// <summary>When true, unknown statements throw AffParseException; when false, they are recorded as warnings.</summary>
        public bool StrictMode { get; }

        public AffParserOptions(bool strictMode = true)
        {
            StrictMode = strictMode;
        }
    }

    /// <summary>
    /// Pure C# AFF (Arcaea File Format) parser.
    /// Supports headers, timinggroups, negative/zero/extreme BPM, 4K/6K lanes (0..5),
    /// zero-length and color-3 arcs, arctaps, camera events, and scenecontrol commands.
    /// </summary>
    public sealed class AffParser
    {
        public AffParserOptions Options { get; }

        public AffParser() : this(new AffParserOptions(strictMode: true))
        {
        }

        public AffParser(AffParserOptions options)
        {
            Options = options;
        }

        public ChartDocument ParseFile(string filePath)
        {
            string content = File.ReadAllText(filePath, Encoding.UTF8);
            return Parse(content);
        }

        public ChartDocument Parse(string content)
        {
            if (content == null)
                throw new ArgumentNullException(nameof(content));

            // Strip UTF-8 BOM if present and normalize line endings while preserving 1-based line numbers
            if (content.Length > 0 && content[0] == '\uFEFF')
                content = content.Substring(1);

            string normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = normalized.Split('\n');

            var header = new ChartHeader();
            int bodyStartIndex = -1;

            for (int idx = 0; idx < lines.Length; idx++)
            {
                string rawLine = lines[idx];
                string line = rawLine.Trim();
                if (line == "-")
                {
                    bodyStartIndex = idx + 1;
                    break;
                }
                if (line.Length == 0) continue;

                int colon = line.IndexOf(':');
                if (colon >= 0)
                {
                    string key = line.Substring(0, colon).Trim();
                    string val = line.Substring(colon + 1).Trim();
                    if (key == "AudioOffset")
                    {
                        if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intVal))
                            throw new AffParseException(AffParseErrorKind.SyntaxError, $"Line {idx + 1}: Invalid AudioOffset [{rawLine}]", idx + 1, rawLine);
                        header.AudioOffsetMs = intVal;
                    }
                    else if (key == "TimingPointDensityFactor")
                    {
                        if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double dblVal))
                            throw new AffParseException(AffParseErrorKind.SyntaxError, $"Line {idx + 1}: Invalid TimingPointDensityFactor [{rawLine}]", idx + 1, rawLine);
                        header.TimingPointDensityFactor = dblVal;
                    }
                    else
                    {
                        header.ExtraHeaders[key] = val;
                    }
                }
            }

            if (bodyStartIndex < 0)
                throw new AffParseException(AffParseErrorKind.MissingHeaderSeparator, "AFF header separator '-' not found.");

            var builders = new List<TimingGroupBuilder>
            {
                new TimingGroupBuilder(0, new TimingGroupAttributes())
            };
            int currentGroupIndex = 0;
            int? openGroupStartLine = null;
            var warnings = new List<AffParseWarning>();

            for (int idx = bodyStartIndex; idx < lines.Length; idx++)
            {
                int lineNo = idx + 1;
                string trimmed = lines[idx].Trim();
                if (trimmed.Length == 0) continue;

                // Timing group open: `timinggroup(attrs){` or `timinggroup(){`
                if (trimmed.StartsWith("timinggroup(", StringComparison.Ordinal))
                {
                    if (openGroupStartLine.HasValue)
                    {
                        throw new AffParseException(
                            AffParseErrorKind.NestedTimingGroupNotSupported,
                            $"Nested timinggroup at line {lineNo} is not supported.",
                            lineNo,
                            trimmed);
                    }
                    int openParen = trimmed.IndexOf('(');
                    int closeParen = trimmed.LastIndexOf(')');
                    if (openParen < 0 || closeParen <= openParen)
                    {
                        throw new AffParseException(
                            AffParseErrorKind.SyntaxError,
                            $"Line {lineNo}: Malformed timinggroup header [{trimmed}]",
                            lineNo,
                            trimmed);
                    }
                    string attrRaw = trimmed.Substring(openParen + 1, closeParen - openParen - 1);
                    int newId = builders.Count;
                    builders.Add(new TimingGroupBuilder(newId, TimingGroupAttributes.Parse(attrRaw)));
                    currentGroupIndex = newId;
                    openGroupStartLine = lineNo;
                    continue;
                }

                if (trimmed == "{")
                    continue;

                if (trimmed == "};" || trimmed == "}")
                {
                    if (!openGroupStartLine.HasValue)
                    {
                        throw new AffParseException(
                            AffParseErrorKind.UnexpectedTimingGroupClose,
                            $"Unexpected '{trimmed}' at line {lineNo} outside of a timinggroup.",
                            lineNo,
                            trimmed);
                    }
                    currentGroupIndex = 0;
                    openGroupStartLine = null;
                    continue;
                }

                var builder = builders[currentGroupIndex];
                int tgId = builder.Id;

                if (trimmed.StartsWith("timing(", StringComparison.Ordinal))
                {
                    builder.Timings.Add(ParseTiming(trimmed, lineNo));
                }
                else if (trimmed.StartsWith("(", StringComparison.Ordinal))
                {
                    builder.Taps.Add(ParseTap(trimmed, tgId, lineNo));
                }
                else if (trimmed.StartsWith("hold(", StringComparison.Ordinal))
                {
                    builder.Holds.Add(ParseHold(trimmed, tgId, lineNo));
                }
                else if (trimmed.StartsWith("arc(", StringComparison.Ordinal))
                {
                    builder.Arcs.Add(ParseArc(trimmed, tgId, lineNo));
                }
                else if (trimmed.StartsWith("camera(", StringComparison.Ordinal))
                {
                    builder.Cameras.Add(ParseCamera(trimmed, tgId, lineNo));
                }
                else if (trimmed.StartsWith("scenecontrol(", StringComparison.Ordinal))
                {
                    builder.SceneControls.Add(ParseSceneControl(trimmed, tgId, lineNo));
                }
                else if (Options.StrictMode)
                {
                    throw new AffParseException(
                        AffParseErrorKind.SyntaxError,
                        $"Line {lineNo}: Unrecognized AFF statement [{trimmed}]",
                        lineNo,
                        trimmed);
                }
                else
                {
                    warnings.Add(new AffParseWarning(lineNo, "Ignored unrecognized statement", trimmed));
                }
            }

            if (openGroupStartLine.HasValue)
            {
                throw new AffParseException(
                    AffParseErrorKind.UnclosedTimingGroup,
                    $"Unclosed timinggroup starting at line {openGroupStartLine.Value}.",
                    openGroupStartLine.Value);
            }

            var groups = new List<TimingGroup>(builders.Count);
            for (int i = 0; i < builders.Count; i++)
            {
                if (builders[i].Timings.Count == 0)
                {
                    throw new AffParseException(
                        AffParseErrorKind.MissingInitialTiming,
                        $"Timing group {builders[i].Id} contains no timing(...) event.");
                }
                groups.Add(builders[i].BuildSorted());
            }

            return new ChartDocument(header, groups, warnings);
        }

        private static TimingEvent ParseTiming(string line, int lineNo)
        {
            string[] args = ExtractArguments(line, "timing(", lineNo);
            if (args.Length != 3
                || !TryParseInt(args[0], out int t)
                || !TryParseDouble(args[1], out double bpm)
                || !TryParseDouble(args[2], out double beats))
            {
                throw Syntax(lineNo, "Invalid timing(...) arguments", line);
            }
            return new TimingEvent(t, bpm, beats, lineNo);
        }

        private static TapNote ParseTap(string line, int timingGroupId, int lineNo)
        {
            string[] args = ExtractArguments(line, "(", lineNo);
            if (args.Length != 2
                || !TryParseInt(args[0], out int t)
                || !TryParseInt(args[1], out int lane))
            {
                throw Syntax(lineNo, "Invalid tap (t,lane); arguments", line);
            }
            return new TapNote(t, lane, timingGroupId, lineNo);
        }

        private static HoldNote ParseHold(string line, int timingGroupId, int lineNo)
        {
            string[] args = ExtractArguments(line, "hold(", lineNo);
            if (args.Length != 3
                || !TryParseInt(args[0], out int t1)
                || !TryParseInt(args[1], out int t2)
                || !TryParseInt(args[2], out int lane))
            {
                throw Syntax(lineNo, "Invalid hold(t1,t2,lane); arguments", line);
            }
            return new HoldNote(t1, t2, lane, timingGroupId, lineNo);
        }

        private static ArcNote ParseArc(string line, int timingGroupId, int lineNo)
        {
            // Format: arc(t1,t2,x1,x2,easing,y1,y2,color,fx,isVoid)[arctap(t),...];
            int closeParen = line.IndexOf(')');
            if (closeParen < 0)
                throw Syntax(lineNo, "Missing ')' in arc statement", line);

            string arcHead = line.Substring(0, closeParen + 1) + ";";
            string[] args = ExtractArguments(arcHead, "arc(", lineNo);
            if (args.Length != 10
                || !TryParseInt(args[0], out int t1)
                || !TryParseInt(args[1], out int t2)
                || !TryParseDouble(args[2], out double x1)
                || !TryParseDouble(args[3], out double x2)
                || !ArcEasingExtensions.TryParse(args[4], out ArcEasing easing)
                || !TryParseDouble(args[5], out double y1)
                || !TryParseDouble(args[6], out double y2)
                || !TryParseInt(args[7], out int color)
                || !TryParseBool(args[9], out bool isVoid))
            {
                throw Syntax(lineNo, "Invalid arc(...) arguments", line);
            }

            string remainder = line.Substring(closeParen + 1);
            var arcTaps = new List<ArcTapNote>();
            int openBracket = remainder.IndexOf('[');
            int closeBracket = remainder.LastIndexOf(']');
            if (openBracket >= 0 && closeBracket > openBracket)
            {
                string inner = remainder.Substring(openBracket + 1, closeBracket - openBracket - 1).Trim();
                if (inner.Length > 0)
                {
                    string[] items = inner.Split(',');
                    arcTaps.Capacity = items.Length;
                    for (int i = 0; i < items.Length; i++)
                    {
                        string token = items[i].Trim();
                        if (!token.StartsWith("arctap(", StringComparison.Ordinal) || !token.EndsWith(")", StringComparison.Ordinal))
                            throw Syntax(lineNo, $"Invalid arctap token '{token}'", line);
                        string numStr = token.Substring(7, token.Length - 8).Trim();
                        if (!TryParseInt(numStr, out int tapTime))
                            throw Syntax(lineNo, $"Invalid arctap timestamp '{numStr}'", line);
                        arcTaps.Add(new ArcTapNote(tapTime));
                    }
                    arcTaps.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
                }
            }

            return new ArcNote(
                t1, t2, x1, x2, easing, y1, y2, color, args[8], isVoid, arcTaps, timingGroupId, lineNo);
        }

        private static CameraEvent ParseCamera(string line, int timingGroupId, int lineNo)
        {
            string[] args = ExtractArguments(line, "camera(", lineNo);
            if (args.Length != 9
                || !TryParseInt(args[0], out int t)
                || !TryParseDouble(args[1], out double mx)
                || !TryParseDouble(args[2], out double my)
                || !TryParseDouble(args[3], out double mz)
                || !TryParseDouble(args[4], out double rx)
                || !TryParseDouble(args[5], out double ry)
                || !TryParseDouble(args[6], out double rz)
                || !CameraEasingExtensions.TryParse(args[7], out CameraEasing easing)
                || !TryParseInt(args[8], out int duration))
            {
                throw Syntax(lineNo, "Invalid camera(...) arguments", line);
            }
            return new CameraEvent(t, mx, my, mz, rx, ry, rz, easing, duration, timingGroupId, lineNo);
        }

        private static SceneControlEvent ParseSceneControl(string line, int timingGroupId, int lineNo)
        {
            string[] args = ExtractArguments(line, "scenecontrol(", lineNo);
            if ((args.Length != 2 && args.Length != 4) || !TryParseInt(args[0], out int t))
                throw Syntax(lineNo, "Invalid scenecontrol(...) arguments", line);

            string typeName = args[1];
            double? p1 = null;
            int? p2 = null;
            if (args.Length == 4)
            {
                if (!TryParseDouble(args[2], out double d1) || !TryParseInt(args[3], out int i2))
                    throw Syntax(lineNo, "Invalid scenecontrol numeric parameters", line);
                p1 = d1;
                p2 = i2;
            }
            return new SceneControlEvent(t, typeName, p1, p2, timingGroupId, lineNo);
        }

        private static string[] ExtractArguments(string line, string prefix, int lineNo)
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
                throw Syntax(lineNo, $"Expected prefix '{prefix}'", line);

            int start = prefix.Length;
            int end = line.Length;
            if (end > start && line[end - 1] == ';')
                end--;
            if (end <= start || line[end - 1] != ')')
                throw Syntax(lineNo, "Missing closing ')'", line);
            end--;

            string body = line.Substring(start, end - start);
            string[] rawParts = body.Split(',');
            for (int i = 0; i < rawParts.Length; i++)
                rawParts[i] = rawParts[i].Trim();
            return rawParts;
        }

        private static bool TryParseInt(string s, out int value)
            => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        private static bool TryParseDouble(string s, out double value)
            => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool TryParseBool(string token, out bool value)
        {
            if (string.Equals(token, "true", StringComparison.OrdinalIgnoreCase))
            {
                value = true;
                return true;
            }
            if (string.Equals(token, "false", StringComparison.OrdinalIgnoreCase))
            {
                value = false;
                return true;
            }
            value = false;
            return false;
        }

        private static AffParseException Syntax(int lineNo, string message, string raw)
            => new AffParseException(AffParseErrorKind.SyntaxError, $"Line {lineNo}: {message} [{raw}]", lineNo, raw);

        private sealed class TimingGroupBuilder
        {
            public int Id { get; }
            public TimingGroupAttributes Attributes { get; }
            public List<TimingEvent> Timings { get; } = new List<TimingEvent>();
            public List<TapNote> Taps { get; } = new List<TapNote>();
            public List<HoldNote> Holds { get; } = new List<HoldNote>();
            public List<ArcNote> Arcs { get; } = new List<ArcNote>();
            public List<CameraEvent> Cameras { get; } = new List<CameraEvent>();
            public List<SceneControlEvent> SceneControls { get; } = new List<SceneControlEvent>();

            public TimingGroupBuilder(int id, TimingGroupAttributes attributes)
            {
                Id = id;
                Attributes = attributes;
            }

            public TimingGroup BuildSorted()
            {
                Timings.Sort((a, b) =>
                {
                    int c = a.TimeMs.CompareTo(b.TimeMs);
                    return c != 0 ? c : a.SourceLine.CompareTo(b.SourceLine);
                });
                Taps.Sort((a, b) =>
                {
                    int c = a.TimeMs.CompareTo(b.TimeMs);
                    if (c != 0) return c;
                    c = a.Lane.CompareTo(b.Lane);
                    return c != 0 ? c : a.SourceLine.CompareTo(b.SourceLine);
                });
                Holds.Sort((a, b) =>
                {
                    int c = a.StartTimeMs.CompareTo(b.StartTimeMs);
                    if (c != 0) return c;
                    c = a.Lane.CompareTo(b.Lane);
                    return c != 0 ? c : a.SourceLine.CompareTo(b.SourceLine);
                });
                Arcs.Sort((a, b) =>
                {
                    int c = a.StartTimeMs.CompareTo(b.StartTimeMs);
                    return c != 0 ? c : a.SourceLine.CompareTo(b.SourceLine);
                });
                Cameras.Sort((a, b) =>
                {
                    int c = a.TimeMs.CompareTo(b.TimeMs);
                    return c != 0 ? c : a.SourceLine.CompareTo(b.SourceLine);
                });
                SceneControls.Sort((a, b) =>
                {
                    int c = a.TimeMs.CompareTo(b.TimeMs);
                    return c != 0 ? c : a.SourceLine.CompareTo(b.SourceLine);
                });

                return new TimingGroup(Id, Attributes, Timings, Taps, Holds, Arcs, Cameras, SceneControls);
            }
        }
    }
}
