using System;
using System.Collections.Generic;

namespace ArcPractice.Chart
{
    public struct TimelineDensityBucket
    {
        public int Index;
        public int StartTimeMs;
        public int EndTimeMs;
        public int TapCount;
        public int HoldCount;
        public int ArcCount;
        public int ArcTapCount;
        public bool HasSixKeyNotes;

        public int TotalWeight => TapCount + HoldCount + ArcCount + ArcTapCount;
    }

    public readonly struct TimelineBpmMarker
    {
        public int TimeMs { get; }
        public double Bpm { get; }
        public int TimingGroupId { get; }
        public bool IsNegative { get; }
        public bool IsZeroStop { get; }
        public bool IsExtremeJump { get; }

        public TimelineBpmMarker(int timeMs, double bpm, int timingGroupId)
        {
            TimeMs = timeMs;
            Bpm = bpm;
            TimingGroupId = timingGroupId;
            IsNegative = bpm < 0.0;
            IsZeroStop = Math.Abs(bpm) < 1e-6;
            IsExtremeJump = Math.Abs(bpm) >= 1000.0;
        }
    }

    public readonly struct TimelineSixKeyInterval
    {
        public int StartTimeMs { get; }
        public int EndTimeMs { get; }

        public TimelineSixKeyInterval(int startTimeMs, int endTimeMs)
        {
            StartTimeMs = startTimeMs;
            EndTimeMs = endTimeMs;
        }
    }

    public sealed class ChartTimelineModel
    {
        public int DurationMs { get; }
        public IReadOnlyList<TimelineDensityBucket> Buckets { get; }
        public int MaxBucketWeight { get; }
        public IReadOnlyList<TimelineBpmMarker> BpmMarkers { get; }
        public IReadOnlyList<TimelineSixKeyInterval> SixKeyIntervals { get; }
        public int CameraCount { get; }
        public int SceneControlCount { get; }

        public ChartTimelineModel(
            int durationMs,
            IReadOnlyList<TimelineDensityBucket> buckets,
            int maxBucketWeight,
            IReadOnlyList<TimelineBpmMarker> bpmMarkers,
            IReadOnlyList<TimelineSixKeyInterval> sixKeyIntervals,
            int cameraCount,
            int sceneControlCount)
        {
            DurationMs = durationMs;
            Buckets = buckets;
            MaxBucketWeight = maxBucketWeight;
            BpmMarkers = bpmMarkers;
            SixKeyIntervals = sixKeyIntervals;
            CameraCount = cameraCount;
            SceneControlCount = sceneControlCount;
        }
    }

    /// <summary>Builds summary data for the native chart timeline visualizer (density histogram, BPM markers, 6K spans).</summary>
    public static class TimelineBuilder
    {
        public static ChartTimelineModel Build(ChartDocument document, int bucketCount = 160)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            int durationMs = Math.Max(1, document.MaxTimeMs);
            int safeBuckets = Math.Max(1, bucketCount);
            double stepMs = (double)durationMs / safeBuckets;

            var buckets = new TimelineDensityBucket[safeBuckets];
            for (int i = 0; i < safeBuckets; i++)
            {
                buckets[i] = new TimelineDensityBucket
                {
                    Index = i,
                    StartTimeMs = (int)(i * stepMs),
                    EndTimeMs = (int)((i + 1) * stepMs)
                };
            }

            int BucketIndex(int timeMs)
            {
                int raw = (int)(Math.Max(0, timeMs) / stepMs);
                return Math.Min(Math.Max(raw, 0), safeBuckets - 1);
            }

            for (int g = 0; g < document.TimingGroups.Count; g++)
            {
                var group = document.TimingGroups[g];
                for (int i = 0; i < group.Taps.Count; i++)
                {
                    var tap = group.Taps[i];
                    int idx = BucketIndex(tap.TimeMs);
                    buckets[idx].TapCount++;
                    if (tap.IsExtraSixKeyLane) buckets[idx].HasSixKeyNotes = true;
                }
                for (int i = 0; i < group.Holds.Count; i++)
                {
                    var hold = group.Holds[i];
                    int startIdx = BucketIndex(hold.StartTimeMs);
                    int endIdx = BucketIndex(hold.EndTimeMs);
                    for (int idx = startIdx; idx <= endIdx; idx++)
                    {
                        buckets[idx].HoldCount++;
                        if (hold.IsExtraSixKeyLane) buckets[idx].HasSixKeyNotes = true;
                    }
                }
                for (int i = 0; i < group.Arcs.Count; i++)
                {
                    var arc = group.Arcs[i];
                    if (!arc.IsVoid)
                    {
                        int startIdx = BucketIndex(arc.StartTimeMs);
                        int endIdx = BucketIndex(arc.EndTimeMs);
                        for (int idx = startIdx; idx <= endIdx; idx++)
                            buckets[idx].ArcCount++;
                    }
                    for (int j = 0; j < arc.ArcTaps.Count; j++)
                    {
                        int idx = BucketIndex(arc.ArcTaps[j].TimeMs);
                        buckets[idx].ArcTapCount++;
                    }
                }
            }

            int maxWeight = 1;
            for (int i = 0; i < buckets.Length; i++)
            {
                if (buckets[i].TotalWeight > maxWeight)
                    maxWeight = buckets[i].TotalWeight;
            }

            var bpmMarkers = new List<TimelineBpmMarker>();
            for (int g = 0; g < document.TimingGroups.Count; g++)
            {
                var group = document.TimingGroups[g];
                double? prevBpm = null;
                for (int i = 0; i < group.Timings.Count; i++)
                {
                    var timing = group.Timings[i];
                    if (!prevBpm.HasValue || Math.Abs(timing.Bpm - prevBpm.Value) > 0.001)
                    {
                        bpmMarkers.Add(new TimelineBpmMarker(timing.TimeMs, timing.Bpm, group.Id));
                        prevBpm = timing.Bpm;
                    }
                }
            }
            bpmMarkers.Sort((a, b) =>
            {
                int c = a.TimeMs.CompareTo(b.TimeMs);
                return c != 0 ? c : a.TimingGroupId.CompareTo(b.TimingGroupId);
            });

            var sixKeyIntervals = new List<TimelineSixKeyInterval>();
            int? activeStart = null;
            var allSc = document.AllSceneControls;
            for (int i = 0; i < allSc.Count; i++)
            {
                var sc = allSc[i];
                if (sc.Kind != SceneControlKind.EnwidenLanes) continue;
                bool enabled = (sc.Param2 ?? 0) != 0;
                if (enabled && !activeStart.HasValue)
                {
                    activeStart = sc.TimeMs;
                }
                else if (!enabled && activeStart.HasValue)
                {
                    int end = sc.TimeMs + (int)(sc.Param1 ?? 0.0);
                    sixKeyIntervals.Add(new TimelineSixKeyInterval(activeStart.Value, end));
                    activeStart = null;
                }
            }
            if (activeStart.HasValue)
                sixKeyIntervals.Add(new TimelineSixKeyInterval(activeStart.Value, durationMs));

            return new ChartTimelineModel(
                durationMs,
                buckets,
                maxWeight,
                bpmMarkers,
                sixKeyIntervals,
                document.AllCameras.Count,
                allSc.Count);
        }
    }
}
