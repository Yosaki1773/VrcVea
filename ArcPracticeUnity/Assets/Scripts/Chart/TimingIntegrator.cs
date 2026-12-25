using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcPractice.Chart
{
    /// <summary>Playback speed configuration with exact 0.01x steps (rateCenti in 25..200).</summary>
    public struct PlaybackSpeedConfig : IEquatable<PlaybackSpeedConfig>
    {
        public const int MinRateCenti = 25;   // 0.25x
        public const int MaxRateCenti = 200;  // 2.00x

        private int _rateCenti;

        /// <summary>Integer rate in hundredths (e.g. 100 = 1.00x, 75 = 0.75x, 123 = 1.23x).</summary>
        public int RateCenti
        {
            get => _rateCenti == 0 ? 100 : _rateCenti;
            private set => _rateCenti = Clamp(value);
        }

        /// <summary>True keeps original pitch; false shifts pitch proportionally with speed.</summary>
        public bool PreservePitch { get; set; }

        /// <summary>True lets visual scroll speed scale with playback rate; false compensates to keep absolute approach time constant.</summary>
        public bool ScrollFollowsRate { get; set; }

        /// <summary>User configured base note scroll speed (1.0 .. 6.5).</summary>
        public double BaseScrollSpeed { get; set; }

        public PlaybackSpeedConfig(
            int rateCenti = 100,
            bool preservePitch = true,
            bool scrollFollowsRate = true,
            double baseScrollSpeed = 4.5)
        {
            _rateCenti = Clamp(rateCenti);
            PreservePitch = preservePitch;
            ScrollFollowsRate = scrollFollowsRate;
            BaseScrollSpeed = baseScrollSpeed;
        }

        public double PlaybackRate => RateCenti / 100.0;
        public bool IsNativeOriginalSpeed => RateCenti == 100;
        public string FormattedRate => string.Format(CultureInfo.InvariantCulture, "{0:F2}×", PlaybackRate);

        public void SetRateCenti(int value) => RateCenti = Clamp(value);
        public void Step(int deltaCenti) => RateCenti = Clamp(RateCenti + deltaCenti);

        /// <summary>Effective scroll multiplier applied to floor-position deltas.</summary>
        public double EffectiveScrollSpeed => ScrollFollowsRate ? BaseScrollSpeed : BaseScrollSpeed / PlaybackRate;

        /// <summary>Chart-time starting point for an absolute wall-clock lead-in (default 3.000 seconds).</summary>
        public double LeadInStartChartTimeMs(double segmentStartMs, double absoluteLeadInSeconds = 3.0)
        {
            return segmentStartMs - absoluteLeadInSeconds * 1000.0 * PlaybackRate;
        }

        /// <summary>Original-speed baseline offset conversion: round((userBaseOffsetMs + hardwareLatencyMs) * rate).</summary>
        public int ComputeEffectiveDeviceOffsetMs(double userBaseOffsetMs, double hardwareLatencyMs = 0.0)
        {
            return (int)Math.Round((userBaseOffsetMs + hardwareLatencyMs) * PlaybackRate, MidpointRounding.AwayFromZero);
        }

        private static int Clamp(int value) => Math.Min(Math.Max(value, MinRateCenti), MaxRateCenti);

        public bool Equals(PlaybackSpeedConfig other)
            => RateCenti == other.RateCenti
               && PreservePitch == other.PreservePitch
               && ScrollFollowsRate == other.ScrollFollowsRate
               && BaseScrollSpeed.Equals(other.BaseScrollSpeed);

        public override bool Equals(object obj) => obj is PlaybackSpeedConfig other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(RateCenti, PreservePitch, ScrollFollowsRate, BaseScrollSpeed);
    }

    /// <summary>
    /// Piecewise-linear BPM integrator for a single TimingGroup.
    /// Supports negative BPM (backward scroll), 0 BPM (stop), extreme BPM jumps, and negative query times.
    /// </summary>
    public sealed class TimingGroupIntegrator
    {
        public int TimingGroupId { get; }
        public IReadOnlyList<TimingEvent> Timings => _timings;

        private readonly TimingEvent[] _timings;
        private readonly double[] _cumulativePositions;

        public TimingGroupIntegrator(TimingGroup timingGroup)
        {
            if (timingGroup == null) throw new ArgumentNullException(nameof(timingGroup));
            TimingGroupId = timingGroup.Id;

            var sorted = new TimingEvent[timingGroup.Timings.Count];
            for (int i = 0; i < sorted.Length; i++)
                sorted[i] = timingGroup.Timings[i];

            Array.Sort(sorted, (a, b) =>
            {
                int c = a.TimeMs.CompareTo(b.TimeMs);
                return c != 0 ? c : a.SourceLine.CompareTo(b.SourceLine);
            });

            _timings = sorted;
            _cumulativePositions = new double[sorted.Length];
            if (sorted.Length == 0) return;

            _cumulativePositions[0] = 0.0;
            for (int i = 1; i < sorted.Length; i++)
            {
                var prev = sorted[i - 1];
                var curr = sorted[i];
                double dtSec = (curr.TimeMs - prev.TimeMs) / 1000.0;
                _cumulativePositions[i] = _cumulativePositions[i - 1] + prev.Bpm * dtSec;
            }
        }

        /// <summary>O(log N) exact floor position in bpm * seconds at any timestamp (including negative lead-in times).</summary>
        public double FloorPositionAt(double timeMs)
        {
            if (_timings.Length == 0) return 0.0;
            var first = _timings[0];
            if (timeMs <= first.TimeMs)
            {
                double dtSec = (timeMs - first.TimeMs) / 1000.0;
                return first.Bpm * dtSec;
            }

            int idx = LastTimingIndexAtOrBefore(timeMs);
            var b = _timings[idx];
            double dt = (timeMs - b.TimeMs) / 1000.0;
            return _cumulativePositions[idx] + b.Bpm * dt;
        }

        /// <summary>Active BPM at timeMs.</summary>
        public double BpmAt(double timeMs)
        {
            if (_timings.Length == 0) return 120.0;
            if (timeMs < _timings[0].TimeMs) return _timings[0].Bpm;
            return _timings[LastTimingIndexAtOrBefore(timeMs)].Bpm;
        }

        /// <summary>Relative scroll distance between noteTimeMs and currentTimeMs, scaled by PlaybackSpeedConfig.</summary>
        public double VisualDeltaZ(
            double noteTimeMs,
            double currentTimeMs,
            PlaybackSpeedConfig speedConfig,
            double unitScale = 1.0)
        {
            double fpNote = FloorPositionAt(noteTimeMs);
            double fpNow = FloorPositionAt(currentTimeMs);
            return (fpNote - fpNow) * speedConfig.EffectiveScrollSpeed * unitScale;
        }

        private int LastTimingIndexAtOrBefore(double timeMs)
        {
            int lo = 0;
            int hi = _timings.Length - 1;
            int ans = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (_timings[mid].TimeMs <= timeMs)
                {
                    ans = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return ans;
        }
    }

    /// <summary>Manages integrators for every TimingGroup in a ChartDocument.</summary>
    public sealed class ChartTimingEngine
    {
        private readonly Dictionary<int, TimingGroupIntegrator> _integratorsByGroupId;

        /// <summary>
        /// Reference BPM for scroll speed normalization, matching AffdataEdit's AdeProjectManager.ResolveBaseBpm
        /// and ArcTimingManager.BaseBpm. At BPM == BaseBpm, scroll speed S equals S * 30 world units/sec.
        /// </summary>
        public double BaseBpm { get; set; }

        public ChartTimingEngine(ChartDocument document, double configuredBaseBpm = 0.0)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            _integratorsByGroupId = new Dictionary<int, TimingGroupIntegrator>(document.TimingGroups.Count);
            for (int i = 0; i < document.TimingGroups.Count; i++)
            {
                var group = document.TimingGroups[i];
                _integratorsByGroupId[group.Id] = new TimingGroupIntegrator(group);
            }
            BaseBpm = ResolveBaseBpm(configuredBaseBpm, document.BaseTimingGroup?.Timings);
        }

        /// <summary>Exact port of AffdataEdit AdeProjectManager.ResolveBaseBpm.</summary>
        public static double ResolveBaseBpm(double configuredBpm, IReadOnlyList<TimingEvent> baseTimings)
        {
            if (configuredBpm > 0.0 && !double.IsNaN(configuredBpm) && !double.IsInfinity(configuredBpm))
                return configuredBpm;

            if (baseTimings != null && baseTimings.Count > 0)
            {
                int bestTime = int.MaxValue;
                double bestBpm = 0.0;
                for (int i = 0; i < baseTimings.Count; i++)
                {
                    var t = baseTimings[i];
                    if (t.Bpm > 0.0 && !double.IsNaN(t.Bpm) && !double.IsInfinity(t.Bpm) && t.TimeMs < bestTime)
                    {
                        bestTime = t.TimeMs;
                        bestBpm = t.Bpm;
                    }
                }
                if (bestBpm > 0.0) return bestBpm;
            }
            return 100.0;
        }

        public TimingGroupIntegrator GetIntegrator(int timingGroupId)
        {
            _integratorsByGroupId.TryGetValue(timingGroupId, out var integrator);
            return integrator;
        }

        public double FloorPositionAt(double timeMs, int timingGroupId = 0)
        {
            return _integratorsByGroupId.TryGetValue(timingGroupId, out var integrator)
                ? integrator.FloorPositionAt(timeMs)
                : 0.0;
        }

        public double BpmAt(double timeMs, int timingGroupId = 0)
        {
            return _integratorsByGroupId.TryGetValue(timingGroupId, out var integrator)
                ? integrator.BpmAt(timeMs)
                : BaseBpm;
        }

        public double VisualDeltaZ(
            double noteTimeMs,
            double currentTimeMs,
            PlaybackSpeedConfig speedConfig,
            int timingGroupId = 0,
            double unitScale = 1.0)
        {
            return _integratorsByGroupId.TryGetValue(timingGroupId, out var integrator)
                ? integrator.VisualDeltaZ(noteTimeMs, currentTimeMs, speedConfig, unitScale)
                : 0.0;
        }

        /// <summary>
        /// Exact AffdataEdit ArcTimingManager forward distance in 1/100 world units:
        /// (FloorPosition(note) - FloorPosition(now)) / BaseBpm * (EffectiveScrollSpeed * 30).
        /// Positive ahead of the judgment line (world z = -forwardDistance).
        /// </summary>
        public double WorldForwardDistance(
            double noteTimeMs,
            double currentTimeMs,
            PlaybackSpeedConfig speedConfig,
            int timingGroupId = 0)
        {
            double baseBpm = BaseBpm > 1e-6 ? BaseBpm : 100.0;
            double fpDelta = FloorPositionAt(noteTimeMs, timingGroupId) - FloorPositionAt(currentTimeMs, timingGroupId);
            return (fpDelta / baseBpm) * (speedConfig.EffectiveScrollSpeed * 30.0);
        }

        /// <summary>Exact AffdataEdit world velocity in world units per second at timeMs.</summary>
        public double WorldUnitsPerSecondAt(
            double timeMs,
            PlaybackSpeedConfig speedConfig,
            int timingGroupId = 0)
        {
            double baseBpm = BaseBpm > 1e-6 ? BaseBpm : 100.0;
            return (BpmAt(timeMs, timingGroupId) / baseBpm) * (speedConfig.EffectiveScrollSpeed * 30.0);
        }
    }
}
