using System;
using System.Collections.Generic;

namespace ArcPractice.Chart
{
    public struct CameraTransformState : IEquatable<CameraTransformState>
    {
        public double MoveX;
        public double MoveY;
        public double MoveZ;
        public double RotX;
        public double RotY;
        public double RotZ;
        /// <summary>True when camera is in reset/default mode (allowing Arc auto-tilt, matching AffdataEdit CameraTimeline).</summary>
        public bool IsReset;

        public static readonly CameraTransformState Zero = new CameraTransformState(0, 0, 0, 0, 0, 0, isReset: true);

        public CameraTransformState(
            double moveX, double moveY, double moveZ,
            double rotX, double rotY, double rotZ,
            bool isReset = true)
        {
            MoveX = moveX;
            MoveY = moveY;
            MoveZ = moveZ;
            RotX = rotX;
            RotY = rotY;
            RotZ = rotZ;
            IsReset = isReset;
        }

        public bool Equals(CameraTransformState other)
            => MoveX.Equals(other.MoveX) && MoveY.Equals(other.MoveY) && MoveZ.Equals(other.MoveZ)
               && RotX.Equals(other.RotX) && RotY.Equals(other.RotY) && RotZ.Equals(other.RotZ)
               && IsReset == other.IsReset;

        public override bool Equals(object obj) => obj is CameraTransformState other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(MoveX, MoveY, MoveZ, RotX, RotY, RotZ, IsReset);
    }

    public readonly struct ActiveRedlineState
    {
        public int SeedIndex { get; }
        /// <summary>Design-space Y in [300..760] on the 1280x960 background canvas (matching ArcSceneControlManager).</summary>
        public float DesignY { get; }
        public float Alpha { get; }

        public ActiveRedlineState(int seedIndex, float designY, float alpha)
        {
            SeedIndex = seedIndex;
            DesignY = designY;
            Alpha = alpha;
        }
    }

    public sealed class SceneEffectState
    {
        public double TrackAlpha { get; }
        public double BackgroundDarkenAlpha { get; }
        public double BackgroundDarkenScaleX { get; }
        public double BackgroundDarkenScaleY { get; }
        public double EnwidenCameraProgress { get; }
        public double EnwidenLanesProgress { get; }
        public double ArcahvDistortIntensity { get; }
        public double ArcahvDebrisIntensity { get; }
        public double ArcahvDebrisOffsetX { get; }
        public double RedlinePulseIntensity { get; }
        public double HudDissolveAmount { get; }
        public IReadOnlyList<ActiveRedlineState> ActiveRedlines { get; }
        public IReadOnlyCollection<int> HiddenTimingGroupIds => _hiddenTimingGroupIds;
        public IReadOnlyDictionary<int, double> TimingGroupAlphas => _timingGroupAlphas;
        public IReadOnlyDictionary<string, double> CustomStates => _customStates;

        private readonly HashSet<int> _hiddenTimingGroupIds;
        private readonly Dictionary<int, double> _timingGroupAlphas;
        private readonly Dictionary<string, double> _customStates;

        public bool IsSixKeyActive => EnwidenLanesProgress > 0.001;
        public bool IsTimingGroupHidden(int groupId) => _hiddenTimingGroupIds.Contains(groupId);
        public double TimingGroupAlpha(int groupId)
            => _timingGroupAlphas != null && _timingGroupAlphas.TryGetValue(groupId, out double a) ? a : 1.0;

        public SceneEffectState(
            double trackAlpha,
            double enwidenCameraProgress,
            double enwidenLanesProgress,
            double arcahvDistortIntensity,
            double arcahvDebrisIntensity,
            double redlinePulseIntensity,
            HashSet<int> hiddenTimingGroupIds,
            Dictionary<string, double> customStates,
            double backgroundDarkenAlpha = 0.0,
            double backgroundDarkenScaleX = 0.5 / 1.2,
            double backgroundDarkenScaleY = 0.5 / 1.2,
            double arcahvDebrisOffsetX = 0.0,
            IReadOnlyList<ActiveRedlineState> activeRedlines = null,
            Dictionary<int, double> timingGroupAlphas = null,
            double hudDissolveAmount = 0.0)
        {
            TrackAlpha = trackAlpha;
            BackgroundDarkenAlpha = backgroundDarkenAlpha;
            BackgroundDarkenScaleX = backgroundDarkenScaleX;
            BackgroundDarkenScaleY = backgroundDarkenScaleY;
            EnwidenCameraProgress = enwidenCameraProgress;
            EnwidenLanesProgress = enwidenLanesProgress;
            ArcahvDistortIntensity = arcahvDistortIntensity;
            ArcahvDebrisIntensity = arcahvDebrisIntensity;
            ArcahvDebrisOffsetX = arcahvDebrisOffsetX;
            RedlinePulseIntensity = redlinePulseIntensity;
            HudDissolveAmount = hudDissolveAmount;
            ActiveRedlines = activeRedlines ?? Array.Empty<ActiveRedlineState>();
            _hiddenTimingGroupIds = hiddenTimingGroupIds ?? new HashSet<int>();
            _timingGroupAlphas = timingGroupAlphas ?? new Dictionary<int, double>();
            _customStates = customStates ?? new Dictionary<string, double>(StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Complete deterministic visual snapshot restored at any timestamp timeMs.
    /// Used for timeline scrubbing, A-B loop restarts, and instant seek without triggering judgment.
    /// </summary>
    public sealed class ChartVisualSnapshot
    {
        public double TimeMs { get; }
        public double BaseBpm { get; }
        public CameraTransformState Camera { get; }
        public SceneEffectState Scene { get; }
        public bool JudgmentSuspended { get; }

        public ChartVisualSnapshot(
            double timeMs,
            double baseBpm,
            CameraTransformState camera,
            SceneEffectState scene,
            bool judgmentSuspended)
        {
            TimeMs = timeMs;
            BaseBpm = baseBpm;
            Camera = camera;
            Scene = scene;
            JudgmentSuspended = judgmentSuspended;
        }
    }

    /// <summary>
    /// Deterministically replays all camera and scenecontrol events matching AffdataEdit's
    /// CameraTimeline and ArcSceneControlManager from t = 0 up to any target timeMs.
    /// </summary>
    public sealed class ChartStateReplayer
    {
        // Exact ArcSceneControlManager constants for BackgroundDarken
        private const double DarkenAlpha = 0.9411765;
        private const double DarkenInDurationMs = 200.0;
        private const double DarkenOutDurationMs = 200.0;
        private const double DarkenInScaleDurationMs = 250.0;
        private const double DarkenShownScale = 1.2;
        private const double DarkenHiddenScaleY = 0.2;
        private const double DarkenInitialScale = 0.5;

        private readonly IReadOnlyList<CameraEvent> _cameras;
        private readonly IReadOnlyList<SceneControlEvent> _sceneControls;
        private readonly ChartTimingEngine _timingEngine;

        public ChartStateReplayer(ChartDocument document, ChartTimingEngine timingEngine = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            _cameras = document.AllCameras;
            _sceneControls = document.AllSceneControls;
            _timingEngine = timingEngine ?? new ChartTimingEngine(document);
        }

        public ChartVisualSnapshot Evaluate(double timeMs, bool isScrubbing = false)
        {
            var cam = EvaluateCamera(timeMs);
            var scene = EvaluateSceneControls(timeMs);
            double bpm = _timingEngine.BpmAt(timeMs, timingGroupId: 0);
            return new ChartVisualSnapshot(timeMs, bpm, cam, scene, isScrubbing);
        }

        /// <summary>
        /// Exact port of AffdataEdit CameraTimeline.Evaluate:
        /// Any Reset event discards all preceding camera transforms and restarts accumulation
        /// (including the Reset event's own Move/Rotate offsets) while keeping IsReset = true.
        /// </summary>
        public CameraTransformState EvaluateCamera(double timeMs)
        {
            int start = 0;
            int end = 0;
            while (end < _cameras.Count && _cameras[end].TimeMs <= timeMs)
            {
                if (_cameras[end].Easing == CameraEasing.Reset)
                    start = end;
                end++;
            }

            var state = CameraTransformState.Zero;
            state.IsReset = true;

            for (int i = start; i < end; i++)
            {
                var ev = _cameras[i];
                double duration = Math.Max(0, ev.DurationMs);
                double rawP = duration <= 0.0 ? 1.0 : Clamp01((timeMs - ev.TimeMs) / duration);
                double f = ev.Easing.FactorAt(rawP);

                bool isZeroTransform = ev.MoveX == 0.0 && ev.MoveY == 0.0 && ev.MoveZ == 0.0
                                       && ev.RotX == 0.0 && ev.RotY == 0.0 && ev.RotZ == 0.0;
                if (ev.Easing != CameraEasing.Reset)
                {
                    if (isZeroTransform) continue;
                    state.IsReset = false;
                }

                state.MoveX += ev.MoveX * f;
                state.MoveY += ev.MoveY * f;
                state.MoveZ += ev.MoveZ * f;
                state.RotX += ev.RotX * f;
                state.RotY += ev.RotY * f;
                state.RotZ += ev.RotZ * f;
            }
            return state;
        }

        public SceneEffectState EvaluateSceneControls(double timeMs)
        {
            var trackFade = new OpacityFade { Start = 255, Target = 255, TimingMs = double.NegativeInfinity, DurationMs = 0.0 };
            var arcahvDistort = new OpacityFade { Start = 0, Target = 0, TimingMs = double.NegativeInfinity, DurationMs = 0.0 };
            var arcahvDebris = new OpacityFade { Start = 0, Target = 0, TimingMs = double.NegativeInfinity, DurationMs = 0.0 };

            double darkenStart = 0.0, darkenTarget = 0.0, darkenStartMs = 0.0, darkenDurationMs = 0.0;
            bool darkenEaseOut = false;
            double initScale = DarkenInitialScale / DarkenShownScale;
            double scaleStartX = initScale, scaleStartY = initScale;
            double scaleTargetX = initScale, scaleTargetY = initScale;
            double scaleStartMs = 0.0, scaleDurationMs = 0.0;

            double enwidenCameraRatio = 0.0;
            double enwidenLaneRatio = 0.0;

            double hudFrom = 0.0, hudTo = 0.0, hudStartMs = double.NegativeInfinity, hudDurationMs = 0.0;

            double redlineIntensity = 0.0;
            var activeRedlines = new List<ActiveRedlineState>();
            int redlineIndex = 0;

            var hiddenGroups = new HashSet<int>();
            var groupAlphaFades = new Dictionary<int, ScalarTransition>();
            var customStates = new Dictionary<string, double>(StringComparer.Ordinal);

            for (int i = 0; i < _sceneControls.Count; i++)
            {
                var ev = _sceneControls[i];
                double startMs = ev.TimeMs;

                if (ev.Kind == SceneControlKind.Redline)
                    redlineIndex++;

                // Initial hidegroup declarations at t == 0 establish starting visibility even during negative lead-in (t < 0).
                if (startMs > timeMs)
                {
                    if (ev.TimeMs == 0 && timeMs < 0.0)
                    {
                        if (ev.Kind != SceneControlKind.HideGroup) continue;
                    }
                    else
                    {
                        break;
                    }
                }

                switch (ev.Kind)
                {
                    case SceneControlKind.TrackHide:
                    case SceneControlKind.TrackShow:
                    case SceneControlKind.TrackDisplay:
                    {
                        double durMs = ev.Kind == SceneControlKind.TrackDisplay
                            ? Math.Max(0.0, (ev.Param1 ?? 0.0) * 1000.0)
                            : 1000.0;
                        int targetByte = ev.Kind == SceneControlKind.TrackShow
                            ? 255
                            : (ev.Kind == SceneControlKind.TrackHide ? 0 : ((ev.Param2 ?? 255) & 255));
                        trackFade.Begin(startMs, targetByte, durMs, steppedQuadratic: true);

                        double nextDarken = DarkenAlpha;
                        if (ev.Kind == SceneControlKind.TrackShow)
                            nextDarken = 0.0;
                        else if (ev.Kind == SceneControlKind.TrackDisplay)
                            nextDarken = (ev.Param2 ?? 255) < 255 ? DarkenAlpha : 0.0;

                        darkenStart = EvaluateDarken(darkenStart, darkenTarget, darkenStartMs, darkenDurationMs, startMs, darkenEaseOut);
                        darkenTarget = nextDarken;
                        darkenStartMs = startMs;
                        darkenDurationMs = nextDarken > 0.5 ? DarkenInDurationMs : DarkenOutDurationMs;
                        darkenEaseOut = nextDarken > 0.5;

                        EvaluateDarkenScale(scaleStartX, scaleStartY, scaleTargetX, scaleTargetY, scaleStartMs, scaleDurationMs, startMs,
                            out scaleStartX, out scaleStartY);
                        scaleTargetX = 1.0;
                        scaleTargetY = (nextDarken > 0.0 ? DarkenShownScale : DarkenHiddenScaleY) / DarkenShownScale;
                        scaleStartMs = startMs;
                        scaleDurationMs = nextDarken > 0.0 ? DarkenInScaleDurationMs : DarkenOutDurationMs;
                        break;
                    }

                    case SceneControlKind.EnwidenCamera:
                    {
                        double durMs = Math.Max(0.0, ev.Param1 ?? 0.0);
                        bool enable = (ev.Param2 ?? 0) > 0;
                        double offset = timeMs - startMs;
                        if (offset <= 0.0) enwidenCameraRatio = enable ? 0.0 : 1.0;
                        else if (durMs <= 0.0 || offset >= durMs) enwidenCameraRatio = enable ? 1.0 : 0.0;
                        else
                        {
                            double p = offset / durMs;
                            enwidenCameraRatio = enable ? p : 1.0 - p;
                        }
                        break;
                    }

                    case SceneControlKind.EnwidenLanes:
                    {
                        double durMs = Math.Max(0.0, ev.Param1 ?? 0.0);
                        bool enable = (ev.Param2 ?? 0) > 0;
                        double offset = timeMs - startMs;
                        if (offset <= 0.0) enwidenLaneRatio = enable ? 0.0 : 1.0;
                        else if (durMs <= 0.0 || offset >= durMs) enwidenLaneRatio = enable ? 1.0 : 0.0;
                        else
                        {
                            double p = offset / durMs;
                            enwidenLaneRatio = enable ? p : 1.0 - p;
                        }
                        break;
                    }

                    case SceneControlKind.ArcahvDistort:
                    {
                        double durMs = Math.Max(0.0, (ev.Param1 ?? 0.0) * 1000.0);
                        int target = Math.Max(0, Math.Min(255, ev.Param2 ?? 0));
                        arcahvDistort.Begin(startMs, target, durMs, steppedQuadratic: false);
                        break;
                    }

                    case SceneControlKind.ArcahvDebris:
                    {
                        double durMs = Math.Max(0.0, (ev.Param1 ?? 0.0) * 1000.0);
                        int target = Math.Max(0, Math.Min(255, ev.Param2 ?? 0));
                        arcahvDebris.Begin(startMs, target, durMs, steppedQuadratic: false);
                        break;
                    }

                    case SceneControlKind.Redline:
                    {
                        double durMs = Math.Max(0.0, (ev.Param1 ?? 1.0) * 1000.0);
                        double elapsed = timeMs - startMs;
                        if (elapsed >= 0.0 && elapsed <= durMs)
                        {
                            float alpha = RedlineAlphaAt(elapsed) / 255f;
                            if (alpha > redlineIntensity) redlineIntensity = alpha;
                            // Deterministic per-event design Y in [300..760] matching ArcSceneControlManager
                            int hash = unchecked(ev.TimeMs * 73856093 ^ redlineIndex * 19349663) & int.MaxValue;
                            float designY = 300f + (hash % 461);
                            activeRedlines.Add(new ActiveRedlineState(redlineIndex, designY, alpha));
                        }
                        break;
                    }

                    case SceneControlKind.HideGroup:
                    {
                        bool shouldHide = (ev.Param2 ?? 0) != 0;
                        if (shouldHide) hiddenGroups.Add(ev.TimingGroupId);
                        else hiddenGroups.Remove(ev.TimingGroupId);
                        break;
                    }

                    case SceneControlKind.GroupAlpha:
                    {
                        double durMs = Math.Max(0.0, ev.Param1 ?? 0.0);
                        double target = Clamp01((ev.Param2 ?? 255) / 255.0);
                        if (!groupAlphaFades.TryGetValue(ev.TimingGroupId, out var fade))
                            fade = new ScalarTransition(1.0);
                        fade.Begin(startMs, durMs, target);
                        groupAlphaFades[ev.TimingGroupId] = fade;
                        break;
                    }

                    case SceneControlKind.HudDissolve:
                    {
                        double currentHud = hudDurationMs <= 0.0
                            ? (startMs >= hudStartMs ? hudTo : hudFrom)
                            : hudFrom + (hudTo - hudFrom) * Clamp01((startMs - hudStartMs) / hudDurationMs);
                        hudFrom = currentHud;
                        hudTo = (ev.Param2 ?? 0) == 1 ? 0.0 : 1.0;
                        hudStartMs = startMs;
                        hudDurationMs = Math.Max(0.0, ev.Param1 ?? 0.0);
                        break;
                    }

                    case SceneControlKind.Custom:
                        customStates[ev.RawType] = ev.Param2 ?? 0;
                        break;
                }
            }

            double finalDarkenAlpha = EvaluateDarken(darkenStart, darkenTarget, darkenStartMs, darkenDurationMs, timeMs, darkenEaseOut);
            EvaluateDarkenScale(scaleStartX, scaleStartY, scaleTargetX, scaleTargetY, scaleStartMs, scaleDurationMs, timeMs,
                out double finalScaleX, out double finalScaleY);

            double hudDissolve = hudStartMs == double.NegativeInfinity
                ? 0.0
                : (hudDurationMs <= 0.0 ? hudTo : hudFrom + (hudTo - hudFrom) * Clamp01((timeMs - hudStartMs) / hudDurationMs));

            Dictionary<int, double> resolvedGroupAlphas = null;
            if (groupAlphaFades.Count > 0)
            {
                resolvedGroupAlphas = new Dictionary<int, double>(groupAlphaFades.Count);
                foreach (var kv in groupAlphaFades)
                    resolvedGroupAlphas[kv.Key] = kv.Value.ValueAt(timeMs);
            }

            return new SceneEffectState(
                trackFade.ValueAt(timeMs, steppedQuadratic: true) / 255.0,
                enwidenCameraRatio,
                enwidenLaneRatio,
                arcahvDistort.ValueAt(timeMs, steppedQuadratic: false) / 255.0,
                arcahvDebris.ValueAt(timeMs, steppedQuadratic: false) / 255.0,
                redlineIntensity,
                hiddenGroups,
                customStates,
                finalDarkenAlpha,
                finalScaleX,
                finalScaleY,
                DebrisXAt(timeMs),
                activeRedlines,
                resolvedGroupAlphas,
                hudDissolve);
        }

        /// <summary>Exact AffdataEdit ArcSceneControlManager.DebrisXAt (6ms move, 70ms hold, 6ms return).</summary>
        public static double DebrisXAt(double timingMs)
        {
            double phase = timingMs % 82.0;
            if (phase < 0.0) phase += 82.0;
            if (phase < 6.0) return phase * (4.0 / 6.0);
            return phase < 76.0 ? 4.0 : (82.0 - phase) * (4.0 / 6.0);
        }

        /// <summary>Exact AffdataEdit ArcSceneControlManager.RedlineAlphaAt (50ms fade-in + 62ms 255↔200 flicker).</summary>
        public static byte RedlineAlphaAt(double elapsedMs)
        {
            if (elapsedMs <= 0.0) return 0;
            if (elapsedMs < 50.0) return (byte)(elapsedMs * 255.0 / 50.0);
            double phase = (elapsedMs - 50.0) % 62.0;
            if (phase < 6.0) return (byte)(255.0 - phase * (55.0 / 6.0));
            return phase < 56.0 ? (byte)200 : (byte)(200.0 + (phase - 56.0) * (55.0 / 6.0));
        }

        private static double EvaluateDarken(double start, double target, double startMs, double durationMs, double timingMs, bool easeOut)
        {
            if (durationMs <= 0.0) return target;
            double progress = Clamp01((timingMs - startMs) / durationMs);
            if (easeOut)
            {
                double rem = 1.0 - progress;
                progress = 1.0 - rem * rem * rem;
            }
            return start + (target - start) * progress;
        }

        private static void EvaluateDarkenScale(
            double startX, double startY, double targetX, double targetY,
            double startMs, double durationMs, double timingMs,
            out double outX, out double outY)
        {
            if (durationMs <= 0.0)
            {
                outX = targetX;
                outY = targetY;
                return;
            }
            double progress = Clamp01((timingMs - startMs) / durationMs);
            double rem = 1.0 - progress;
            double eased = 1.0 - rem * rem * rem;
            outX = startX + (targetX - startX) * eased;
            outY = startY + (targetY - startY) * eased;
        }

        private static double Clamp01(double v) => Math.Min(Math.Max(v, 0.0), 1.0);

        private struct OpacityFade
        {
            public int Start;
            public int Target;
            public double TimingMs;
            public double DurationMs;

            public void Begin(double timingMs, int target, double durationMs, bool steppedQuadratic)
            {
                Start = ValueAt(timingMs, steppedQuadratic);
                Target = target;
                TimingMs = timingMs;
                DurationMs = durationMs;
            }

            public int ValueAt(double timingMs, bool steppedQuadratic)
            {
                if (DurationMs <= 0.0) return Target;
                double elapsed = timingMs - TimingMs;
                if (elapsed <= 0.0) return Start;
                if (elapsed >= DurationMs) return Target;
                double progress = steppedQuadratic
                    ? ((int)(elapsed * 100.0 / DurationMs) * 0.01)
                    : (elapsed / DurationMs);
                if (steppedQuadratic) progress *= progress;
                return (int)(Start + (Target - Start) * progress);
            }
        }

        private struct ScalarTransition
        {
            private double _startValue;
            private double _targetValue;
            private double _startTimeMs;
            private double _durationMs;

            public ScalarTransition(double value)
            {
                _startValue = value;
                _targetValue = value;
                _startTimeMs = double.NegativeInfinity;
                _durationMs = 0.0;
            }

            public void Begin(double timeMs, double durationMs, double target)
            {
                double current = ValueAt(timeMs);
                _startValue = current;
                _targetValue = target;
                _startTimeMs = timeMs;
                _durationMs = Math.Max(0.0, durationMs);
            }

            public double ValueAt(double timeMs)
            {
                if (_durationMs <= 0.0)
                    return timeMs >= _startTimeMs ? _targetValue : _startValue;
                double p = Clamp01((timeMs - _startTimeMs) / _durationMs);
                return _startValue + (_targetValue - _startValue) * p;
            }
        }
    }
}
