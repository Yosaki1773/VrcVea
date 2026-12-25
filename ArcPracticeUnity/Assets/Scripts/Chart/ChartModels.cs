using System;
using System.Collections.Generic;
using System.Globalization;
using Affdata.Core.Chart;
using Affdata.Core.Geometry;

namespace ArcPractice.Chart
{
    public sealed class ChartHeader
    {
        public int AudioOffsetMs { get; set; }
        public double TimingPointDensityFactor { get; set; }
        public Dictionary<string, string> ExtraHeaders { get; }

        public ChartHeader(
            int audioOffsetMs = 0,
            double timingPointDensityFactor = 1.0,
            Dictionary<string, string> extraHeaders = null)
        {
            AudioOffsetMs = audioOffsetMs;
            TimingPointDensityFactor = timingPointDensityFactor;
            ExtraHeaders = extraHeaders != null
                ? new Dictionary<string, string>(extraHeaders, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    public sealed class ChartDocument
    {
        public ChartHeader Header { get; }
        public IReadOnlyList<TimingGroup> TimingGroups { get; }
        public IReadOnlyList<AffParseWarning> Warnings { get; }

        private List<TapNote> _allTaps;
        private List<HoldNote> _allHolds;
        private List<ArcNote> _allArcs;
        private List<CameraEvent> _allCameras;
        private List<SceneControlEvent> _allSceneControls;

        public ChartDocument(
            ChartHeader header,
            IReadOnlyList<TimingGroup> timingGroups,
            IReadOnlyList<AffParseWarning> warnings = null)
        {
            Header = header ?? throw new ArgumentNullException(nameof(header));
            TimingGroups = timingGroups ?? throw new ArgumentNullException(nameof(timingGroups));
            Warnings = warnings ?? Array.Empty<AffParseWarning>();
        }

        public TimingGroup BaseTimingGroup => TimingGroups[0];

        public IReadOnlyList<TapNote> AllTaps
        {
            get
            {
                if (_allTaps == null)
                {
                    _allTaps = new List<TapNote>();
                    for (int i = 0; i < TimingGroups.Count; i++)
                        _allTaps.AddRange(TimingGroups[i].Taps);
                }
                return _allTaps;
            }
        }

        public IReadOnlyList<HoldNote> AllHolds
        {
            get
            {
                if (_allHolds == null)
                {
                    _allHolds = new List<HoldNote>();
                    for (int i = 0; i < TimingGroups.Count; i++)
                        _allHolds.AddRange(TimingGroups[i].Holds);
                }
                return _allHolds;
            }
        }

        public IReadOnlyList<ArcNote> AllArcs
        {
            get
            {
                if (_allArcs == null)
                {
                    _allArcs = new List<ArcNote>();
                    for (int i = 0; i < TimingGroups.Count; i++)
                        _allArcs.AddRange(TimingGroups[i].Arcs);
                }
                return _allArcs;
            }
        }

        public IReadOnlyList<CameraEvent> AllCameras
        {
            get
            {
                if (_allCameras == null)
                {
                    _allCameras = new List<CameraEvent>();
                    for (int i = 0; i < TimingGroups.Count; i++)
                        _allCameras.AddRange(TimingGroups[i].Cameras);
                    _allCameras.Sort((a, b) =>
                    {
                        int cmp = a.TimeMs.CompareTo(b.TimeMs);
                        return cmp != 0 ? cmp : a.SourceLine.CompareTo(b.SourceLine);
                    });
                }
                return _allCameras;
            }
        }

        public IReadOnlyList<SceneControlEvent> AllSceneControls
        {
            get
            {
                if (_allSceneControls == null)
                {
                    _allSceneControls = new List<SceneControlEvent>();
                    for (int i = 0; i < TimingGroups.Count; i++)
                        _allSceneControls.AddRange(TimingGroups[i].SceneControls);
                    _allSceneControls.Sort((a, b) =>
                    {
                        int cmp = a.TimeMs.CompareTo(b.TimeMs);
                        return cmp != 0 ? cmp : a.SourceLine.CompareTo(b.SourceLine);
                    });
                }
                return _allSceneControls;
            }
        }

        /// <summary>True if any tap/hold uses outer 6K lanes (0 or 5) or if an enwidenlanes scenecontrol exists.</summary>
        public bool UsesSixKeyLanes
        {
            get
            {
                for (int i = 0; i < TimingGroups.Count; i++)
                {
                    var group = TimingGroups[i];
                    for (int j = 0; j < group.Taps.Count; j++)
                        if (group.Taps[j].IsExtraSixKeyLane) return true;
                    for (int j = 0; j < group.Holds.Count; j++)
                        if (group.Holds[j].IsExtraSixKeyLane) return true;
                    for (int j = 0; j < group.SceneControls.Count; j++)
                        if (group.SceneControls[j].Kind == SceneControlKind.EnwidenLanes) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Exact AffdataEdit ArcChart.GetPlaybackEndTimes().End:
        /// Ignores noinput timing groups (e.g. Testify's 263s easter-egg text traces) so the HUD
        /// progress bar reaches 100% at the far right edge when playable notes finish.
        /// </summary>
        public int PlayableEndTimeMs
        {
            get
            {
                int result = 0;
                for (int i = 0; i < TimingGroups.Count; i++)
                {
                    var group = TimingGroups[i];
                    if (group.Attributes.NoInput) continue;
                    for (int j = 0; j < group.Taps.Count; j++)
                        if (group.Taps[j].TimeMs + 120 > result) result = group.Taps[j].TimeMs + 120;
                    for (int j = 0; j < group.Holds.Count; j++)
                        if (group.Holds[j].EndTimeMs + 500 > result) result = group.Holds[j].EndTimeMs + 500;
                    for (int j = 0; j < group.Arcs.Count; j++)
                    {
                        var arc = group.Arcs[j];
                        if (arc.EndTimeMs + 500 > result) result = arc.EndTimeMs + 500;
                        for (int k = 0; k < arc.ArcTaps.Count; k++)
                            if (arc.ArcTaps[k].TimeMs + 120 > result) result = arc.ArcTaps[k].TimeMs + 120;
                    }
                    for (int j = 0; j < group.Cameras.Count; j++)
                        if (group.Cameras[j].TimeMs + 120 > result) result = group.Cameras[j].TimeMs + 120;
                    for (int j = 0; j < group.SceneControls.Count; j++)
                        if (group.SceneControls[j].TimeMs + 120 > result) result = group.SceneControls[j].TimeMs + 120;
                }
                return result > 0 ? result : MaxTimeMs;
            }
        }

        public int MaxTimeMs
        {
            get
            {
                int result = 0;
                for (int i = 0; i < TimingGroups.Count; i++)
                {
                    var group = TimingGroups[i];
                    for (int j = 0; j < group.Timings.Count; j++)
                        if (group.Timings[j].TimeMs > result) result = group.Timings[j].TimeMs;
                    for (int j = 0; j < group.Taps.Count; j++)
                        if (group.Taps[j].TimeMs > result) result = group.Taps[j].TimeMs;
                    for (int j = 0; j < group.Holds.Count; j++)
                        if (group.Holds[j].EndTimeMs > result) result = group.Holds[j].EndTimeMs;
                    for (int j = 0; j < group.Arcs.Count; j++)
                    {
                        var arc = group.Arcs[j];
                        if (arc.EndTimeMs > result) result = arc.EndTimeMs;
                        for (int k = 0; k < arc.ArcTaps.Count; k++)
                            if (arc.ArcTaps[k].TimeMs > result) result = arc.ArcTaps[k].TimeMs;
                    }
                    for (int j = 0; j < group.Cameras.Count; j++)
                    {
                        int end = group.Cameras[j].TimeMs + group.Cameras[j].DurationMs;
                        if (end > result) result = end;
                    }
                    for (int j = 0; j < group.SceneControls.Count; j++)
                        if (group.SceneControls[j].TimeMs > result) result = group.SceneControls[j].TimeMs;
                }
                return result;
            }
        }

        public int TotalArcTapCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < TimingGroups.Count; i++)
                {
                    var arcs = TimingGroups[i].Arcs;
                    for (int j = 0; j < arcs.Count; j++)
                        count += arcs[j].ArcTaps.Count;
                }
                return count;
            }
        }

        public int TotalJudgableObjectCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < TimingGroups.Count; i++)
                {
                    var group = TimingGroups[i];
                    if (group.Attributes.NoInput) continue;
                    count += group.Taps.Count;
                    count += group.Holds.Count;
                    for (int j = 0; j < group.Arcs.Count; j++)
                    {
                        var arc = group.Arcs[j];
                        if (!arc.IsVoid) count++;
                        count += arc.ArcTaps.Count;
                    }
                }
                return count;
            }
        }

        /// <summary>Converts base timing group events into Affdata.Core BeatLineTiming structs for BeatLineGenerator.</summary>
        public List<BeatLineTiming> ToBaseBeatLineTimings()
        {
            var timings = BaseTimingGroup.Timings;
            var result = new List<BeatLineTiming>(timings.Count);
            for (int i = 0; i < timings.Count; i++)
            {
                var t = timings[i];
                result.Add(new BeatLineTiming(t.TimeMs, (float)t.Bpm, (float)t.BeatsPerMeasure));
            }
            return result;
        }
    }

    public sealed class TimingGroupAttributes
    {
        public bool NoInput { get; set; }
        public bool FadingHolds { get; set; }
        public bool NoClip { get; set; }
        public bool NoShadow { get; set; }
        public double ShadowOpacity { get; set; } = 1.0;
        public double? AngleX { get; set; }
        public double? AngleY { get; set; }
        public IReadOnlyList<string> RawTokens { get; }

        public TimingGroupAttributes(
            bool noInput = false,
            bool fadingHolds = false,
            double? angleX = null,
            double? angleY = null,
            IReadOnlyList<string> rawTokens = null,
            bool noClip = false,
            bool noShadow = false,
            double shadowOpacity = 1.0)
        {
            NoInput = noInput;
            FadingHolds = fadingHolds;
            NoClip = noClip;
            NoShadow = noShadow;
            ShadowOpacity = shadowOpacity;
            AngleX = angleX;
            AngleY = angleY;
            RawTokens = rawTokens ?? Array.Empty<string>();
        }

        public static TimingGroupAttributes Parse(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new TimingGroupAttributes();

            var parts = raw.Trim().Split('_');
            var tokens = new List<string>(parts.Length);
            bool noInput = false;
            bool fadingHolds = false;
            bool noClip = false;
            bool noShadow = false;
            double shadowOpacity = 1.0;
            double? angleX = null;
            double? angleY = null;

            for (int i = 0; i < parts.Length; i++)
            {
                string tok = parts[i].Trim();
                if (tok.Length == 0) continue;
                tokens.Add(tok);
                string lower = tok.ToLowerInvariant();
                if (lower == "noinput")
                {
                    noInput = true;
                }
                else if (lower == "fadingholds")
                {
                    fadingHolds = true;
                }
                else if (lower == "noclip")
                {
                    noClip = true;
                }
                else if (lower == "noshadow")
                {
                    noShadow = true;
                }
                else if (lower.StartsWith("opacity", StringComparison.Ordinal))
                {
                    if (int.TryParse(lower.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int op))
                        shadowOpacity = op / 255.0;
                }
                else if (lower.StartsWith("anglex", StringComparison.Ordinal))
                {
                    if (!angleX.HasValue && double.TryParse(lower.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        angleX = v;
                }
                else if (lower.StartsWith("angley", StringComparison.Ordinal))
                {
                    if (!angleY.HasValue && double.TryParse(lower.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        angleY = v;
                }
            }

            return new TimingGroupAttributes(noInput, fadingHolds, angleX, angleY, tokens, noClip, noShadow, shadowOpacity);
        }
    }

    public readonly struct TimingEvent : IEquatable<TimingEvent>
    {
        public int TimeMs { get; }
        public double Bpm { get; }
        public double BeatsPerMeasure { get; }
        public int SourceLine { get; }

        public TimingEvent(int timeMs, double bpm, double beatsPerMeasure, int sourceLine = 0)
        {
            TimeMs = timeMs;
            Bpm = bpm;
            BeatsPerMeasure = beatsPerMeasure;
            SourceLine = sourceLine;
        }

        public bool Equals(TimingEvent other)
            => TimeMs == other.TimeMs && Bpm.Equals(other.Bpm) && BeatsPerMeasure.Equals(other.BeatsPerMeasure) && SourceLine == other.SourceLine;

        public override bool Equals(object obj) => obj is TimingEvent other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(TimeMs, Bpm, BeatsPerMeasure, SourceLine);
    }

    public sealed class TimingGroup
    {
        public int Id { get; }
        public TimingGroupAttributes Attributes { get; }
        public IReadOnlyList<TimingEvent> Timings { get; }
        public IReadOnlyList<TapNote> Taps { get; }
        public IReadOnlyList<HoldNote> Holds { get; }
        public IReadOnlyList<ArcNote> Arcs { get; }
        public IReadOnlyList<CameraEvent> Cameras { get; }
        public IReadOnlyList<SceneControlEvent> SceneControls { get; }

        public TimingGroup(
            int id,
            TimingGroupAttributes attributes = null,
            IReadOnlyList<TimingEvent> timings = null,
            IReadOnlyList<TapNote> taps = null,
            IReadOnlyList<HoldNote> holds = null,
            IReadOnlyList<ArcNote> arcs = null,
            IReadOnlyList<CameraEvent> cameras = null,
            IReadOnlyList<SceneControlEvent> sceneControls = null)
        {
            Id = id;
            Attributes = attributes ?? new TimingGroupAttributes();
            Timings = timings ?? Array.Empty<TimingEvent>();
            Taps = taps ?? Array.Empty<TapNote>();
            Holds = holds ?? Array.Empty<HoldNote>();
            Arcs = arcs ?? Array.Empty<ArcNote>();
            Cameras = cameras ?? Array.Empty<CameraEvent>();
            SceneControls = sceneControls ?? Array.Empty<SceneControlEvent>();
        }
    }

    public readonly struct TapNote : IEquatable<TapNote>
    {
        public int TimeMs { get; }
        /// <summary>Standard 4K lanes are 1..4; extended 6K lanes add 0 (far left) and 5 (far right).</summary>
        public int Lane { get; }
        public int TimingGroupId { get; }
        public int SourceLine { get; }

        public TapNote(int timeMs, int lane, int timingGroupId, int sourceLine = 0)
        {
            TimeMs = timeMs;
            Lane = lane;
            TimingGroupId = timingGroupId;
            SourceLine = sourceLine;
        }

        public bool IsExtraSixKeyLane => Lane == 0 || Lane == 5;

        public bool Equals(TapNote other)
            => TimeMs == other.TimeMs && Lane == other.Lane && TimingGroupId == other.TimingGroupId && SourceLine == other.SourceLine;

        public override bool Equals(object obj) => obj is TapNote other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(TimeMs, Lane, TimingGroupId, SourceLine);
    }

    public readonly struct HoldNote : IEquatable<HoldNote>
    {
        public int StartTimeMs { get; }
        public int EndTimeMs { get; }
        /// <summary>Standard 4K lanes are 1..4; extended 6K lanes add 0 and 5.</summary>
        public int Lane { get; }
        public int TimingGroupId { get; }
        public int SourceLine { get; }

        public HoldNote(int startTimeMs, int endTimeMs, int lane, int timingGroupId, int sourceLine = 0)
        {
            StartTimeMs = startTimeMs;
            EndTimeMs = endTimeMs;
            Lane = lane;
            TimingGroupId = timingGroupId;
            SourceLine = sourceLine;
        }

        public int DurationMs => Math.Max(0, EndTimeMs - StartTimeMs);
        public bool IsExtraSixKeyLane => Lane == 0 || Lane == 5;

        public bool Equals(HoldNote other)
            => StartTimeMs == other.StartTimeMs && EndTimeMs == other.EndTimeMs && Lane == other.Lane && TimingGroupId == other.TimingGroupId && SourceLine == other.SourceLine;

        public override bool Equals(object obj) => obj is HoldNote other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(StartTimeMs, EndTimeMs, Lane, TimingGroupId, SourceLine);
    }

    public enum ArcEasing
    {
        S = 0,
        B = 1,
        Si = 2,
        So = 3,
        SiSi = 4,
        SiSo = 5,
        SoSi = 6,
        SoSo = 7
    }

    public static class ArcEasingExtensions
    {
        public static bool TryParse(string raw, out ArcEasing easing)
        {
            switch (raw)
            {
                case "s": easing = ArcEasing.S; return true;
                case "b": easing = ArcEasing.B; return true;
                case "si": easing = ArcEasing.Si; return true;
                case "so": easing = ArcEasing.So; return true;
                case "sisi": easing = ArcEasing.SiSi; return true;
                case "siso": easing = ArcEasing.SiSo; return true;
                case "sosi": easing = ArcEasing.SoSi; return true;
                case "soso": easing = ArcEasing.SoSo; return true;
                default: easing = ArcEasing.S; return false;
            }
        }

        public static ArcCurveType ToAffdataCurveType(this ArcEasing easing)
        {
            switch (easing)
            {
                case ArcEasing.B: return ArcCurveType.B;
                case ArcEasing.S: return ArcCurveType.S;
                case ArcEasing.Si: return ArcCurveType.Si;
                case ArcEasing.So: return ArcCurveType.So;
                case ArcEasing.SiSi: return ArcCurveType.SiSi;
                case ArcEasing.SiSo: return ArcCurveType.SiSo;
                case ArcEasing.SoSi: return ArcCurveType.SoSi;
                case ArcEasing.SoSo: return ArcCurveType.SoSo;
                default: return ArcCurveType.Unknown;
            }
        }

        /// <summary>Evaluates normalized arc position (x, y) at progress p clamped to 0..1.</summary>
        public static (double x, double y) Interpolate(
            this ArcEasing easing,
            double startX,
            double endX,
            double startY,
            double endY,
            double rawProgress)
        {
            double p = Math.Min(Math.Max(rawProgress, 0.0), 1.0);
            switch (easing)
            {
                case ArcEasing.S:
                    return (Lerp(startX, endX, p), Lerp(startY, endY, p));
                case ArcEasing.B:
                {
                    double b = CubicBezier(p);
                    return (Lerp(startX, endX, b), Lerp(startY, endY, b));
                }
                case ArcEasing.Si:
                    return (Lerp(startX, endX, SineIn(p)), Lerp(startY, endY, p));
                case ArcEasing.So:
                    return (Lerp(startX, endX, SineOut(p)), Lerp(startY, endY, p));
                case ArcEasing.SiSi:
                    return (Lerp(startX, endX, SineIn(p)), Lerp(startY, endY, SineIn(p)));
                case ArcEasing.SiSo:
                    return (Lerp(startX, endX, SineIn(p)), Lerp(startY, endY, SineOut(p)));
                case ArcEasing.SoSi:
                    return (Lerp(startX, endX, SineOut(p)), Lerp(startY, endY, SineIn(p)));
                case ArcEasing.SoSo:
                    return (Lerp(startX, endX, SineOut(p)), Lerp(startY, endY, SineOut(p)));
                default:
                    return (Lerp(startX, endX, p), Lerp(startY, endY, p));
            }
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;
        private static double SineIn(double p) => Math.Sin(Math.PI * 0.5 * p);
        private static double SineOut(double p) => 1.0 - Math.Cos(Math.PI * 0.5 * p);
        private static double CubicBezier(double p) => p * p * (3.0 - 2.0 * p);
    }

    public readonly struct ArcTapNote : IEquatable<ArcTapNote>
    {
        public int TimeMs { get; }

        public ArcTapNote(int timeMs)
        {
            TimeMs = timeMs;
        }

        public bool Equals(ArcTapNote other) => TimeMs == other.TimeMs;
        public override bool Equals(object obj) => obj is ArcTapNote other && Equals(other);
        public override int GetHashCode() => TimeMs;
    }

    public sealed class ArcNote
    {
        public int StartTimeMs { get; }
        public int EndTimeMs { get; }
        public double StartX { get; }
        public double EndX { get; }
        public ArcEasing Easing { get; }
        public double StartY { get; }
        public double EndY { get; }
        /// <summary>0 = blue, 1 = red, 2 = green, 3 = white/gray (e.g. testify.aff).</summary>
        public int Color { get; }
        public string HitSound { get; }
        /// <summary>True indicates a skyline/trace (non-playable guide line, may carry ArcTaps).</summary>
        public bool IsVoid { get; }
        public IReadOnlyList<ArcTapNote> ArcTaps { get; }
        public int TimingGroupId { get; }
        public int SourceLine { get; }

        public ArcNote(
            int startTimeMs,
            int endTimeMs,
            double startX,
            double endX,
            ArcEasing easing,
            double startY,
            double endY,
            int color,
            string hitSound,
            bool isVoid,
            IReadOnlyList<ArcTapNote> arcTaps,
            int timingGroupId,
            int sourceLine = 0)
        {
            StartTimeMs = startTimeMs;
            EndTimeMs = endTimeMs;
            StartX = startX;
            EndX = endX;
            Easing = easing;
            StartY = startY;
            EndY = endY;
            Color = color;
            HitSound = hitSound ?? "none";
            IsVoid = isVoid;
            ArcTaps = arcTaps ?? Array.Empty<ArcTapNote>();
            TimingGroupId = timingGroupId;
            SourceLine = sourceLine;
        }

        public bool IsZeroLength => StartTimeMs == EndTimeMs;

        public (double x, double y) PositionAt(double timeMs)
        {
            double span = EndTimeMs - StartTimeMs;
            if (span <= 0.0)
                return (StartX, StartY);
            double p = (timeMs - StartTimeMs) / span;
            return Easing.Interpolate(StartX, EndX, StartY, EndY, p);
        }
    }

    public enum CameraEasing
    {
        L = 0,
        Qi = 1,
        Qo = 2,
        S = 3,
        Reset = 4
    }

    public static class CameraEasingExtensions
    {
        public static bool TryParse(string raw, out CameraEasing easing)
        {
            switch (raw.ToLowerInvariant())
            {
                case "l": easing = CameraEasing.L; return true;
                case "qi": easing = CameraEasing.Qi; return true;
                case "qo": easing = CameraEasing.Qo; return true;
                case "s": easing = CameraEasing.S; return true;
                case "reset": easing = CameraEasing.Reset; return true;
                default: easing = CameraEasing.L; return false;
            }
        }

        public static double FactorAt(this CameraEasing easing, double rawProgress)
        {
            double p = Math.Min(Math.Max(rawProgress, 0.0), 1.0);
            switch (easing)
            {
                case CameraEasing.L:
                    return p;
                case CameraEasing.Qi:
                    return p * p * p;
                case CameraEasing.Qo:
                {
                    double inv = 1.0 - p;
                    return 1.0 - inv * inv * inv;
                }
                case CameraEasing.S:
                    return p * p * (3.0 - 2.0 * p);
                case CameraEasing.Reset:
                    return p >= 1.0 ? 1.0 : p;
                default:
                    return p;
            }
        }
    }

    public readonly struct CameraEvent : IEquatable<CameraEvent>
    {
        public int TimeMs { get; }
        public double MoveX { get; }
        public double MoveY { get; }
        public double MoveZ { get; }
        public double RotX { get; }
        public double RotY { get; }
        public double RotZ { get; }
        public CameraEasing Easing { get; }
        public int DurationMs { get; }
        public int TimingGroupId { get; }
        public int SourceLine { get; }

        public CameraEvent(
            int timeMs,
            double moveX,
            double moveY,
            double moveZ,
            double rotX,
            double rotY,
            double rotZ,
            CameraEasing easing,
            int durationMs,
            int timingGroupId,
            int sourceLine = 0)
        {
            TimeMs = timeMs;
            MoveX = moveX;
            MoveY = moveY;
            MoveZ = moveZ;
            RotX = rotX;
            RotY = rotY;
            RotZ = rotZ;
            Easing = easing;
            DurationMs = durationMs;
            TimingGroupId = timingGroupId;
            SourceLine = sourceLine;
        }

        public bool Equals(CameraEvent other)
            => TimeMs == other.TimeMs
               && MoveX.Equals(other.MoveX) && MoveY.Equals(other.MoveY) && MoveZ.Equals(other.MoveZ)
               && RotX.Equals(other.RotX) && RotY.Equals(other.RotY) && RotZ.Equals(other.RotZ)
               && Easing == other.Easing && DurationMs == other.DurationMs
               && TimingGroupId == other.TimingGroupId && SourceLine == other.SourceLine;

        public override bool Equals(object obj) => obj is CameraEvent other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(TimeMs, Easing, DurationMs, TimingGroupId, SourceLine);
    }

    public enum SceneControlKind
    {
        TrackHide,
        TrackShow,
        TrackDisplay,
        Redline,
        ArcahvDistort,
        ArcahvDebris,
        HideGroup,
        GroupAlpha,
        HudDissolve,
        EnwidenCamera,
        EnwidenLanes,
        Custom
    }

    public sealed class SceneControlEvent
    {
        public int TimeMs { get; }
        public SceneControlKind Kind { get; }
        public string RawType { get; }
        public double? Param1 { get; }
        public int? Param2 { get; }
        public int TimingGroupId { get; }
        public int SourceLine { get; }

        public SceneControlEvent(
            int timeMs,
            string rawType,
            double? param1,
            int? param2,
            int timingGroupId,
            int sourceLine = 0)
        {
            TimeMs = timeMs;
            RawType = rawType ?? string.Empty;
            Kind = ParseKind(RawType);
            Param1 = param1;
            Param2 = param2;
            TimingGroupId = timingGroupId;
            SourceLine = sourceLine;
        }

        public static SceneControlKind ParseKind(string rawType)
        {
            switch ((rawType ?? string.Empty).ToLowerInvariant())
            {
                case "trackhide": return SceneControlKind.TrackHide;
                case "trackshow": return SceneControlKind.TrackShow;
                case "trackdisplay": return SceneControlKind.TrackDisplay;
                case "redline": return SceneControlKind.Redline;
                case "arcahvdistort": return SceneControlKind.ArcahvDistort;
                case "arcahvdebris": return SceneControlKind.ArcahvDebris;
                case "hidegroup": return SceneControlKind.HideGroup;
                case "groupalpha": return SceneControlKind.GroupAlpha;
                case "huddissolve": return SceneControlKind.HudDissolve;
                case "enwidencamera": return SceneControlKind.EnwidenCamera;
                case "enwidenlanes": return SceneControlKind.EnwidenLanes;
                default: return SceneControlKind.Custom;
            }
        }
    }

    public readonly struct AffParseWarning
    {
        public int LineNumber { get; }
        public string Message { get; }
        public string RawLine { get; }

        public AffParseWarning(int lineNumber, string message, string rawLine)
        {
            LineNumber = lineNumber;
            Message = message;
            RawLine = rawLine;
        }
    }

    public enum AffParseErrorKind
    {
        MissingHeaderSeparator,
        SyntaxError,
        UnclosedTimingGroup,
        UnexpectedTimingGroupClose,
        NestedTimingGroupNotSupported,
        MissingInitialTiming
    }

    public sealed class AffParseException : Exception
    {
        public AffParseErrorKind ErrorKind { get; }
        public int LineNumber { get; }
        public string RawLine { get; }

        public AffParseException(AffParseErrorKind kind, string message, int lineNumber = 0, string rawLine = null)
            : base(message)
        {
            ErrorKind = kind;
            LineNumber = lineNumber;
            RawLine = rawLine;
        }
    }

    /// <summary>Coordinate helpers unified with Affdata.Core's 1/100 world scale.</summary>
    public static class ChartWorldCoordinates
    {
        /// <summary>
        /// Center X of a ground lane in Affdata.Core 1/100 world coordinates:
        /// Lane 1 = +6.375, Lane 2 = +2.125, Lane 3 = -2.125, Lane 4 = -6.375,
        /// 6K outer lanes: Lane 0 = +10.625, Lane 5 = -10.625.
        /// </summary>
        public static double LaneToWorldX(int lane)
        {
            return (2.5 - lane) * ArcCoordinates.LaneWidth;
        }

        public static double ArcXToWorld(double x) => ArcCoordinates.ArcXToWorld((float)x);
        public static double ArcYToWorld(double y) => ArcCoordinates.ArcYToWorld((float)y);
    }
}
