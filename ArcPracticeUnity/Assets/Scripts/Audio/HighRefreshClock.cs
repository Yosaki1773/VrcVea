using System;

namespace ArcPractice.Audio
{
    /// <summary>
    /// High-refresh-rate (60/120/144Hz) monotonic audio-visual synchronization clock modeled directly
    /// after Arcaea-practice-main playback_sync.h (SmoothAudioSync) and UNITY_MIGRATION_HANDOFF.md:
    /// - Free-running monotonic chart clock (zero duplicate frames, zero backward jumps).
    /// - Polls buffered audio position at most once per 32ms during a 3000ms convergence window.
    /// - Dynamic stale-seek rejection threshold: max(120, 250 * rate) ms.
    /// - Deadband: 24 * rate ms.
    /// - Smooth 8% slope catch-up (preserves >= 92% forward motion).
    /// - Original-speed baseline device offset conversion: round((userBaseOffsetMs + hardwareLatencyMs) * rate),
    ///   while AFF AudioOffset is NEVER scaled by rate.
    /// </summary>
    public sealed class HighRefreshClock
    {
        public const double PollIntervalMs = 32.0;
        public const double SyncWindowMs = 3000.0;
        public const double MaxFrameAdvanceMs = 50.0;
        public const double SlewSlopeFactor = 0.08;

        private bool _syncWindowStarted;
        private double _windowStartWallMs;
        private double _nextPollWallMs;
        private double _pendingCorrectionMs;
        private double _chartTimeMs;
        private double _playbackRate = 1.0;

        public double ChartTimeMs => _chartTimeMs;
        public double PendingCorrectionMs => _pendingCorrectionMs;
        public int PollSampleCount { get; private set; }

        /// <summary>
        /// Converts the user's 1.00x baseline device offset + hardware latency to the effective offset
        /// at the current playback rate without mutating the stored 1.00x baseline value.
        /// </summary>
        public static double ComputeEffectiveDeviceOffsetMs(double userBaseOffsetMs, double hardwareLatencyMs, double playbackRate)
            => Math.Round((userBaseOffsetMs + hardwareLatencyMs) * Math.Max(0.25, playbackRate));

        /// <summary>
        /// Maps chart time to source audio time (AFF AudioOffset is NOT scaled by playback rate;
        /// device offset IS scaled from the 1.00x baseline).
        /// </summary>
        public static double ChartTimeToAudioSourceMs(
            double chartTimeMs,
            int affAudioOffsetMs,
            double userBaseOffsetMs,
            double hardwareLatencyMs,
            double playbackRate)
        {
            double effDeviceOffset = ComputeEffectiveDeviceOffsetMs(userBaseOffsetMs, hardwareLatencyMs, playbackRate);
            return chartTimeMs + affAudioOffsetMs - effDeviceOffset;
        }

        /// <summary>
        /// Maps a reported source audio timestamp back to chart time.
        /// </summary>
        public static double AudioSourceMsToChartTime(
            double audioSourceMs,
            int affAudioOffsetMs,
            double userBaseOffsetMs,
            double hardwareLatencyMs,
            double playbackRate)
        {
            double effDeviceOffset = ComputeEffectiveDeviceOffsetMs(userBaseOffsetMs, hardwareLatencyMs, playbackRate);
            return audioSourceMs - affAudioOffsetMs + effDeviceOffset;
        }

        public void Reset(double initialChartTimeMs, double playbackRate)
        {
            _chartTimeMs = initialChartTimeMs;
            _playbackRate = Math.Max(0.25, Math.Min(2.0, playbackRate));
            ResetSyncWindow();
        }

        public void ResetSyncWindow()
        {
            _syncWindowStarted = false;
            _windowStartWallMs = 0.0;
            _nextPollWallMs = 0.0;
            _pendingCorrectionMs = 0.0;
            PollSampleCount = 0;
        }

        public void SetPlaybackRate(double playbackRate)
        {
            _playbackRate = Math.Max(0.25, Math.Min(2.0, playbackRate));
        }

        /// <summary>
        /// Advances the monotonic chart clock by one display frame and optionally samples audio drift
        /// inside the 3000ms post-seek / post-lead-in convergence window.
        /// Guarantees strict monotonic forward progress (never moves backward).
        /// </summary>
        public double AdvanceFrame(
            double deltaWallMs,
            double wallClockMs,
            bool audioAvailable,
            Func<double> sampleAudioChartMs)
        {
            double clampedDt = Math.Max(0.0, Math.Min(MaxFrameAdvanceMs, deltaWallMs));
            double baseAdvance = clampedDt * _playbackRate;

            if (audioAvailable && sampleAudioChartMs != null)
            {
                if (!_syncWindowStarted || wallClockMs < _windowStartWallMs)
                {
                    _syncWindowStarted = true;
                    _windowStartWallMs = wallClockMs;
                    _nextPollWallMs = wallClockMs;
                    _pendingCorrectionMs = 0.0;
                }

                bool withinWindow = (wallClockMs - _windowStartWallMs) < SyncWindowMs;
                if (withinWindow && wallClockMs >= _nextPollWallMs)
                {
                    _nextPollWallMs = wallClockMs + PollIntervalMs;
                    PollSampleCount++;

                    double audioChartMs = sampleAudioChartMs();
                    double error = audioChartMs - _chartTimeMs;
                    double maxAllowedDrift = Math.Max(120.0, 250.0 * _playbackRate);
                    if (Math.Abs(error) > maxAllowedDrift)
                    {
                        // Stale async seek report; ignore rather than snapping
                        _pendingCorrectionMs = 0.0;
                    }
                    else
                    {
                        double deadband = 24.0 * _playbackRate;
                        if (error > deadband) _pendingCorrectionMs = error - deadband;
                        else if (error < -deadband) _pendingCorrectionMs = error + deadband;
                        else _pendingCorrectionMs = 0.0;
                    }
                }
            }

            // Slew at most 8% of forward motion (preserves >= 92% forward motion, strictly monotonic!)
            double maxCorrection = baseAdvance * SlewSlopeFactor;
            double correction = Math.Max(-maxCorrection, Math.Min(maxCorrection, _pendingCorrectionMs));
            _pendingCorrectionMs -= correction;

            double step = Math.Max(0.0, baseAdvance + correction);
            _chartTimeMs += step;
            return _chartTimeMs;
        }
    }
}
