using System;

namespace ArcPractice.Audio
{
    /// <summary>
    /// Extracts 1,536 real peak-amplitude waveform buckets aligned to chart time by AudioOffsetMs,
    /// matching Arcaea-practice-main PracticeTimeline.java (1,536 buckets, normalized 0..1).
    /// </summary>
    public static class AudioWaveformExtractor
    {
        public const int DefaultBucketCount = 1536;

        /// <summary>
        /// Extracts peak waveform buckets directly from interleaved Float32 PCM samples.
        /// Each frame maps to chartTimeMs = (frameIndex * 1000 / sampleRate) - audioOffsetMs
        /// (since audioTimeMs = chartTimeMs + audioOffsetMs).
        /// </summary>
        public static float[] ExtractFromInterleavedPcm(
            float[] interleavedPcm,
            int sampleRate,
            int channels,
            int audioOffsetMs,
            double chartDurationMs,
            int bucketCount = DefaultBucketCount)
        {
            if (bucketCount < 1) bucketCount = DefaultBucketCount;
            var peaks = new float[bucketCount];
            if (interleavedPcm == null || interleavedPcm.Length == 0 || sampleRate < 8000 || channels < 1)
                return peaks;

            int totalFrames = interleavedPcm.Length / channels;
            double audioDurMs = totalFrames * 1000.0 / sampleRate;
            double totalDurMs = Math.Max(1000.0, Math.Max(chartDurationMs, audioDurMs));
            double invSampleRateMs = 1000.0 / sampleRate;
            double binScale = bucketCount / totalDurMs;

            for (int f = 0; f < totalFrames; f++)
            {
                float peak = 0f;
                int baseIdx = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    float s = Math.Abs(interleavedPcm[baseIdx + c]);
                    if (s > peak) peak = s;
                }

                double chartMs = f * invSampleRateMs - audioOffsetMs;
                int bin = (int)Math.Floor(chartMs * binScale);
                if (bin >= 0 && bin < bucketCount && peak > peaks[bin])
                    peaks[bin] = peak;
            }

            // Gentle peak normalization so quiet songs still show legible waveform contours
            float maxPeak = 0f;
            for (int i = 0; i < bucketCount; i++)
                if (peaks[i] > maxPeak) maxPeak = peaks[i];

            if (maxPeak > 0.05f && maxPeak < 0.92f)
            {
                float gain = 0.92f / maxPeak;
                for (int i = 0; i < bucketCount; i++)
                    peaks[i] = Math.Min(1f, peaks[i] * gain);
            }

            return peaks;
        }

        /// <summary>
        /// Tries native Ogg Vorbis extraction first (iOS), falling back to PCM extraction when provided.
        /// </summary>
        public static float[] ExtractBestAvailable(
            string audioPath,
            float[] fallbackPcm,
            int sampleRate,
            int channels,
            int audioOffsetMs,
            double chartDurationMs,
            int bucketCount = DefaultBucketCount)
        {
            var peaks = new float[Math.Max(1, bucketCount)];
            if (!string.IsNullOrEmpty(audioPath)
                && audioPath.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)
                && NativeAudioBridge.TryNativeExtractWaveformOgg(audioPath, audioOffsetMs, chartDurationMs, peaks.Length, peaks))
            {
                return peaks;
            }

            return ExtractFromInterleavedPcm(fallbackPcm, sampleRate, channels, audioOffsetMs, chartDurationMs, peaks.Length);
        }
    }
}
