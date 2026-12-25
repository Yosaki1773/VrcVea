using System;

namespace ArcPractice.Audio
{
    public enum PracticeSegmentBoundaryAction
    {
        None,
        LoopToStartLeadIn,
        PauseAtEndBoundary
    }

    /// <summary>
    /// Manages A-B practice segment bounds, absolute 3.000s wall-clock lead-in calculation,
    /// loop counter, and end-boundary behavior (loop back to A lead-in or pause at B).
    /// </summary>
    public sealed class PracticeTransport
    {
        public const double AbsoluteLeadInWallSec = 3.0;
        public const double MinSegmentSpanMs = 1000.0;

        public bool PracticeEnabled { get; private set; }
        public double SegmentStartMs { get; private set; }
        public double SegmentEndMs { get; private set; }
        public bool LoopEnabled { get; private set; }
        public double ChartDurationMs { get; private set; }
        public int CompletedLoopCount { get; private set; }

        /// <summary>
        /// True after ApplyPracticeSettings() while returning to the PAUSED overlay so that
        /// clicking Resume starts from the 3.000s lead-in before SegmentStartMs.
        /// </summary>
        public bool HasPendingLeadInResume { get; private set; }

        public void InitializeForChart(double chartDurationMs)
        {
            ChartDurationMs = Math.Max(MinSegmentSpanMs, chartDurationMs);
            PracticeEnabled = false;
            SegmentStartMs = 0.0;
            SegmentEndMs = ChartDurationMs;
            LoopEnabled = false;
            CompletedLoopCount = 0;
            HasPendingLeadInResume = false;
        }

        public bool ApplyPracticeSettings(double startMs, double endMs, bool loopEnabled, bool enablePractice = true)
        {
            double clampedA = Math.Max(0.0, Math.Min(startMs, Math.Max(0.0, ChartDurationMs - MinSegmentSpanMs)));
            double clampedB = Math.Max(clampedA + MinSegmentSpanMs, Math.Min(endMs, ChartDurationMs));
            if (clampedB - clampedA < MinSegmentSpanMs - 0.5) return false;

            PracticeEnabled = enablePractice;
            SegmentStartMs = clampedA;
            SegmentEndMs = clampedB;
            LoopEnabled = loopEnabled;
            CompletedLoopCount = 0;
            HasPendingLeadInResume = enablePractice;
            return true;
        }

        public void EndPracticeMode()
        {
            PracticeEnabled = false;
            SegmentStartMs = 0.0;
            SegmentEndMs = ChartDurationMs;
            LoopEnabled = false;
            CompletedLoopCount = 0;
            HasPendingLeadInResume = false;
        }

        public void ConsumePendingLeadInResume()
        {
            HasPendingLeadInResume = false;
        }

        /// <summary>
        /// Absolute wall-clock 3.000s pre-roll chart start time: segmentStartMs - 3000.0 * playbackRate.
        /// </summary>
        public double ComputeLeadInChartTimeMs(double playbackRate)
        {
            double rate = Math.Max(0.25, Math.Min(2.0, playbackRate));
            return SegmentStartMs - AbsoluteLeadInWallSec * 1000.0 * rate;
        }

        /// <summary>
        /// Remaining wall-clock lead-in seconds before reaching SegmentStartMs (0 when already past A).
        /// </summary>
        public double RemainingLeadInWallSec(double currentChartTimeMs, double playbackRate)
        {
            if (!PracticeEnabled || currentChartTimeMs >= SegmentStartMs) return 0.0;
            double rate = Math.Max(0.25, Math.Min(2.0, playbackRate));
            return Math.Max(0.0, (SegmentStartMs - currentChartTimeMs) / (1000.0 * rate));
        }

        /// <summary>
        /// Evaluates whether the playback clock has reached or passed SegmentEndMs (B).
        /// </summary>
        public PracticeSegmentBoundaryAction EvaluateBoundary(double currentChartTimeMs)
        {
            if (!PracticeEnabled) return PracticeSegmentBoundaryAction.None;
            if (currentChartTimeMs < SegmentEndMs) return PracticeSegmentBoundaryAction.None;

            if (LoopEnabled)
            {
                CompletedLoopCount++;
                return PracticeSegmentBoundaryAction.LoopToStartLeadIn;
            }
            return PracticeSegmentBoundaryAction.PauseAtEndBoundary;
        }
    }
}
