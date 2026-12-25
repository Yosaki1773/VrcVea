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
        /// <summary>Projected ground lane (0..5) if touch ray intersects near the ground track.</summary>
        public int? GroundLane { get; }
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
            bool isNewTouchDown)
        {
            TouchId = touchId;
            GroundLane = groundLane;
            SkyWorldX = skyWorldX;
            SkyWorldY = skyWorldY;
            IsNewTouchDown = isNewTouchDown;
        }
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
    /// Multi-touch and AutoPlay judgment engine unified with Affdata.Core's 1/100 world coordinates:
    /// - Real wall-clock windows (±25ms Shiny Pure, ±50ms Pure, ±100ms Far, >100ms Lost)
    /// - Continuous Hold/Arc ticks are strictly silent (never emit tap/arc click audio)
    /// - Ground Tap + Sky ArcTap arbitration, multi-finger color locking, Red-Arc collision, 105ms grace window
    /// </summary>
    public sealed class JudgmentEngine
    {
        public const double ShinyPureWindowMs = 25.0;
        public const double PureWindowMs = 50.0;
        public const double FarWindowMs = 100.0;
        public const double HoldArcGraceRealMs = 105.0;
        public const double HitEffectLifetimeRealMs = 340.0;

        // Spatial hit tolerances in Affdata.Core 1/100 world units (LaneWidth = 4.25, ArcY0 = 1.0, ArcY1 = 5.5)
        public const double ArcTapToleranceWorldX = 3.30;
        public const double ArcTapToleranceWorldY = 2.50;
        public const double ArcTrackToleranceWorldX = 3.75;
        public const double ArcTrackToleranceWorldY = 2.80;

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
            public readonly int[] TicksMs;

            public IndexedHold(int globalIndex, HoldNote note, double worldX, int[] ticksMs)
            {
                GlobalIndex = globalIndex;
                Note = note;
                WorldX = worldX;
                TicksMs = ticksMs;
            }
        }

        private readonly struct IndexedArc
        {
            public readonly int GlobalIndex;
            public readonly ArcNote Note;
            public readonly bool EffectiveIsVoid;
            public readonly int[] TicksMs;

            public IndexedArc(int globalIndex, ArcNote note, bool effectiveIsVoid, int[] ticksMs)
            {
                GlobalIndex = globalIndex;
                Note = note;
                EffectiveIsVoid = effectiveIsVoid;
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
        private readonly HashSet<int> _holdAudioPlayed = new HashSet<int>();
        private readonly HashSet<int> _arcAudioPlayed = new HashSet<int>();
        private readonly HashSet<int> _instantArcContacted = new HashSet<int>();
        private readonly Dictionary<int, int> _holdNextTickIndex = new Dictionary<int, int>();
        private readonly Dictionary<int, double> _holdLastHeldRealSec = new Dictionary<int, double>();
        private readonly Dictionary<int, bool> _holdActive = new Dictionary<int, bool>();

        private readonly Dictionary<int, int> _arcNextTickIndex = new Dictionary<int, int>();
        private readonly Dictionary<int, double> _arcLastHeldRealSec = new Dictionary<int, double>();
        private readonly Dictionary<int, double> _arcRedConflictUntilRealSec = new Dictionary<int, double>();
        private readonly Dictionary<int, ArcTrackingVisualState> _arcVisualState = new Dictionary<int, ArcTrackingVisualState>();
        private readonly Dictionary<int, int> _fingerColorLock = new Dictionary<int, int>();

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
                    int[] ticks = GenerateLongNoteTicks(h.StartTimeMs, h.EndTimeMs, group.Id, engine, density, firstIndex: 1, isArc: false);
                    _holds.Add(new IndexedHold(holdIdx++, h, ChartWorldCoordinates.LaneToWorldX(h.Lane), ticks));
                    totalObjects += ticks.Length;
                }

                // Collect raw arcs for this judgable group first to evaluate connected heads (matching ArcArcManager)
                var groupArcs = group.Arcs;
                for (int i = 0; i < groupArcs.Count; i++)
                {
                    var a = groupArcs[i];
                    bool effectiveIsVoid = a.IsVoid || a.ArcTaps.Count > 0;
                    bool renderHead = true;
                    if (!effectiveIsVoid)
                    {
                        for (int j = 0; j < groupArcs.Count; j++)
                        {
                            if (i == j) continue;
                            var prev = groupArcs[j];
                            bool prevVoid = prev.IsVoid || prev.ArcTaps.Count > 0;
                            if (prevVoid) continue;
                            if (Math.Abs((long)prev.EndTimeMs - a.StartTimeMs) <= 9
                                && Math.Abs(prev.EndX - a.StartX) < 0.1
                                && Math.Abs(prev.EndY - a.StartY) < 0.00001)
                            {
                                renderHead = false;
                                break;
                            }
                        }
                    }

                    int[] ticks = (!effectiveIsVoid && !a.IsZeroLength)
                        ? GenerateLongNoteTicks(a.StartTimeMs, a.EndTimeMs, group.Id, engine, density, firstIndex: renderHead ? 1 : 0, isArc: true)
                        : Array.Empty<int>();
                    _arcs.Add(new IndexedArc(arcIdx, a, effectiveIsVoid, ticks));
                    totalObjects += ticks.Length;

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

        public void Reset(double startChartTimeMs)
        {
            int total = _stats.TotalObjects;
            _stats = new JudgmentStats(total);
            _consumedTaps.Clear();
            _consumedArcTaps.Clear();
            _holdAudioPlayed.Clear();
            _arcAudioPlayed.Clear();
            _instantArcContacted.Clear();
            _holdNextTickIndex.Clear();
            _holdLastHeldRealSec.Clear();
            _holdActive.Clear();
            _arcNextTickIndex.Clear();
            _arcLastHeldRealSec.Clear();
            _arcRedConflictUntilRealSec.Clear();
            _arcVisualState.Clear();
            _fingerColorLock.Clear();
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
            IReadOnlyList<TouchContactSample> touches)
        {
            double safeRate = Math.Max(0.25, playbackRate);
            double calibratedChartMs = chartTimeMs - JudgeOffsetBaseMs * safeRate;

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
                }
            }

            if (_fingerColorLock.Count > 0)
            {
                var staleIds = new List<int>();
                foreach (var kv in _fingerColorLock)
                    if (!activeTouchIds.Contains(kv.Key)) staleIds.Add(kv.Key);
                for (int i = 0; i < staleIds.Count; i++)
                    _fingerColorLock.Remove(staleIds[i]);
            }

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
                    RunManualTouchStep(calibratedChartMs, chartTimeMs, hostRealSec, safeRate, touches ?? Array.Empty<TouchContactSample>(), sounds, instantContacts);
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
                // Exact AffdataEdit ArcHoldNoteManager.JudgeHoldNotes: play TapSound once when Hold head is crossed!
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
                    // Continuous Hold ticks are silent (head already triggered TapSound)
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

                // Exact AffdataEdit ArcArcManager.JudgeArcs: zero-length slam arcs emit ArcSound AND pulse particle_arc!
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

                // Exact AffdataEdit ArcArcManager.JudgeArcs: play ArcSound once when solid Arc head is crossed!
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
                    // Continuous Arc ticks are silent (arc head already triggered ArcSound)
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

        private void RunManualTouchStep(
            double calibratedChartMs,
            double rawChartMs,
            double hostRealSec,
            double playbackRate,
            IReadOnlyList<TouchContactSample> touches,
            List<JudgedSoundTrigger> sounds,
            List<InstantArcContactEvent> instantContacts)
        {
            double farChartWindow = FarWindowMs * playbackRate;

            // 1. Arbitrate new touch-down events across Ground Taps & Sky ArcTaps
            for (int ti = 0; ti < touches.Count; ti++)
            {
                var touch = touches[ti];
                if (!touch.IsNewTouchDown) continue;

                bool hasBest = false;
                bool bestIsSky = false;
                long bestId = 0;
                int bestTimeMs = 0;
                double bestRealOffsetMs = 0;
                double bestSpatialDist = 0;
                double bestWx = 0;
                double bestWy = 0;
                string bestCustomHitSound = null;

                if (touch.GroundLane.HasValue)
                {
                    int lane = touch.GroundLane.Value;
                    for (int i = 0; i < _taps.Count; i++)
                    {
                        var t = _taps[i];
                        if (_consumedTaps.Contains(t.GlobalIndex)) continue;
                        double dtChart = calibratedChartMs - t.Note.TimeMs;
                        if (dtChart < -farChartWindow) break;
                        if (Math.Abs(dtChart) <= farChartWindow && t.Note.Lane == lane)
                        {
                            double realOff = dtChart / playbackRate;
                            double dist = Math.Abs(touch.SkyWorldX - t.WorldX) * 0.25;
                            if (!hasBest || t.Note.TimeMs < bestTimeMs)
                            {
                                hasBest = true;
                                bestIsSky = false;
                                bestId = t.GlobalIndex;
                                bestTimeMs = t.Note.TimeMs;
                                bestRealOffsetMs = realOff;
                                bestSpatialDist = dist;
                                bestWx = t.WorldX;
                                bestWy = 0.05;
                                bestCustomHitSound = null;
                            }
                            break;
                        }
                    }
                }

                for (int i = 0; i < _arcTaps.Count; i++)
                {
                    var at = _arcTaps[i];
                    if (_consumedArcTaps.Contains(at.Key)) continue;
                    double dtChart = calibratedChartMs - at.TimeMs;
                    if (dtChart < -farChartWindow) break;
                    if (Math.Abs(dtChart) <= farChartWindow)
                    {
                        double dx = Math.Abs(touch.SkyWorldX - at.WorldX);
                        double dy = Math.Abs(touch.SkyWorldY - at.WorldY);
                        if (dx <= ArcTapToleranceWorldX && dy <= ArcTapToleranceWorldY)
                        {
                            double realOff = dtChart / playbackRate;
                            double dist = Math.Sqrt(dx * dx + dy * dy);
                            if (!hasBest
                                || at.TimeMs < bestTimeMs - 8
                                || (Math.Abs(at.TimeMs - bestTimeMs) <= 8 && dist < bestSpatialDist))
                            {
                                hasBest = true;
                                bestIsSky = true;
                                bestId = at.Key;
                                bestTimeMs = at.TimeMs;
                                bestRealOffsetMs = realOff;
                                bestSpatialDist = dist;
                                bestWx = at.WorldX;
                                bestWy = at.WorldY;
                                bestCustomHitSound = at.CustomHitSound;
                            }
                        }
                    }
                }

                if (hasBest)
                {
                    var (grade, bias) = ClassifyTapOffset(bestRealOffsetMs);
                    bool isSfxArcTap = false;
                    if (bestIsSky)
                    {
                        _consumedArcTaps.Add(bestId);
                        isSfxArcTap = bestCustomHitSound != null && bestCustomHitSound.EndsWith("_wav", StringComparison.OrdinalIgnoreCase);
                        sounds.Add(bestCustomHitSound != null ? JudgedSoundTrigger.Custom(bestCustomHitSound) : JudgedSoundTrigger.SkyTap);
                    }
                    else
                    {
                        _consumedTaps.Add((int)bestId);
                        sounds.Add(JudgedSoundTrigger.Tap);
                    }
                    RecordHit(grade, bestRealOffsetMs, isTap: true);
                    SpawnEffect(grade, bias, bestWx, bestWy, rawChartMs, hostRealSec, bestIsSky, isContinuousTick: false, isSfxArcTap: isSfxArcTap);
                }
            }

            // 2. Expire overdue unhit Taps & ArcTaps -> Lost
            for (int i = 0; i < _taps.Count; i++)
            {
                var t = _taps[i];
                if (_consumedTaps.Contains(t.GlobalIndex)) continue;
                if (calibratedChartMs - t.Note.TimeMs > farChartWindow)
                {
                    _consumedTaps.Add(t.GlobalIndex);
                    RecordLost();
                    SpawnEffect(JudgmentGrade.Lost, TimingBias.Late, t.WorldX, 0.05, rawChartMs, hostRealSec, isSky: false);
                }
                else if (t.Note.TimeMs - calibratedChartMs > farChartWindow)
                {
                    break;
                }
            }

            for (int i = 0; i < _arcTaps.Count; i++)
            {
                var at = _arcTaps[i];
                if (_consumedArcTaps.Contains(at.Key)) continue;
                if (calibratedChartMs - at.TimeMs > farChartWindow)
                {
                    _consumedArcTaps.Add(at.Key);
                    RecordLost();
                    SpawnEffect(JudgmentGrade.Lost, TimingBias.Late, at.WorldX, at.WorldY, rawChartMs, hostRealSec, isSky: true);
                }
                else if (at.TimeMs - calibratedChartMs > farChartWindow)
                {
                    break;
                }
            }

            // 3. Hold tracking with 105ms wall-clock grace window
            double graceSec = HoldArcGraceRealMs / 1000.0;
            for (int i = 0; i < _holds.Count; i++)
            {
                var h = _holds[i];
                bool inWindow = calibratedChartMs >= h.Note.StartTimeMs - farChartWindow
                                && calibratedChartMs <= h.Note.EndTimeMs + farChartWindow;
                if (inWindow)
                {
                    for (int ti = 0; ti < touches.Count; ti++)
                    {
                        if (touches[ti].GroundLane == h.Note.Lane)
                        {
                            _holdLastHeldRealSec[h.GlobalIndex] = hostRealSec;
                            break;
                        }
                    }
                }

                double lastHeld = _holdLastHeldRealSec.TryGetValue(h.GlobalIndex, out double lh) ? lh : double.NegativeInfinity;
                bool isHeld = (hostRealSec - lastHeld) <= graceSec;
                bool currentlySpanning = h.Note.StartTimeMs <= rawChartMs && rawChartMs <= h.Note.EndTimeMs;
                _holdActive[h.GlobalIndex] = currentlySpanning && isHeld;
                if (isHeld && !_holdAudioPlayed.Contains(h.GlobalIndex) && calibratedChartMs >= h.Note.StartTimeMs - farChartWindow)
                {
                    _holdAudioPlayed.Add(h.GlobalIndex);
                    sounds.Add(JudgedSoundTrigger.Tap);
                }

                int idx = _holdNextTickIndex.TryGetValue(h.GlobalIndex, out int cur) ? cur : 0;
                while (idx < h.TicksMs.Length)
                {
                    double tickMs = h.TicksMs[idx];
                    if (isHeld && calibratedChartMs >= tickMs)
                    {
                        RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: false);
                        SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, h.WorldX, 0.05, rawChartMs, hostRealSec, isSky: false, isContinuousTick: true);
                        idx++;
                    }
                    else if (!isHeld && calibratedChartMs - tickMs > farChartWindow)
                    {
                        RecordLost();
                        idx++;
                    }
                    else
                    {
                        break;
                    }
                }
                _holdNextTickIndex[h.GlobalIndex] = idx;
            }

            // 4. Arc multi-finger color binding, Red-Arc collision detection & 105ms grace window
            var activeArcIndices = new List<int>();
            for (int i = 0; i < _arcs.Count; i++)
            {
                var a = _arcs[i];
                if (a.EffectiveIsVoid) continue;
                if (a.Note.IsZeroLength)
                {
                    if (!_arcAudioPlayed.Contains(a.GlobalIndex)
                        && Math.Abs(calibratedChartMs - a.Note.StartTimeMs) <= farChartWindow)
                    {
                        double swx = ChartWorldCoordinates.ArcXToWorld(a.Note.StartX);
                        double swy = ChartWorldCoordinates.ArcYToWorld(a.Note.StartY);
                        for (int ti = 0; ti < touches.Count; ti++)
                        {
                            if (Math.Abs(touches[ti].SkyWorldX - swx) <= ArcTrackToleranceWorldX
                                && Math.Abs(touches[ti].SkyWorldY - swy) <= ArcTrackToleranceWorldY)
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
                if (calibratedChartMs >= a.Note.StartTimeMs - 60.0 && calibratedChartMs <= a.Note.EndTimeMs + 60.0)
                    activeArcIndices.Add(i);
                else
                    _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.Idle;
            }

            for (int ai = 0; ai < activeArcIndices.Count; ai++)
            {
                var a = _arcs[activeArcIndices[ai]];
                var (ax, ay) = a.Note.PositionAt(calibratedChartMs);
                double wx = ChartWorldCoordinates.ArcXToWorld(ax);
                double wy = ChartWorldCoordinates.ArcYToWorld(ay);

                bool hasValidFinger = false;
                bool triggeredConflict = false;

                for (int ti = 0; ti < touches.Count; ti++)
                {
                    var touch = touches[ti];
                    if (Math.Abs(touch.SkyWorldX - wx) <= ArcTrackToleranceWorldX
                        && Math.Abs(touch.SkyWorldY - wy) <= ArcTrackToleranceWorldY)
                    {
                        if (_fingerColorLock.TryGetValue(touch.TouchId, out int lockedColor) && lockedColor != a.Note.Color)
                        {
                            triggeredConflict = true;
                        }
                        else
                        {
                            _fingerColorLock[touch.TouchId] = a.Note.Color;
                            hasValidFinger = true;
                        }
                    }
                }

                if (triggeredConflict && !hasValidFinger)
                {
                    _arcRedConflictUntilRealSec[a.GlobalIndex] = hostRealSec + 0.22;
                    _arcLastHeldRealSec[a.GlobalIndex] = double.NegativeInfinity;
                }
                else if (hasValidFinger)
                {
                    _arcLastHeldRealSec[a.GlobalIndex] = hostRealSec;
                }

                double conflictUntil = _arcRedConflictUntilRealSec.TryGetValue(a.GlobalIndex, out double cu) ? cu : double.NegativeInfinity;
                bool inConflict = hostRealSec < conflictUntil;
                double lastHeld = _arcLastHeldRealSec.TryGetValue(a.GlobalIndex, out double lh) ? lh : double.NegativeInfinity;
                bool isHeldWithGrace = !inConflict && ((hostRealSec - lastHeld) <= graceSec);

                if (inConflict) _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.RedConflict;
                else if (isHeldWithGrace) _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.Active;
                else _arcVisualState[a.GlobalIndex] = ArcTrackingVisualState.Idle;

                if (isHeldWithGrace && !_arcAudioPlayed.Contains(a.GlobalIndex) && calibratedChartMs >= a.Note.StartTimeMs - 60.0)
                {
                    _arcAudioPlayed.Add(a.GlobalIndex);
                    sounds.Add(JudgedSoundTrigger.SkyTap);
                }

                int idx = _arcNextTickIndex.TryGetValue(a.GlobalIndex, out int cur) ? cur : 0;
                while (idx < a.TicksMs.Length)
                {
                    double tickMs = a.TicksMs[idx];
                    if (isHeldWithGrace && calibratedChartMs >= tickMs)
                    {
                        RecordHit(JudgmentGrade.ShinyPure, 0.0, isTap: false);
                        SpawnEffect(JudgmentGrade.ShinyPure, TimingBias.Exact, wx, wy, rawChartMs, hostRealSec, isSky: true, isContinuousTick: true);
                        idx++;
                    }
                    else if (!isHeldWithGrace && calibratedChartMs - tickMs > farChartWindow)
                    {
                        RecordLost();
                        idx++;
                    }
                    else
                    {
                        break;
                    }
                }
                _arcNextTickIndex[a.GlobalIndex] = idx;
            }
        }

        private static (JudgmentGrade grade, TimingBias bias) ClassifyTapOffset(double realOffsetMs)
        {
            double absMs = Math.Abs(realOffsetMs);
            TimingBias bias = absMs < 1.0 ? TimingBias.Exact : (realOffsetMs < 0.0 ? TimingBias.Early : TimingBias.Late);
            if (absMs <= ShinyPureWindowMs) return (JudgmentGrade.ShinyPure, bias);
            if (absMs <= PureWindowMs) return (JudgmentGrade.Pure, bias);
            return (JudgmentGrade.Far, bias);
        }

        private void RecordHit(JudgmentGrade grade, double realOffsetMs, bool isTap)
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
                    if (realOffsetMs < 0.0) _stats.PureEarlyCount++;
                    else _stats.PureLateCount++;
                    _stats.Combo++;
                    break;
                case JudgmentGrade.Far:
                    if (realOffsetMs < 0.0) _stats.FarEarlyCount++;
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
                _stats.CumulativeTapOffsetRealMs += realOffsetMs;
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
        /// Exact AffdataEdit ArcHold/ArcArc.CalculateJudgeTimings formula:
        /// interval = 60000 / bpm / (bpm >= 255 ? 1 : 2) / TimingPointDensityFactor;
        /// Hold uses firstIndex = 1; Solid Arc uses firstIndex = RenderHead ? 1 : 0.
        /// </summary>
        private static int[] GenerateLongNoteTicks(
            int startMs,
            int endMs,
            int groupId,
            ChartTimingEngine timingEngine,
            double densityFactor,
            int firstIndex,
            bool isArc)
        {
            if (endMs <= startMs) return Array.Empty<int>();
            double bpm = Math.Abs(timingEngine.BpmAt(startMs, groupId));
            if (bpm <= 1e-6)
                return isArc ? new[] { startMs } : new[] { (int)(startMs + ((long)endMs - startMs) * 0.5) };

            double interval = 60000.0 / bpm / (bpm >= 255.0 ? 1.0 : 2.0) / Math.Max(0.01, densityFactor);
            double total = Math.Floor(((long)endMs - startMs) / interval);
            if (firstIndex >= total || double.IsNaN(interval) || interval <= 0.0)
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
