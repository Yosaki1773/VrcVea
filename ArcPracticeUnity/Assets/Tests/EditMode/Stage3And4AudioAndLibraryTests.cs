using System;
using System.IO;
using System.Threading.Tasks;
using ArcPractice.Audio;
using ArcPractice.Library;
using ArcPractice.UI;
using NUnit.Framework;
using UnityEngine;

namespace ArcPractice.Tests
{
    public sealed class Stage3And4AudioAndLibraryTests
    {
        [Test]
        public void HighRefreshClock_EnforcesMonotonic8PercentSlewAndBaselineOffset()
        {
            // Original-speed baseline offset scaling: round((base + hw) * rate), AFF AudioOffset unscaled
            Assert.AreEqual(25.0, HighRefreshClock.ComputeEffectiveDeviceOffsetMs(50.0, 0.0, 0.50), 1e-6);
            Assert.AreEqual(75.0, HighRefreshClock.ComputeEffectiveDeviceOffsetMs(50.0, 0.0, 1.50), 1e-6);
            Assert.AreEqual(
                1000.0 + (-1256) - 75.0,
                HighRefreshClock.ChartTimeToAudioSourceMs(1000.0, -1256, 50.0, 0.0, 1.50),
                1e-6);

            // Monotonicity, 32ms polling, 24*rate deadband, max(120,250*rate) rejection, 8% slew
            var clock = new HighRefreshClock();
            clock.Reset(1000.0, 1.0);
            double prev = clock.ChartTimeMs;

            // Simulate 120Hz frames (8.333ms) with audio ahead by 80ms (outside 24ms deadband, inside 250ms cutoff)
            for (int f = 0; f < 120; f++)
            {
                double wall = f * 8.333333;
                double next = clock.AdvanceFrame(8.333333, wall, true, () => clock.ChartTimeMs + 80.0);
                Assert.GreaterOrEqual(next, prev, "HighRefreshClock must never move backward.");
                double step = next - prev;
                Assert.LessOrEqual(step, 8.333333 * 1.08 + 1e-4, "Slew must not exceed +8% of frame advance.");
                prev = next;
            }
            Assert.Greater(clock.PollSampleCount, 10);
            Assert.Less(clock.PollSampleCount, 40, "Must poll at most once per 32ms.");

            // Stale audio jump > max(120, 250 * 1.5) = 375ms must be rejected
            var fastClock = new HighRefreshClock();
            fastClock.Reset(5000.0, 1.5);
            double before = fastClock.ChartTimeMs;
            double after = fastClock.AdvanceFrame(10.0, 0.0, true, () => 6000.0);
            Assert.AreEqual(before + 15.0, after, 1e-4, "Stale seek jump > 250*rate must be ignored.");
        }

        [Test]
        public void PracticeTransport_Computes3SecondAbsoluteWallLeadInAndBoundaries()
        {
            var transport = new PracticeTransport();
            transport.InitializeForChart(120000.0);

            Assert.IsTrue(transport.ApplyPracticeSettings(30000.0, 60000.0, loopEnabled: true));
            Assert.IsTrue(transport.HasPendingLeadInResume);

            // Absolute 3.000s wall-clock lead-in scales chart pre-roll by playbackRate
            Assert.AreEqual(27000.0, transport.ComputeLeadInChartTimeMs(1.00), 1e-6);
            Assert.AreEqual(28500.0, transport.ComputeLeadInChartTimeMs(0.50), 1e-6);
            Assert.AreEqual(25500.0, transport.ComputeLeadInChartTimeMs(1.50), 1e-6);

            transport.ConsumePendingLeadInResume();
            Assert.IsFalse(transport.HasPendingLeadInResume);

            Assert.AreEqual(PracticeSegmentBoundaryAction.None, transport.EvaluateBoundary(59999.0));
            Assert.AreEqual(PracticeSegmentBoundaryAction.LoopToStartLeadIn, transport.EvaluateBoundary(60000.0));
            Assert.AreEqual(1, transport.CompletedLoopCount);

            // Non-loop pauses cleanly at B
            Assert.IsTrue(transport.ApplyPracticeSettings(10000.0, 20000.0, loopEnabled: false));
            Assert.AreEqual(PracticeSegmentBoundaryAction.PauseAtEndBoundary, transport.EvaluateBoundary(20000.0));

            // Waveform cursor scrub + Apply preserves exact scrubbed time point (bug regression check!)
            Assert.IsTrue(transport.ApplyPracticeSettings(0.0, 120000.0, loopEnabled: false, enablePractice: true, resumeStartMs: 74500.0));
            Assert.AreEqual(74500.0, transport.ActiveResumeStartMs, 1e-6);
            Assert.AreEqual(74500.0, transport.CurrentLeadInTargetMs, 1e-6);
            Assert.AreEqual(71500.0, transport.ComputeLeadInForTargetMs(transport.ActiveResumeStartMs, 1.0), 1e-6);
            Assert.AreEqual(73000.0, transport.ComputeLeadInForTargetMs(transport.ActiveResumeStartMs, 0.5), 1e-6);

            // Scrubbing past B automatically expands B to chart end so playback does not stall on frame 1
            Assert.IsTrue(transport.ApplyPracticeSettings(10000.0, 30000.0, loopEnabled: true, enablePractice: true, resumeStartMs: 85000.0));
            Assert.AreEqual(85000.0, transport.ActiveResumeStartMs, 1e-6);
            Assert.AreEqual(120000.0, transport.SegmentEndMs, 1e-6);

            // Time parser checks
            Assert.IsTrue(GameplayPauseAndPracticeOverlay.TryParseTimeMs("1:23.456", out double parsed1));
            Assert.AreEqual(83456.0, parsed1, 1e-3);
            Assert.IsTrue(GameplayPauseAndPracticeOverlay.TryParseTimeMs("42.5", out double parsed2));
            Assert.AreEqual(42500.0, parsed2, 1e-3);
            Assert.IsFalse(GameplayPauseAndPracticeOverlay.TryParseTimeMs("1:75.0", out _));
        }

        [Test]
        public void SpeedAudioCache_AndWaveformExtractor_RenderFloat32WavAnd1536Buckets()
        {
            const int sr = 44100;
            const int ch = 2;
            int frames = sr; // 1.0 second stereo 440Hz sine
            var pcm = new float[frames * ch];
            for (int f = 0; f < frames; f++)
            {
                float s = Mathf.Sin(2f * Mathf.PI * 440f * f / sr) * 0.5f;
                pcm[f * 2] = s;
                pcm[f * 2 + 1] = s;
            }

            // 1. Waveform 1,536-bucket extraction with AudioOffset
            float[] peaks = AudioWaveformExtractor.ExtractFromInterleavedPcm(pcm, sr, ch, audioOffsetMs: 0, chartDurationMs: 1000.0);
            Assert.AreEqual(1536, peaks.Length);
            Assert.Greater(peaks[768], 0.4f);

            string tempCache = Path.Combine(Path.GetTempPath(), "arc_speed_cache_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new SpeedAudioCache(tempCache, maxCacheBytes: 32L * 1024L * 1024L);

                // 2. 1.00x passthrough returns immediately without DSP file
                var passRes = cache.PrepareWavFileAsync("dummy.ogg", pcm, sr, ch, rateCenti: 100, preservePitch: true).GetAwaiter().GetResult();
                Assert.IsTrue(passRes.IsPassthrough);

                // 3. 1.50x 64-tap Blackman Sinc varispeed
                var vsRes = cache.PrepareWavFileAsync("dummy.ogg", pcm, sr, ch, rateCenti: 150, preservePitch: false).GetAwaiter().GetResult();
                Assert.IsFalse(vsRes.IsPassthrough);
                Assert.IsTrue(File.Exists(vsRes.CachedWavPath));
                Assert.AreEqual((int)Math.Round(frames / 1.5), vsRes.TotalFrames, 16);
                Assert.IsTrue(NativeAudioBridge.TryReadWavPcm(vsRes.CachedWavPath, out float[] readBack, out int outSr, out int outCh));
                Assert.AreEqual(sr, outSr);
                Assert.AreEqual(ch, outCh);
                Assert.Greater(readBack.Length, 0);

                // 4. <0.50x two-stage pitch-preserving cascade (0.40x)
                var slowRes = cache.PrepareWavFileAsync("dummy.ogg", pcm, sr, ch, rateCenti: 40, preservePitch: true).GetAwaiter().GetResult();
                Assert.IsTrue(File.Exists(slowRes.CachedWavPath));
                Assert.AreEqual((int)Math.Round(frames / 0.40), slowRes.TotalFrames, 64);
            }
            finally
            {
                if (Directory.Exists(tempCache)) Directory.Delete(tempCache, true);
            }
        }

        [Test]
        public void PackCoverManager_Generates403x717DefaultAndCropsCustomCover()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "arc_pack_cover_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                var mgr = new PackCoverManager(tempDir);
                string defPath = mgr.EnsureDefaultCover("test_pack", "Test Pack");
                Assert.IsTrue(File.Exists(defPath));

                var defTex = new Texture2D(2, 2);
                Assert.IsTrue(defTex.LoadImage(File.ReadAllBytes(defPath)));
                Assert.AreEqual(403, defTex.width);
                Assert.AreEqual(717, defTex.height);
                UnityEngine.Object.DestroyImmediate(defTex);

                // Import a wide 800x400 custom PNG -> must Aspect-Fill center crop to exact 403x717
                var wideTex = new Texture2D(800, 400, TextureFormat.RGBA32, false);
                byte[] widePng = wideTex.EncodeToPNG();
                UnityEngine.Object.DestroyImmediate(wideTex);

                string customName = mgr.ImportCustomCover("test_pack", widePng);
                string customPath = Path.Combine(tempDir, customName);
                Assert.IsTrue(File.Exists(customPath));

                var outTex = new Texture2D(2, 2);
                Assert.IsTrue(outTex.LoadImage(File.ReadAllBytes(customPath)));
                Assert.AreEqual(403, outTex.width);
                Assert.AreEqual(717, outTex.height);
                UnityEngine.Object.DestroyImmediate(outTex);

                // Minimal JPEG APP1 EXIF Orientation = 6 (90 CW) parser check
                byte[] fakeExifJpeg =
                {
                    0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x22,
                    (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
                    (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
                    0x01, 0x00,
                    0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00,
                    0x00, 0x00, 0x00, 0x00, 0xFF, 0xD9
                };
                Assert.AreEqual(6, PackCoverManager.ReadJpegExifOrientation(fakeExifJpeg));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void LibraryRepository_TogglePinSongPersistsAndSupportsUndo()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "arc_pin_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                var repo = new LibraryRepository(tempDir);
                var song = new SongEntry(
                    "test_pin_song",
                    new System.Collections.Generic.Dictionary<string, string> { ["en"] = "Pin Song" },
                    "Artist");
                repo.UpsertSong(song);
                Assert.IsFalse(repo.Songlist.Songs[0].IsPinned);

                Assert.IsTrue(repo.TogglePinSong("test_pin_song"));
                Assert.IsTrue(repo.Songlist.Songs[0].IsPinned);

                // Reload from disk to verify arc_pinned persistence
                var reloaded = new LibraryRepository(tempDir);
                Assert.IsTrue(reloaded.Songlist.Songs[0].IsPinned);

                // Atomic Undo reverts pin state cleanly
                repo.UndoLastChange();
                Assert.IsFalse(repo.Songlist.Songs[0].IsPinned);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
