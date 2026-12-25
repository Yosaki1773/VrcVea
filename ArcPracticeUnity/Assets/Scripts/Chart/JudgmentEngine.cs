using System;
using System.Collections.Generic;
using Affdata.Core.Geometry;

namespace ArcPractice.Chart
{
    public enum JudgmentGrade
    {
        ShinyPure,
        Pure,
        Far,
        Lost
    }

    public enum TimingBias
    {
        Exact,
        Early,
        Late
    }

    public enum ArcTrackingVisualState
    {
        Idle,
        Active,
        RedConflict
    }

    public readonly struct TouchContactSample
    {
        public int TouchId { get; }
        /// <summary>Projected primary ground lane (0..5) if touch ray intersects the ground judgment region.</summary>
        public int? GroundLane { get; }
        /// <summary>Optional secondary ground lane during 6K enwidenCamera edge forgiveness (matching Arc-mobile 0x10073bd54).</summary>
        public int? SecondaryGroundLane { get; }
        /// <summary>Projected world X at the judgment plane (z = 0) in Affdata.Core 1/100 scale.</summary>
        public double SkyWorldX { get; }
        /// <summary>Projected world Y at the judgment plane (z = 0) in Affdata.Core 1/100 scale.</summary>
        public double SkyWorldY { get; }
        /// <summary>True only on the frame when this finger first touched down.</summary>
        public bool IsNewTouchDown { get; }

        public TouchContactSample(
            int touchId,
            int? groundLane,
            double skyWorldX,
            double skyWorldY,
            bool isNewTouchDown,
            int? secondaryGroundLane = null)
        {
            TouchId = touchId;
            GroundLane = groundLane;
            SecondaryGroundLane = secondaryGroundLane;
            SkyWorldX = skyWorldX;
            SkyWorldY = skyWorldY;
            IsNewTouchDown = isNewTouchDown;
        }

        public bool MatchesGroundLane(int lane)
            => (GroundLane.HasValue && GroundLane.Value == lane)
               || (SecondaryGroundLane.HasValue && SecondaryGroundLane.Value == lane);
    }

    public readonly struct HitEffectEvent
    {
        public JudgmentGrade Grade { get; }
        public TimingBias Bias { get; }
        public double WorldX { get; }
        public double WorldY { get; }
        public double SpawnChartTimeMs { get; }
        public bool IsSkyHit { get; }
        /// <summary>True for continuous Hold/Arc ticks (floating PURE badge only; silent and no full tap burst).</summary>
        public bool IsContinuousTick { get; }
        /// <summary>True for custom-SFX ArcTaps (uses ParticleSfxTap 0.48s effect).</summary>
        public bool IsSfxArcTap { get; }

        public HitEffectEvent(
            JudgmentGrade grade,
            TimingBias bias,
            double worldX,
            double worldY,
            double spawnChartTimeMs,
            bool isSkyHit,
            bool isContinuousTick = false,
            bool isSfxArcTap = false)
        {
            Grade = grade;
            Bias = bias;
            WorldX = worldX;
            WorldY = worldY;
            SpawnChartTimeMs = spawnChartTimeMs;
            IsSkyHit = isSkyHit;
            IsContinuousTick = isContinuousTick;
            IsSfxArcTap = isSfxArcTap;
        }
    }

    public readonly struct InstantArcContactEvent
    {
        public int ColorId { get; }
        public double WorldX { get; }
        public double WorldY { get; }

        public InstantArcContactEvent(int colorId, double worldX, double worldY)
        {
            ColorId = colorId;
            WorldX = worldX;
            WorldY = worldY;
        }
    }

    public struct JudgmentStats
    {
        public int TotalObjects;
        public int ShinyPureCount;
        public int PureCount; // Includes ShinyPureCount
        public int PureEarlyCount;
        public int PureLateCount;
        public int FarEarlyCount;
        public int FarLateCount;
        public int LostCount;
        public int Combo;
        public int MaxCombo;
        public int TapSampleCount;
        public double CumulativeTapOffsetRealMs;

        public JudgmentStats(int totalObjects)
        {
            TotalObjects = totalObjects;
            ShinyPureCount = 0;
            PureCount = 0;
            PureEarlyCount = 0;
            PureLateCount = 0;
            FarEarlyCount = 0;
            FarLateCount = 0;
            LostCount = 0;
            Combo = 0;
            MaxCombo = 0;
            TapSampleCount = 0;
            CumulativeTapOffsetRealMs = 0.0;
        }

        public int FarCount => FarEarlyCount + FarLateCount;
        public double MeanTapOffsetMs => TapSampleCount > 0 ? (CumulativeTapOffsetRealMs / TapSampleCount) : 0.0;

        /// <summary>Standard 10,000,000 normalized score + Shiny Pure (+1 each).</summary>
        public int Score
        {
            get
            {
                if (TotalObjects <= 0) return 0;
                double weighted = PureCount + FarCount * 0.5;
                int baseScore = (int)Math.Floor(10_000_000.0 * weighted / TotalObjects);
                return baseScore + ShinyPureCount;
            }
        }

        public bool IsPureMemory => TotalObjects > 0 && FarCount == 0 && LostCount == 0 && PureCount > 0;
        public bool IsFullRecall => TotalObjects > 0 && LostCount == 0 && (PureCount + FarCount) > 0;
    }

    public enum SoundTriggerKind
    {
        Tap,
        SkyTap,
        Custom
    }

    public readonly struct JudgedSoundTrigger : IEquatable<JudgedSoundTrigger>
    {
        public SoundTriggerKind Kind { get; }
        public string CustomClipName { get; }

        public static readonly JudgedSoundTrigger Tap = new JudgedSoundTrigger(SoundTriggerKind.Tap, null);
        public static readonly JudgedSoundTrigger SkyTap = new JudgedSoundTrigger(SoundTriggerKind.SkyTap, null);

        public static JudgedSoundTrigger Custom(string clipName) => new JudgedSoundTrigger(SoundTriggerKind.Custom, clipName);

        private JudgedSoundTrigger(SoundTriggerKind kind, string customClipName)
        {
            Kind = kind;
            CustomClipName = customClipName;
        }

        public bool Equals(JudgedSoundTrigger other)
            => Kind == other.Kind && string.Equals(CustomClipName, other.CustomClipName, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is JudgedSoundTrigger other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Kind, CustomClipName);
    }

    public sealed class JudgmentFrameResult
    {
        public JudgmentStats Stats { get; }
        public IReadOnlyList<JudgedSoundTrigger> SoundTriggers { get; }
        public IReadOnlyList<HitEffectEvent> ActiveHitEffects { get; }
        public IReadOnlyCollection<int> PressedLanes { get; }
        public IReadOnlyCollection<int> ConsumedTapIndices { get; }
        public IReadOnlyCollection<long> ConsumedArcTapKeys { get; }
        public IReadOnlyDictionary<int, bool> HoldActiveStates { get; }
        public IReadOnlyDictionary<int, ArcTrackingVisualState> ArcVisualStates { get; }
        public IReadOnlyList<InstantArcContactEvent> InstantArcContacts { get; }

        public JudgmentFrameResult(
            JudgmentStats stats,
            IReadOnlyList<JudgedSoundTrigger> soundTriggers,
            IReadOnlyList<HitEffectEvent> activeHitEffects,
            IReadOnlyCollection<int> pressedLanes,
            IReadOnlyCollection<int> consumedTapIndices,
            IReadOnlyCollection<long> consumedArcTapKeys,
            IReadOnlyDictionary<int, bool> holdActiveStates,
            IReadOnlyDictionary<int, ArcTrackingVisualState> arcVisualStates,
            IReadOnlyList<InstantArcContactEvent> instantArcContacts = null)
        {
            Stats = stats;
            SoundTriggers = soundTriggers;
            ActiveHitEffects = activeHitEffects;
            PressedLanes = pressedLanes;
            ConsumedTapIndices = consumedTapIndices;
            ConsumedArcTapKeys = consumedArcTapKeys;
            HoldActiveStates = holdActiveStates;
            ArcVisualStates = arcVisualStates;
            InstantArcContacts = instantArcContacts ?? Array.Empty<InstantArcContactEvent>();
        }
    }

    /// <summary>
    /// Multi-touch and AutoPlay judgment engine modeled directly after original Arcaea (Arc-mobile):
    /// - All timing windows, long-note tick evaluation, and red-arc timers operate in chart-time ms
    ///   (matching original GameModel &amp; Arcaea-practice-main across all playback speeds 0.25x..2.00x).
    /// - Tap/ArcTap timing windows (GameModel 0x10073c390 &amp; 0x10073b790):
    ///   ±25ms Shiny Pure, ±50ms Pure, ±100ms Far, -120..-101ms Early Lost (silent consume), &gt;+100ms overdue Lost.
    /// - Spatial hitboxes (GameModel 0x10073d0fc &amp; 0x10073b0ac) in 1/100 world units:
    ///   Arc: ±1.90 X, ±2.50 Y with touch Y clamped to [1.00, 5.50 * skyHeightScale];
    ///   ArcTap: ±3.02 X, [-3.10, +2.50] Y without Y clamping; both scaled by cameraHitboxScale.
    /// - Hold/Arc tick windows (0x10073c580 &amp; 0x10073c670):
    ///   Held hit lookahead +0.5 * interval; unheld miss grace min(2 * interval, 500ms) (head tick min(0.5 * interval, 500ms)).
    /// - LogicColor state machine (0x1007a8840 / 0x1007a88b4 / 0x1007a8ad4 / 0x1000d4644 / 0x10073a958):
    ///   Per-color finger lock, global usedTouchIds, gray arc (color 3) exempt, mid-arc lift lockout min(4*interval, 1000ms),
    ///   chain-end lockout reset, and 500ms cross-arc unlock when different-color arcs pass within 2.00 world units.
    /// </summary>
    public sealed class JudgmentEngine
    {
        public const double ShinyPureWindowMs = 25.0;
        public const double PureWindowMs = 50.0;
        public const double FarWindowMs = 100.0;
        public const double LostWindowMs = 120.0;
        public const double HoldEarlyActivateWindowMs = 100.0;
        public const double ArcTouchBeganEarlyWindowMs = 120.0;
        public const double LongNoteMaxMissGraceMs = 500.0;
        public const double ColorRedMaxDurationMs = 1000.0;
        public const double CrossArcUnlockDistanceWorld = 2.00;
        public const double CrossArcUnlockDurationMs = 500.0;
        public const double HitEffectLifetimeRealMs = 340.0;

        // Exact Arc-mobile (0x10073d0fc) spatial hit tolerances in Affdata.Core 1/100 world units
        // (LaneWidth = 4.25, ArcY0 = 1.00, ArcY1 = 5.50)
        public const double ArcTapToleranceWorldX = 3.02;      // (90 + 212) / 100
        public const double ArcTapToleranceWorldYUp = 2.50;    // 250 / 100
        public const double ArcTapToleranceWorldYDown = 3.10;  // (250 + 60) / 100
        public const double ArcTrackToleranceWorldX = 1.90;    // (90 + 100) / 100
        public const double ArcTrackToleranceWorldY = 2.50;    // 250 / 100
        public const double ArcSkyClampMinY = 1.00;            // 100 / 100
        public const double ArcSkyClampMaxY = 5.50;            // 550 / 100

        private sealed class LogicColorState
        {
            public readonly int ColorId;
            public double LastTickIntervalMs = 250.0;
            public bool ColorLockSuspended;
            public double ColorLockSuspendStartMs = double.NaN;
            public bool TouchedCorrectlyThisFrame;
            public bool HasEverLocked;
            public int LockedTouchId = -1;
            public double ReleaseLockoutStartMs = double.NaN;
            public bool IsRed;
            public double RedStartTimeMs = double.NaN;
            public double RedRemainingMs = -1.0;

            public LogicColorState(int colorId)
            {
                ColorId = colorId;
            }

            public void Reset()
            {
                LastTickIntervalMs = 250.0;
                ColorLockSuspended = false;
                ColorLockSuspendStartMs = double.NaN;
                TouchedCorrectlyThisFrame = false;
                HasEverLocked = false;
                LockedTouchId = -1;
                ReleaseLockoutStartMs = double.NaN;
                IsRed = false;
                RedStartTimeMs = double.NaN;
                RedRemainingMs = -1.0;
            }

            /// <summary>Exact port of LogicColor::updateFrame (0x1007a8840).</summary>
            public void BeginFrame(double chartTimeMs)
            {
                TouchedCorrectlyThisFrame = false;
                if (!double.IsNaN(ColorLockSuspendStartMs) && ColorLockSuspendStartMs + CrossArcUnlockDurationMs < chartTimeMs)
                {
                    ColorLockSuspended = false;
                    ColorLockSuspendStartMs = double.NaN;
                }

                if (IsRed && !double.IsNaN(RedStartTimeMs))
                {
                    double dur = Math.Min(4.0 * LastTickIntervalMs, ColorRedMaxDurationMs);
                    double elapsed = Math.Max(0.0, chartTimeMs - RedStartTimeMs);
                    double rem = dur - elapsed;
                    if (rem >= 0.0)
                    {
                        RedRemainingMs = rem;
                    }
                    else
                    {
                        RedRemainingMs = -1.0;
                        IsRed = false;
                        RedStartTimeMs = double.NaN;
                    }
                }
                else
                {
                    RedRemainingMs = -1.0;
                }
            }

            /// <summary>Exact port of LogicColor::releaseTouch (0x1007a8ad4).</summary>
            public void ReleaseTouch(int touchId, double chartTimeMs, HashSet<int> usedTouchIds, bool fromCrossUnlock)
            {
                if (LockedTouchId != touchId) return;
                LockedTouchId = -1;
                usedTouchIds.Remove(touchId);

                if (fromCrossUnlock || ColorLockSuspended)
                {
                    IsRed = false;
                    RedStartTimeMs = double.NaN;
                    RedRemainingMs = -1.0;
                    ReleaseLockoutStartMs = double.NaN;
                }
                else if (HasEverLocked)
                {
                    ReleaseLockoutStartMs = chartTimeMs;
                }
            }

            /// <summary>Exact port of LogicArcNote chain-end color reset (0x1000d4728).</summary>
            public void OnArcChainEnded()
            {
                HasEverLocked = false;
                ReleaseLockoutStartMs = double.NaN;
                IsRed = false;
                RedStartTimeMs = double.NaN;
                RedRemainingMs = -1.0;
            }

            /// <summary>Exact port of LogicColor::tryLockTouch (0x1007a88b4).</summary>
            public bool TryLockTouch(int touchId, double chartTimeMs, double arcIntervalMs, HashSet<int> usedTouchIds)
            {
                LastTickIntervalMs = Math.Max(1.0, arcIntervalMs);

                // 1. Mid-arc lift lockout cooldown: min(4 * interval, 1000ms)
                if (!double.IsNaN(ReleaseLockoutStartMs))
                {
                    double lockoutDur = Math.Min(4.0 * LastTickIntervalMs, ColorRedMaxDurationMs);
                    if (chartTimeMs - ReleaseLockoutStartMs < lockoutDur)
                    {
                        MarkRedConflict(chartTimeMs);
                        return false;
                    }
                    ReleaseLockoutStartMs = double.NaN;
                }

                // 2. Gray / Colorless arc (color == 3) never locks or turns red
                if (ColorId == 3)
                    return true;

                // 3. Same locked finger, or cross-arc unlock active
                if (LockedTouchId == touchId || ColorLockSuspended)
                {
                    TouchedCorrectlyThisFrame = true;
                    IsRed = false;
                    RedStartTimeMs = double.NaN;
                    RedRemainingMs = -1.0;
                    return true;
                }

                // 4. Already locked to a different active finger
                if (LockedTouchId != -1)
                {
                    MarkRedConflict(chartTimeMs);
                    return false;
                }

                // 5. Color is free, but this finger is already locked to another color
                if (usedTouchIds.Contains(touchId))
                {
                    MarkRedConflict(chartTimeMs);
                    return false;
                }

                // 6. Both free -> acquire lock
                TouchedCorrectlyThisFrame = true;
                HasEverLocked = true;
                LockedTouchId = touchId;
                usedTouchIds.Add(touchId);
                IsRed = false;
                RedStartTimeMs = double.NaN;
                RedRemainingMs = -1.0;
                return true;
            }

            private void MarkRedConflict(double chartTimeMs)
            {
                if (TouchedCorrectlyThisFrame) return;
                IsRed = true;
                if (RedRemainingMs < 0.0 || double.IsNaN(RedStartTimeMs))
                {
                    RedStartTimeMs = chartTimeMs;
                    RedRemainingMs = Math.Min(4.0 * LastTickIntervalMs, ColorRedMaxDurationMs);
                }
            }
        }

        private readonly struct IndexedTap
        {
            public readonly int GlobalIndex;
            public readonly TapNote Note;
            public readonly double WorldX;

            public IndexedTap(int globalIndex, TapNote note, double worldX)
            {
                GlobalIndex = globalIndex;
                Note = note;
                WorldX = worldX;
            }
        }

        private readonly struct IndexedArcTap
        {
            public readonly long Key;
            public readonly int TimeMs;
            public readonly double WorldX;
            public readonly double WorldY;
            public readonly string CustomHitSound;

            public IndexedArcTap(long key, int timeMs, double worldX, double worldY, string customHitSound)
            {
                Key = key;
                TimeMs = timeMs;
                WorldX = worldX;
                WorldY = worldY;
                CustomHitSound = customHitSound;
            }
        }

        private readonly struct IndexedHold
        {
            public readonly int GlobalIndex;
            public readonly HoldNote Note;
            public readonly double WorldX;
            public readonly double JudgeIntervalMs;
            public readonly int[] TicksMs;

            public IndexedHold(int globalIndex, HoldNote note, double worldX, double judgeIntervalMs, int[] ticksMs)
            {
                GlobalIndex = globalIndex;
                Note = note;
                WorldX = worldX;
                JudgeIntervalMs = judgeIntervalMs;
                TicksMs = ticksMs;
            }
        }

        private readonly struct IndexedArc
        {
            public readonly int GlobalIndex;
            public readonly ArcNote Note;
            public readonly bool EffectiveIsVoid;
            public readonly bool RenderHead;
            public readonly bool HasSolidSuccessor;
            public readonly double JudgeIntervalMs;
            public readonly int[] TicksMs;

            public IndexedArc(
                int globalIndex,
                ArcNote note,
                bool effectiveIsVoid,
                bool renderHead,
                bool hasSolidSuccessor,
                double judgeIntervalMs,
                int[] ticksMs)
            {
                GlobalIndex = globalIndex;
                Note = note;
                EffectiveIsVoid = effectiveIsVoid;
                RenderHead = renderHead;
                HasSolidSuccessor = hasSolidSuccessor;
                JudgeIntervalMs = judgeIntervalMs;
                TicksMs = ticksMs;
            }
        }

        private readonly struct ActiveEffectRecord
        {
            public readonly HitEffectEvent Event;
            public readonly double SpawnRealSec;

            public ActiveEffectRecord(HitEffectEvent ev, double spawnRealSec)
            {
                Event = ev;
                SpawnRealSec = spawnRealSec;
            }
        }

        private readonly List<IndexedTap> _taps;
        private readonly List<IndexedArcTap> _arcTaps;
        private readonly List<IndexedHold> _holds;
        private readonly List<IndexedArc> _arcs;

        public double JudgeOffsetBaseMs { get; set; }

        private JudgmentStats _stats;
        public JudgmentStats Stats => _stats;

        private readonly HashSet<int> _consumedTaps = new HashSet<int>();
        private readonly HashSet<long> _consumedArcTaps = new HashSet<long>();
        private readonly HashSet<int> _holdActivated = new HashSet<int>();
        private readonly HashSet<int> _holdAudioPlayed = new HashSet<int>();
        private readonly HashSet<int> _arcAudioPlayed = new HashSet<int>();
        private readonly HashSet<int> _arcChainEnded = new HashSet<int>();
        private readonly HashSet<int> _instantArcContacted = new HashSet<int>();
        private readonly Dictionary<int, int> _holdNextTickIndex = new Dictionary<int, int>();
        private readonly Dictionary<int, bool> _holdActive = new Dictionary<int, bool>();

        private readonly Dictionary<int, int> _arcNextTickIndex = new Dictionary<int, int>();
        private readonly Dictionary<int, ArcTrackingVisualState> _arcVisualState = new Dictionary<int, ArcTrackingVisualState>();

        private readonly Dictionary<int, LogicColorState> _colorStates = new Dictionary<int, LogicColorState>();
        private readonly HashSet<int> _usedArcTouchIds = new HashSet<int>();
        private readonly HashSet<int> _previousActiveTouchIds = new HashSet<int>();

        private readonly List<ActiveEffectRecord> _activeEffects = new List<ActiveEffectRecord>();
        private double _previousChartTimeMs = double.NegativeInfinity;

        public JudgmentEngine(ChartDocument document, ChartTimingEngine timingEngine = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var engine = timingEngine ?? new ChartTimingEngine(document);
            double density = Math.Max(0.25, document.Header.TimingPointDensityFactor);

            _taps = new List<IndexedTap>();
            _arcTaps = new List<IndexedArcTap>();
            _holds = new List<IndexedHold>();
            _arcs = new List<IndexedArc>();

            int tapIdx = 0;
            int holdIdx = 0;
            int arcIdx = 0;
            int totalObjects = 0;

            for (int g = 0; g < document.TimingGroups.Count; g++)
            {
                var group = document.TimingGroups[g];
                if (group.Attributes.NoInput) continue;

                for (int i = 0; i < group.Taps.Count; i++)
                {
                    var t = group.Taps[i];
                    _taps.Add(new IndexedTap(tapIdx++, t, ChartWorldCoordinates.LaneToWorldX(t.Lane)));
                    totalObjects++;
                }

                for (int i = 0; i < group.Holds.Count; i++)
                {
                    var h = group.Holds[i];
                    double interval = ComputeJudgeIntervalMs(h.StartTimeMs, group.Id, engine, density);
                    int[] ticks = GenerateLongNoteTicks(h.StartTimeMs, h.EndTimeMs, interval, firstIndex: 1, isArc: false);
                    _holds.Add(new IndexedHold(holdIdx++, h, ChartWorldCoordinates.LaneToWorldX(h.Lane), interval, ticks));
                    totalObjects += ticks.Length;
                }

                // Collect raw arcs for this judgable group to evaluate connected heads & tails (matching LogicArcNote)
                var groupArcs = group.Arcs;
                for (int i = 0; i < groupArcs.Count; i++)
                {
                    var a = groupArcs[i];
                    bool effectiveIsVoid = a.IsVoid || a.ArcTaps.Count > 0;
                    bool renderHead = true;
                    bool hasSolidSuccessor = false;

                    if (!effectiveIsVoid)
                    {
                        for (int j = 0; j < groupArcs.Count; j++)
                        {
                            if (i == j) continue;
                            var other = groupArcs[j];
                            bool otherVoid = other.IsVoid || other.ArcTaps.Count > 0;
                            if (otherVoid) continue;

                            if (renderHead
                                && Math.Abs((long)other.EndTimeMs - a.StartTimeMs) <= 9
                                && Math.Abs(other.EndX - a.StartX) < 0.1
                                && Math.Abs(other.EndY - a.StartY) < 0.00001)
                            {
                                renderHead = false;
                            }

                            if (!hasSolidSuccessor
                                && other.Color == a.Color
                                && Math.Abs((long)a.EndTimeMs - other.StartTimeMs) <= 9
                                && Math.Abs(a.EndX - other.StartX) < 0.1
                                && Math.Abs(a.EndY - other.StartY) < 0.00001)
                            {
                                hasSolidSuccessor = true;
                            }
                        }
                    }

                    double interval = ComputeJudgeIntervalMs(a.StartTimeMs, group.Id, engine, density);
                    int[] ticks = (!effectiveIsVoid && !a.IsZeroLength)
                        ? GenerateLongNoteTicks(a.StartTimeMs, a.EndTimeMs, interval, firstIndex: renderHead ? 1 : 0, isArc: true)
                        : Array.Empty<int>();
                    _arcs.Add(new IndexedArc(arcIdx, a, effectiveIsVoid, renderHead, hasSolidSuccessor, interval, ticks));
                    totalObjects += ticks.Length;

                    if (!effectiveIsVoid)
                        GetOrCreateColorState(a.Color);

                    string customFx = (string.IsNullOrEmpty(a.HitSound) || string.Equals(a.HitSound, "none", StringComparison.OrdinalIgnoreCase))
                        ? null
                        : a.HitSound;

                    for (int subIdx = 0; subIdx < a.ArcTaps.Count; subIdx++)
                    {
                        var at = a.ArcTaps[subIdx];
                        var (ax, ay) = a.PositionAt(at.TimeMs);
                        double wx = ChartWorldCoordinates.ArcXToWorld(ax);
                        double wy = ChartWorldCoordinates.ArcYToWorld(ay);
                        long key = ((long)arcIdx << 20) | (uint)subIdx;
                        _arcTaps.Add(new IndexedArcTap(key, at.TimeMs, wx, wy, customFx));
                        totalObjects++;
                    }
                    arcIdx++;
                }
            }

            _taps.Sort((a, b) => a.Note.TimeMs.CompareTo(b.Note.TimeMs));
            _arcTaps.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
            _stats = new JudgmentStats(totalObjects);
        }

        private LogicColorState GetOrCreateColorState(int colorId)
        {
            if (!_colorStates.TryGetValue(colorId, out var state))
            {
                state = new LogicColorState(colorId);
                _colorStates[colorId] = state;
            }
            return state;
        }

        public void Reset(double startChartTimeMs)
        {
            int total = _stats.TotalObjects;
            _stats = new JudgmentStats(total);
            _consumedTaps.Clear();
            _consumedArcTaps.Clear();
            _holdActivated.Clear();
            _holdAudioPlayed.Clear();
            _arcAudioPlayed.Clear();
            _arcChainEnded.Clear();
            _instantArcContacted.Clear();
            _holdNextTickIndex.Clear();
            _holdActive.Clear();
            _arcNextTickIndex.Clear();
            _arcVisualState.Clear();
            _usedArcTouchIds.Clear();
            _previousActiveTouchIds.Clear();
            foreach (var kv in _colorStates)
                kv.Value.Reset();
            _activeEffects.Clear();
            _previousChartTimeMs = startChartTimeMs;

            for (int i = 0; i < _taps.Count; i++)
            {
                if (_taps[i].Note.TimeMs < startChartTimeMs - 5.0)
                    _consumedTaps.Add(_taps[i].GlobalIndex);
            }
            for (int i = 0; i < _arcTaps.Count; i++)
            {
                if (_arcTaps[i].TimeMs < startChartTimeMs - 5.0)
                    _consumedArcTaps.Add(_arcTaps[i].Key);
            }
            for (int i = 0; i < _holds.Count; i++)
            {
                var h = _holds[i];
                if (h.Note.StartTimeMs < startChartTimeMs - 5.0)
                    _holdAudioPlayed.Add(h.GlobalIndex);
                int first = h.TicksMs.Length;
                for (int k = 0; k < h.TicksMs.Length; k++)
                {
                    if (h.TicksMs[k] >= startChartTimeMs - 5.0) { first = k; break; }
                }
                _holdNextTickIndex[h.GlobalIndex] = first;
            }
            for (int i = 0; i < _arcs.Count; i++)
            {
                var a = _arcs[i];
                if (a.Note.StartTimeMs < startChartTimeMs - 5.0)
                {
                    _arcAudioPlayed.Add(a.GlobalIndex);
                    _instantArcContacted.Add(a.GlobalIndex);
                }
                if (a.Note.EndTimeMs < startChartTimeMs - 5.0)
                {
                    _arcChainEnded.Add(a.GlobalIndex);
                }
                int first = a.TicksMs.Length;
                for (int k = 0; k < a.TicksMs.Length; k++)
                {
                    if (a.TicksMs[k] >= startChartTimeMs - 5.0) { first = k; break; }
                }
                _arcNextTickIndex[a.GlobalIndex] = first;
            }
        }

        public JudgmentFrameResult Update(
            double chartTimeMs,
            double hostRealSec,
            double playbackRate,
            bool isAutoPlay,
            bool judgmentSuspended,
            IReadOnlyList<TouchContactSample> touches,
            double cameraHitboxScale = 1.0,
            double skyHeightScale = 1.0)
        {
            double safeRate = Math.Max(0.25, playbackRate);
            // Device offset scales with rate from its 1.00x baseline; all chart judgment windows stay in chart-time ms!
            double calibratedChartMs = chartTimeMs - JudgeOffsetBaseMs * safeRate;
            double safeCamScale = Math.Max(1.0, cameraHitboxScale);
            double safeSkyScale = Math.Max(1.0, skyHeightScale);

            double lifetimeSec = HitEffectLifetimeRealMs / 1000.0;
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                if ((hostRealSec - _activeEffects[i].SpawnRealSec) > lifetimeSec)
                    _activeEffects.RemoveAt(i);
            }

            var activeTouchIds = new HashSet<int>();
            var pressedLanes = new HashSet<int>();
            if (touches != null)
            {
                for (int i = 0; i < touches.Count; i++)
                {
                    activeTouchIds.Add(touches[i].TouchId);
                    if (touches[i].GroundLane.HasValue)
                        pressedLanes.Add(touches[i].GroundLane.Value);
                    if (touches[i].SecondaryGroundLane.HasValue)
                        pressedLanes.Add(touches[i].SecondaryGroundLane.Value);
                }
            }

            // Release any touches that ended since last frame (matching GameModel::onTouchesEnded 0x100739988)
            if (_previousActiveTouchIds.Count > 0)
            {
                foreach (int prevId in _previousActiveTouchIds)
                {
                    if (!activeTouchIds.Contains(prevId))
                    {
                        foreach (var kv in _colorStates)
                            kv.Value.ReleaseTouch(prevId, calibratedChartMs, _usedArcTouchIds, fromCrossUnlock: false);
                        _usedArcTouchIds.Remove(prevId);
                    }
                }
            }
            _previousActiveTouchIds.Clear();
            foreach (int id in activeTouchIds)
                _previousActiveTouchIds.Add(id);

            var sounds = new List<JudgedSoundTrigger>();
            var instantContacts = new List<InstantArcContactEvent>();

            if (!judgmentSuspended)
            {
                if (isAutoPlay)
                {
                    RunAutoPlayStep(chartTimeMs, hostRealSec, sounds, pressedLanes, instantContacts);
                }
                else
                {
                    RunManualTouchStep(
                        calibratedChartMs,
                        chartTimeMs,
                        hostRealSec,
                        safeCamScale,
                        safeSkyScale,
                        touches ?? Array.Empty<TouchContactSample>(),
                        sounds,
                        instantContacts);
                }
            }
            _previousChartTimeMs = chartTimeMs;

            var effectEvents = new List<HitEffectEvent>(_activeEffects.Count);
            for (int i = 0; i < _activeEffects.Count; i++)
                effectEvents.Add(_activeEffects[i].Event);

            return new JudgmentFrameResult(
                _stats,
                sounds,
                effectEvents,
                pressedLanes,
                new HashSet<int>(_consumedTaps),
                new HashSet<long>(_consumedArcTaps),
                new Dictionary<int, bool>(_holdActive),
                new Dictionary<int, ArcTrackingVisualState>(_arcVisualState),
                instantContacts);
        }

        private void RunAutoPlayStep(
            double chartTimeMs,
            double hostRealSec,
            List<JudgedSoundTrigger> sounds,
            HashSet<int> pressedLanes,
            List<InstantArcContactEvent> instantContacts)
        {
            for (int i = 0; i < _taps.Count; i++)
            {
                var t = _taps[i];
                if (_consumedTaps.Contains(t.GlobalIndex)) continue;
                if (t.Note.TimeMs <= chartTimeMs)
                {
                    _consumedTaps.Add(t.GlobalIndex);
                    RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: true);
                    sounds.Add(JudgedSoundTrigger.Tap);
                    SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, t.WorldX, 0.05, chartTimeMs, hostRealSec, isSky: false);
                }
                else
                {
                    break;
                }
            }

            for (int i = 0; i < _arcTaps.Count; i++)
            {
                var at = _arcTaps[i];
                if (_consumedArcTaps.Contains(at.Key)) continue;
                if (at.TimeMs <= chartTimeMs)
                {
                    _consumedArcTaps.Add(at.Key);
                    RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: true);
                    bool isSfx = at.CustomHitSound != null && at.CustomHitSound.EndsWith("_wav", StringComparison.OrdinalIgnoreCase);
                    sounds.Add(at.CustomHitSound != null ? JudgedSoundTrigger.Custom(at.CustomHitSound) : JudgedSoundTrigger.SkyTap);
                    SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, at.WorldX, at.WorldY, chartTimeMs, hostRealSec, isSky: true, isContinuousTick: false, isSfxArcTap: isSfx);
                }
                else
                {
                    break;
                }
            }

            for (int i = 0; i < _holds.Count; i++)
            {
                var h = _holds[i];
                if (!_holdAudioPlayed.Contains(h.GlobalIndex)
                    && chartTimeMs >= h.Note.StartTimeMs
                    && chartTimeMs <= h.Note.EndTimeMs)
                {
                    _holdAudioPlayed.Add(h.GlobalIndex);
                    sounds.Add(JudgedSoundTrigger.Tap);
                }

                bool activeNow = h.Note.StartTimeMs <= chartTimeMs && chartTimeMs <= h.Note.EndTimeMs;
                _holdActive[h.GlobalIndex] = activeNow;
                if (activeNow) pressedLanes.Add(h.Note.Lane);

                int idx = _holdNextTickIndex.TryGetValue(h.GlobalIndex, out int cur) ? cur : 0;
                while (idx < h.TicksMs.Length && h.TicksMs[idx] <= chartTimeMs)
                {
                    RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: false);
                    SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, h.WorldX, 0.05, chartTimeMs, hostRealSec, isSky: false, isContinuousTick: true);
                    idx++;
                }
                _holdNextTickIndex[h.GlobalIndex] = idx;
            }

            for (int i = 0; i < _arcs.Count; i++)
            {
                var a = _arcs[i];
                if (a.EffectiveIsVoid) continue;

                if (a.Note.IsZeroLength)
                {
                    bool crossedNow = chartTimeMs >= a.Note.StartTimeMs
                                      && (_previousChartTimeMs <= a.Note.StartTimeMs || chartTimeMs <= a.Note.StartTimeMs + 150.0);
                    if (!_arcAudioPlayed.Contains(a.GlobalIndex) && crossedNow)
                    {
                        _arcAudioPlayed.Add(a.GlobalIndex);
                        sounds.Add(JudgedSoundTrigger.SkyTap);
                    }
                    if (!_instantArcContacted.Contains(a.GlobalIndex) && crossedNow)
                    {
                        _instantArcContacted.Add(a.GlobalIndex);
                        instantContacts.Add(new InstantArcContactEvent(
                            a.Note.Color,
                            ChartWorldCoordinates.ArcXToWorld(a.Note.StartX),
                            ChartWorldCoordinates.ArcYToWorld(a.Note.StartY)));
                    }
                    continue;
                }

                if (!_arcAudioPlayed.Contains(a.GlobalIndex)
                    && chartTimeMs > a.Note.StartTimeMs
                    && chartTimeMs <= a.Note.EndTimeMs)
                {
                    _arcAudioPlayed.Add(a.GlobalIndex);
                    sounds.Add(JudgedSoundTrigger.SkyTap);
                }

                bool activeNow = a.Note.StartTimeMs <= chartTimeMs && chartTimeMs <= a.Note.EndTimeMs;
                _arcVisualState[a.GlobalIndex] = activeNow ? ArcTrackingVisualState.Active : ArcTrackingVisualState.Idle;

                int idx = _arcNextTickIndex.TryGetValue(a.GlobalIndex, out int cur) ? cur : 0;
                while (idx < a.TicksMs.Length && a.TicksMs[idx] <= chartTimeMs)
                {
                    var (ax, ay) = a.Note.PositionAt(a.TicksMs[idx]);
                    double wx = ChartWorldCoordinates.ArcXToWorld(ax);
                    double wy = ChartWorldCoordinates.ArcYToWorld(ay);
                    RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: false);
                    SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, wx, wy, chartTimeMs, hostRealSec, isSky: true, isContinuousTick: true);
                    idx++;
                }
                _arcNextTickIndex[a.GlobalIndex] = idx;
            }
        }

        private enum TouchBeganCandidateKind
        {
            None,
            Tap,
            ArcTap,
            Hold
        }

        private void RunManualTouchStep(
            double calibratedChartMs,
            double rawChartMs,
            double hostRealSec,
            double cameraHitboxScale,
            double skyHeightScale,
            IReadOnlyList<TouchContactSample> touches,
            List<JudgedSoundTrigger> sounds,
            List<InstantArcContactEvent> instantContacts)
        {
            double arcTapTolX = ArcTapToleranceWorldX * cameraHitboxScale;
            double arcTapTolYUp = ArcTapToleranceWorldYUp * cameraHitboxScale;
            double arcTapTolYDown = ArcTapToleranceWorldYDown * cameraHitboxScale;
            double arcTolX = ArcTrackToleranceWorldX * cameraHitboxScale;
            double arcTolY = ArcTrackToleranceWorldY * cameraHitboxScale;
            double skyClampMaxY = ArcSkyClampMaxY * skyHeightScale;

            // 1. BeginFrame on all LogicColor states + arc chain-end reset (0x1007a8840 & 0x1000d4644)
            foreach (var kv in _colorStates)
                kv.Value.BeginFrame(calibratedChartMs);

            var activeSolidArcIndices = new List<int>();
            for (int i = 0; i < _arcs.Count; i++)
            {
                var a = _arcs[i];
                if (a.EffectiveIsVoid) continue;

                if (!a.Note.IsZeroLength && calibratedChartMs > a.Note.EndTimeMs && !_arcChainEnded.Contains(a.GlobalIndex))
                {
                    _arcChainEnded.Add(a.GlobalIndex);
                    if (!a.HasSolidSuccessor)
                        GetOrCreateColorState(a.Note.Color).OnArcChainEnded();
                }

                if (!a.Note.IsZeroLength
                    && calibratedChartMs >= a.Note.StartTimeMs
                    && calibratedChartMs <= a.Note.EndTimeMs)
                {
                    activeSolidArcIndices.Add(i);
                }
            }

            // 2. Cross-Arc Unlock (exact GameModel 0x10073ae5c..0x10073afb4):
            // When two active solid arcs of different colors come within 2.00 world units (200 Arcaea units),
            // suspend color-locking on both colors for 500ms and unlock their fingers without lockout!
            for (int i = 0; i < activeSolidArcIndices.Count; i++)
            {
                var a = _arcs[activeSolidArcIndices[i]];
                if (a.Note.Color == 3) continue;
                var (axA, ayA) = a.Note.PositionAt(calibratedChartMs);
                double wxA = ChartWorldCoordinates.ArcXToWorld(axA);
                double wyA = ChartWorldCoordinates.ArcYToWorld(ayA);

                for (int j = i + 1; j < activeSolidArcIndices.Count; j++)
                {
                    var b = _arcs[activeSolidArcIndices[j]];
                    if (b.Note.Color == 3 || b.Note.Color == a.Note.Color) continue;
                    var (axB, ayB) = b.Note.PositionAt(calibratedChartMs);
                    double dx = wxA - ChartWorldCoordinates.ArcXToWorld(axB);
                    double dy = wyA - ChartWorldCoordinates.ArcYToWorld(ayB);
                    if (Math.Sqrt(dx * dx + dy * dy) < CrossArcUnlockDistanceWorld)
                    {
                        var colA = GetOrCreateColorState(a.Note.Color);
                        var colB = GetOrCreateColorState(b.Note.Color);

                        colA.ColorLockSuspended = true;
                        colA.ColorLockSuspendStartMs = calibratedChartMs;
                        if (colA.LockedTouchId != -1)
                            colA.ReleaseTouch(colA.LockedTouchId, calibratedChartMs, _usedArcTouchIds, fromCrossUnlock: true);

                        colB.ColorLockSuspended = true;
                        colB.ColorLockSuspendStartMs = calibratedChartMs;
                        if (colB.LockedTouchId != -1)
                            colB.ReleaseTouch(colB.LockedTouchId, calibratedChartMs, _usedArcTouchIds, fromCrossUnlock: true);
                    }
                }
            }

            // 3. Arbitrate new touch-down events across Ground Taps, Ground Holds & Sky ArcTaps (0x10073c910)
            for (int ti = 0; ti < touches.Count; ti++)
            {
                var touch = touches[ti];
                if (!touch.IsNewTouchDown) continue;

                TouchBeganCandidateKind bestKind = TouchBeganCandidateKind.None;
                long bestId = 0;
                int bestTimeMs = 0;
                double bestChartOffsetMs = 0;
                bool bestIsValidHit = false;
                double bestSpatialDist = double.MaxValue;
                double bestWx = 0;
                double bestWy = 0;
                string bestCustomHitSound = null;

                // 3a. Ground Taps on primary / secondary ground lane
                if (touch.GroundLane.HasValue || touch.SecondaryGroundLane.HasValue)
                {
                    for (int i = 0; i < _taps.Count; i++)
                    {
                        var t = _taps[i];
                        if (_consumedTaps.Contains(t.GlobalIndex)) continue;
                        double dtChart = calibratedChartMs - t.Note.TimeMs;
                        if (dtChart < -LostWindowMs) break;
                        if (dtChart <= FarWindowMs && Math.Abs(dtChart) <= LostWindowMs && touch.MatchesGroundLane(t.Note.Lane))
                        {
                            bool candValid = Math.Abs(dtChart) <= FarWindowMs;
                            double dist = Math.Abs(touch.SkyWorldX - t.WorldX) * 0.25;
                            if (bestKind == TouchBeganCandidateKind.None
                                || (candValid && !bestIsValidHit)
                                || (candValid == bestIsValidHit && t.Note.TimeMs < bestTimeMs))
                            {
                                bestKind = TouchBeganCandidateKind.Tap;
                                bestId = t.GlobalIndex;
                                bestTimeMs = t.Note.TimeMs;
                                bestChartOffsetMs = dtChart;
                                bestIsValidHit = candValid;
                                bestSpatialDist = dist;
                                bestWx = t.WorldX;
                                bestWy = 0.05;
                                bestCustomHitSound = null;
                            }
                            if (candValid) break;
                        }
                    }

                    // 3b. Ground Holds activation (0x10073cc28..0x10073cd74 & 0x10073cf1c)
                    for (int i = 0; i < _holds.Count; i++)
                    {
                        var h = _holds[i];
                        if (_holdActivated.Contains(h.GlobalIndex)) continue;
                        if (!touch.MatchesGroundLane(h.Note.Lane)) continue;
                        if (calibratedChartMs >= h.Note.StartTimeMs - HoldEarlyActivateWindowMs
                            && calibratedChartMs < h.Note.EndTimeMs)
                        {
                            bool candValid = true;
                            double dist = Math.Abs(touch.SkyWorldX - h.WorldX) * 0.25;
                            if (bestKind == TouchBeganCandidateKind.None
                                || !bestIsValidHit
                                || h.Note.StartTimeMs < bestTimeMs)
                            {
                                bestKind = TouchBeganCandidateKind.Hold;
                                bestId = h.GlobalIndex;
                                bestTimeMs = h.Note.StartTimeMs;
                                bestChartOffsetMs = 0.0;
                                bestIsValidHit = candValid;
                                bestSpatialDist = dist;
                                bestWx = h.WorldX;
                                bestWy = 0.05;
                                bestCustomHitSound = null;
                            }
                        }
                    }
                }

                // 3c. Sky ArcTaps (0x10073cc94..0x10073cd34 -> 0x10073d0fc with isArcTap=true, NO Y clamping)
                for (int i = 0; i < _arcTaps.Count; i++)
                {
                    var at = _arcTaps[i];
                    if (_consumedArcTaps.Contains(at.Key)) continue;
                    double dtChart = calibratedChartMs - at.TimeMs;
                    if (dtChart < -LostWindowMs) break;
                    if (dtChart <= FarWindowMs && Math.Abs(dtChart) <= LostWindowMs)
                    {
                        double dx = Math.Abs(touch.SkyWorldX - at.WorldX);
                        double dy = touch.SkyWorldY - at.WorldY;
                        if (dx <= arcTapTolX && dy <= arcTapTolYUp && dy >= -arcTapTolYDown)
                        {
                            bool candValid = Math.Abs(dtChart) <= FarWindowMs;
                            double dist = Math.Sqrt(dx * dx + dy * dy);
                            if (bestKind == TouchBeganCandidateKind.None
                                || (candValid && !bestIsValidHit)
                                || (candValid == bestIsValidHit
                                    && (at.TimeMs < bestTimeMs - 8
                                        || (Math.Abs(at.TimeMs - bestTimeMs) <= 8 && dist < bestSpatialDist))))
                            {
                                bestKind = TouchBeganCandidateKind.ArcTap;
                                bestId = at.Key;
                                bestTimeMs = at.TimeMs;
                                bestChartOffsetMs = dtChart;
                                bestIsValidHit = candValid;
                                bestSpatialDist = dist;
                                bestWx = at.WorldX;
                                bestWy = at.WorldY;
                                bestCustomHitSound = at.CustomHitSound;
                            }
                        }
                    }
                }

                if (bestKind == TouchBeganCandidateKind.Tap || bestKind == TouchBeganCandidateKind.ArcTap)
                {
                    var (grade, bias) = ClassifyTapOffset(bestChartOffsetMs);
                    bool isSky = bestKind == TouchBeganCandidateKind.ArcTap;
                    bool isSfxArcTap = false;
                    if (isSky)
                    {
                        _consumedArcTaps.Add(bestId);
                        if (grade != JudgmentGrade.Lost)
                        {
                            isSfxArcTap = bestCustomHitSound != null && bestCustomHitSound.EndsWith("_wav", StringComparison.OrdinalIgnoreCase);
                            sounds.Add(bestCustomHitSound != null ? JudgedSoundTrigger.Custom(bestCustomHitSound) : JudgedSoundTrigger.SkyTap);
                        }
                    }
                    else
                    {
                        _consumedTaps.Add((int)bestId);
                        if (grade != JudgmentGrade.Lost)
                        {
                            sounds.Add(JudgedSoundTrigger.Tap);
                        }
                    }
                    RecordHit(grade, bestChartOffsetMs, isTap: true);
                    SpawnEffect(grade, bias, bestWx, bestWy, rawChartMs, hostRealSec, isSky, isContinuousTick: false, isSfxArcTap: isSfxArcTap);
                }
                else if (bestKind == TouchBeganCandidateKind.Hold)
                {
                    int holdId = (int)bestId;
                    _holdActivated.Add(holdId);
                    if (!_holdAudioPlayed.Contains(holdId))
                    {
                        _holdAudioPlayed.Add(holdId);
                        sounds.Add(JudgedSoundTrigger.Tap);
                    }
                }
            }

            // 4. Expire overdue unhit Taps & ArcTaps -> Lost (> +100ms chart time, exact 0x10073ba68 & 0x10073bd00)
            for (int i = 0; i < _taps.Count; i++)
            {
                var t = _taps[i];
                if (_consumedTaps.Contains(t.GlobalIndex)) continue;
                if (calibratedChartMs - t.Note.TimeMs > FarWindowMs)
                {
                    _consumedTaps.Add(t.GlobalIndex);
                    RecordLost();
                    SpawnEffect(JudgmentGrade.Lost, TimingBias.Late, t.WorldX, 0.05, rawChartMs, hostRealSec, isSky: false);
                }
                else if (t.Note.TimeMs - calibratedChartMs > FarWindowMs)
                {
                    break;
                }
            }

            for (int i = 0; i < _arcTaps.Count; i++)
            {
                var at = _arcTaps[i];
                if (_consumedArcTaps.Contains(at.Key)) continue;
                if (calibratedChartMs - at.TimeMs > FarWindowMs)
                {
                    _consumedArcTaps.Add(at.Key);
                    RecordLost();
                    SpawnEffect(JudgmentGrade.Lost, TimingBias.Late, at.WorldX, at.WorldY, rawChartMs, hostRealSec, isSky: true);
                }
                else if (at.TimeMs - calibratedChartMs > FarWindowMs)
                {
                    break;
                }
            }

            // 5. Hold tracking & tick evaluation (0x10073c298, 0x10073c580, 0x10073c670)
            for (int i = 0; i < _holds.Count; i++)
            {
                var h = _holds[i];
                bool inSpan = calibratedChartMs >= h.Note.StartTimeMs && calibratedChartMs < h.Note.EndTimeMs;
                bool touchedOnLane = false;
                if (inSpan && _holdActivated.Contains(h.GlobalIndex))
                {
                    for (int ti = 0; ti < touches.Count; ti++)
                    {
                        if (touches[ti].MatchesGroundLane(h.Note.Lane))
                        {
                            touchedOnLane = true;
                            break;
                        }
                    }
                }

                bool currentlySpanning = h.Note.StartTimeMs <= rawChartMs && rawChartMs <= h.Note.EndTimeMs;
                _holdActive[h.GlobalIndex] = currentlySpanning && touchedOnLane;
                if (touchedOnLane && !_holdAudioPlayed.Contains(h.GlobalIndex))
                {
                    _holdAudioPlayed.Add(h.GlobalIndex);
                    sounds.Add(JudgedSoundTrigger.Tap);
                }

                int idx = _holdNextTickIndex.TryGetValue(h.GlobalIndex, out int cur) ? cur : 0;
                if (idx < h.TicksMs.Length)
                {
                    if (touchedOnLane)
                    {
                        double hitCutoff = calibratedChartMs + 0.5 * h.JudgeIntervalMs;
                        while (idx < h.TicksMs.Length && h.TicksMs[idx] <= hitCutoff)
                        {
                            RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: false);
                            SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, h.WorldX, 0.05, rawChartMs, hostRealSec, isSky: false, isContinuousTick: true);
                            idx++;
                        }
                    }
                    else
                    {
                        double headMissCutoff = calibratedChartMs - Math.Min(0.5 * h.JudgeIntervalMs, LongNoteMaxMissGraceMs);
                        double bodyMissCutoff = calibratedChartMs - Math.Min(2.0 * h.JudgeIntervalMs, LongNoteMaxMissGraceMs);
                        if (idx == 0 && h.TicksMs[0] <= headMissCutoff)
                        {
                            RecordLost();
                            idx++;
                        }
                        while (idx < h.TicksMs.Length && h.TicksMs[idx] <= bodyMissCutoff)
                        {
                            RecordLost();
                            idx++;
                        }
                    }
                    _holdNextTickIndex[h.GlobalIndex] = idx;
                }
            }

            // 6. Arc touch evaluation, LogicColor finger locking, red-arc detection & tick scoring
            //    (0x10073b0ac, 0x10073c0dc, 0x1000d4170, 0x1007a88b4, 0x10073c580, 0x10073c670)
            for (int i = 0; i < _arcs.Count; i++)
            {
                var a = _arcs[i];
                if (a.EffectiveIsVoid) continue;

                // 6a. Zero-length slam arcs (head audio & instant vortex pulse)
                if (a.Note.IsZeroLength)
                {
                    if (!_arcAudioPlayed.Contains(a.GlobalIndex)
                        && calibratedChartMs >= a.Note.StartTimeMs - ArcTouchBeganEarlyWindowMs
                        && calibratedChartMs <= a.Note.StartTimeMs + ArcTouchBeganEarlyWindowMs)
                    {
                        double swx = ChartWorldCoordinates.ArcXToWorld(a.Note.StartX);
                        double swy = ChartWorldCoordinates.ArcYToWorld(a.Note.StartY);
                        for (int ti = 0; ti < touches.Count; ti++)
                        {
                            var touch = touches[ti];
                            if (!touch.IsNewTouchDown && calibratedChartMs < a.Note.StartTimeMs) continue;
                            double clampedY = Math.Max(ArcSkyClampMinY, Math.Min(skyClampMaxY, touch.SkyWorldY));
                            if (Math.Abs(touch.SkyWorldX - swx) <= arcTolX && Math.Abs(clampedY - swy) <= arcTolY)
                            {
                                _arcAudioPlayed.Add(a.GlobalIndex);
                                sounds.Add(JudgedSoundTrigger.SkyTap);
                                instantContacts.Add(new InstantArcContactEvent(a.Note.Color, swx, swy));
                                break;
                            }
                        }
                    }
                    continue;
                }

                bool inActiveSpan = calibratedChartMs >= a.Note.StartTimeMs && calibratedChartMs <= a.Note.EndTimeMs;
                bool inEarlyTouchSpan = calibratedChartMs >= a.Note.StartTimeMs - ArcTouchBeganEarlyWindowMs && calibratedChartMs < a.Note.StartTimeMs;

                if (!inActiveSpan && !inEarlyTouchSpan)
                {
                    // Still allow overdue ticks after EndTimeMs to expire as Lost!
                    int tailIdx = _arcNextTickIndex.TryGetValue(a.GlobalIndex, out int tcur) ? tcur : 0;
                    if (tailIdx < a.TicksMs.Length && calibratedChartMs > a.Note.EndTimeMs)
                    {
                        double headMissCutoff = calibratedChartMs - Math.Min(0.5 * a.JudgeIntervalMs, LongNoteMaxMissGraceMs);
                        double bodyMissCutoff = calibratedChartMs - Math.Min(2.0 * a.JudgeIntervalMs, LongNoteMaxMissGraceMs);
                        if (tailIdx == 0 && a.RenderHead && a.TicksMs[0] <= headMissCutoff)
                        {
                            RecordLost();
                            tailIdx++;
                        }
                        while (tailIdx < a.TicksMs.Length && a.TicksMs[tailIdx] <= bodyMissCutoff)
                        {
                            RecordLost();
                            tailIdx++;
                        }
                        _arcNextTickIndex[a.GlobalIndex] = tailIdx;
                    }
                    _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.Idle;
                    continue;
                }

                double evalTime = Math.Max(a.Note.StartTimeMs, Math.Min(a.Note.EndTimeMs, calibratedChartMs));
                var (ax, ay) = a.Note.PositionAt(evalTime);
                double wx = ChartWorldCoordinates.ArcXToWorld(ax);
                double wy = ChartWorldCoordinates.ArcYToWorld(ay);

                var colorState = GetOrCreateColorState(a.Note.Color);

                // Collect spatially intersecting touches (with Arcaea's [1.0, 5.5*skyScale] Y clamp!)
                // Check valid/locked/free touches before conflicting touches so touch ordering never causes false red flicker.
                bool heldThisFrame = false;
                bool anyIntersectingTouch = false;
                int firstConflictingTouchId = -1;

                for (int ti = 0; ti < touches.Count; ti++)
                {
                    var touch = touches[ti];
                    if (inEarlyTouchSpan && !touch.IsNewTouchDown) continue;

                    double clampedY = Math.Max(ArcSkyClampMinY, Math.Min(skyClampMaxY, touch.SkyWorldY));
                    if (Math.Abs(touch.SkyWorldX - wx) <= arcTolX && Math.Abs(clampedY - wy) <= arcTolY)
                    {
                        anyIntersectingTouch = true;
                        bool canSucceed = colorState.ColorId == 3
                            || colorState.LockedTouchId == touch.TouchId
                            || colorState.ColorLockSuspended
                            || (colorState.LockedTouchId == -1 && !_usedArcTouchIds.Contains(touch.TouchId));

                        if (canSucceed)
                        {
                            if (colorState.TryLockTouch(touch.TouchId, calibratedChartMs, a.JudgeIntervalMs, _usedArcTouchIds))
                            {
                                heldThisFrame = true;
                                break;
                            }
                        }
                        else if (firstConflictingTouchId == -1)
                        {
                            firstConflictingTouchId = touch.TouchId;
                        }
                    }
                }

                if (!heldThisFrame && anyIntersectingTouch && firstConflictingTouchId != -1)
                {
                    // Trigger LogicColor red-arc conflict / lockout state
                    colorState.TryLockTouch(firstConflictingTouchId, calibratedChartMs, a.JudgeIntervalMs, _usedArcTouchIds);
                }

                if (colorState.RedRemainingMs >= 0.0)
                    _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.RedConflict;
                else if (heldThisFrame && inActiveSpan)
                    _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.Active;
                else
                    _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.Idle;

                if (heldThisFrame && !_arcAudioPlayed.Contains(a.GlobalIndex))
                {
                    _arcAudioPlayed.Add(a.GlobalIndex);
                    sounds.Add(JudgedSoundTrigger.SkyTap);
                }

                if (inActiveSpan)
                {
                    int idx = _arcNextTickIndex.TryGetValue(a.GlobalIndex, out int cur) ? cur : 0;
                    if (idx < a.TicksMs.Length)
                    {
                        if (heldThisFrame)
                        {
                            double hitCutoff = calibratedChartMs + 0.5 * a.JudgeIntervalMs;
                            while (idx < a.TicksMs.Length && a.TicksMs[idx] <= hitCutoff)
                            {
                                RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: false);
                                SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, wx, wy, rawChartMs, hostRealSec, isSky: true, isContinuousTick: true);
                                idx++;
                            }
                        }
                        else
                        {
                            double headMissCutoff = calibratedChartMs - Math.Min(0.5 * a.JudgeIntervalMs, LongNoteMaxMissGraceMs);
                            double bodyMissCutoff = calibratedChartMs - Math.Min(2.0 * a.JudgeIntervalMs, LongNoteMaxMissGraceMs);
                            if (idx == 0 && a.RenderHead && a.TicksMs[0] <= headMissCutoff)
                            {
                                RecordLost();
                                idx++;
                            }
                            while (idx < a.TicksMs.Length && a.TicksMs[idx] <= bodyMissCutoff)
                            {
                                RecordLost();
                                idx++;
                            }
                        }
                        _arcNextTickIndex[a.GlobalIndex] = idx;
                    }
                }
            }
        }

        private static (JudgmentGrade grade, TimingBias bias) ClassifyTapOffset(double chartOffsetMs)
        {
            double absMs = Math.Abs(chartOffsetMs);
            TimingBias bias = absMs < 1.0 ? TimingBias.Exact : (chartOffsetMs < 0.0 ? TimingBias.Early : TimingBias.Late);
            if (absMs <= ShinyPureWindowMs) return (JudgmentGrade.ShinyPure, bias);
            if (absMs <= PureWindowMs) return (JudgmentGrade.Pure, bias);
            if (absMs <= FarWindowMs) return (JudgmentGrade.Far, bias);
            return (JudgmentGrade.Lost, bias);
        }

        private void RecordHit(JudgmentGrade grade, double offsetMs, bool isTap)
        {
            switch (grade)
            {
                case JudgmentGrade.ShinyPure:
                    _stats.ShinyPureCount++;
                    _stats.PureCount++;
                    _stats.Combo++;
                    break;
                case JudgmentGrade.Pure:
                    _stats.PureCount++;
                    if (offsetMs < 0.0) _stats.PureEarlyCount++;
                    else _stats.PureLateCount++;
                    _stats.Combo++;
                    break;
                case JudgmentGrade.Far:
                    if (offsetMs < 0.0) _stats.FarEarlyCount++;
                    else _stats.FarLateCount++;
                    _stats.Combo++;
                    break;
                case JudgmentGrade.Lost:
                    RecordLost();
                    return;
            }

            if (_stats.Combo > _stats.MaxCombo)
                _stats.MaxCombo = _stats.Combo;

            if (isTap)
            {
                _stats.TapSampleCount++;
                _stats.CumulativeTapOffsetRealMs += offsetMs;
            }
        }

        private void RecordLost()
        {
            _stats.LostCount++;
            _stats.Combo = 0;
        }

        private void SpawnEffect(
            JudgmentGrade grade,
            TimingBias bias,
            double wx,
            double wy,
            double chartMs,
            double realSec,
            bool isSky,
            bool isContinuousTick = false,
            bool isSfxArcTap = false)
        {
            _activeEffects.Add(new ActiveEffectRecord(
                new HitEffectEvent(grade, bias, wx, wy, chartMs, isSky, isContinuousTick, isSfxArcTap),
                realSec));
        }

        /// <summary>
        /// Exact LogicLongNoteBase interval formula (Arc-mobile 0x10087906c):
        /// interval = 60000 / abs(bpm) / (abs(bpm) >= 255 ? 1 : 2) / TimingPointDensityFactor.
        /// </summary>
        private static double ComputeJudgeIntervalMs(int startMs, int groupId, ChartTimingEngine timingEngine, double densityFactor)
        {
            double bpm = Math.Abs(timingEngine.BpmAt(startMs, groupId));
            if (bpm <= 1e-6) return 250.0;
            return 60000.0 / bpm / (bpm >= 255.0 ? 1.0 : 2.0) / Math.Max(0.01, densityFactor);
        }

        /// <summary>
        /// Exact LogicLongNoteBase::calculateJudgeTimings formula (Arc-mobile 0x1008790d8):
        /// Hold uses firstIndex = 1; Solid Arc uses firstIndex = RenderHead ? 1 : 0.
        /// </summary>
        private static int[] GenerateLongNoteTicks(
            int startMs,
            int endMs,
            double interval,
            int firstIndex,
            bool isArc)
        {
            if (endMs <= startMs) return Array.Empty<int>();
            if (double.IsNaN(interval) || interval <= 0.0)
                return isArc ? new[] { startMs } : new[] { (int)(startMs + ((long)endMs - startMs) * 0.5) };

            double total = Math.Floor(((long)endMs - startMs) / interval);
            if (firstIndex >= total)
                return new[] { (int)(startMs + ((long)endMs - startMs) * 0.5) };

            int maxTicks = Math.Min((int)total, 8192);
            var ticks = new List<int>(Math.Max(1, maxTicks - firstIndex));
            for (int n = firstIndex; n < maxTicks; n++)
            {
                int t = (int)(startMs + n * interval);
                if (t < endMs) ticks.Add(t);
            }
            if (ticks.Count == 0)
                ticks.Add((int)(startMs + ((long)endMs - startMs) * 0.5));
            return ticks.ToArray();
        }
    }
}
