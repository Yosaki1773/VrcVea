using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ArcPractice.Audio
{
    public sealed class CachedSpeedAudioResult
    {
        public bool IsPassthrough;
        public string CachedWavPath;
        public AudioClip Clip;
        public int SampleRate;
        public int Channels;
        public int TotalFrames;
        public double PlaybackRate;
        public bool PreservePitch;
    }

    /// <summary>
    /// 32-bit IEEE Float PCM speed-shifted audio disk cache with LRU eviction:
    /// - 1.00x: direct lossless passthrough (zero DSP overhead).
    /// - Non-1.00x: deterministic SHA-256 cache key (source fingerprint + rateCenti + preservePitch),
    ///   rendered asynchronously on a background thread via native Signalsmith Stretch 1.3.2 (iOS)
    ///   or managed DSP fallback (Editor/Desktop), persisted as 32-bit Float WAV.
    /// </summary>
    public sealed class SpeedAudioCache
    {
        public readonly string CacheDirectory;
        public readonly long MaxCacheBytes;

        public SpeedAudioCache(string cacheDirectory, long maxCacheBytes = 512L * 1024L * 1024L)
        {
            CacheDirectory = cacheDirectory;
            MaxCacheBytes = Math.Max(16L * 1024L * 1024L, maxCacheBytes);
            Directory.CreateDirectory(CacheDirectory);
        }

        public string ComputeCacheFilePath(string sourceAudioPath, int rateCenti, bool preservePitch)
        {
            long size = 0;
            long mtimeTicks = 0;
            if (!string.IsNullOrEmpty(sourceAudioPath) && File.Exists(sourceAudioPath))
            {
                var fi = new FileInfo(sourceAudioPath);
                size = fi.Length;
                mtimeTicks = fi.LastWriteTimeUtc.Ticks;
            }
            string rawKey = $"{sourceAudioPath}|{size}|{mtimeTicks}|r={rateCenti}|p={(preservePitch ? 1 : 0)}|v2";
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(rawKey));
                var sb = new StringBuilder(32);
                for (int i = 0; i < 16; i++) sb.Append(hash[i].ToString("x2"));
                return Path.Combine(CacheDirectory, $"{sb}_{rateCenti}_{(preservePitch ? "pp" : "vs")}.wav");
            }
        }

        /// <summary>
        /// Renders or retrieves the cached Float32 WAV on a worker thread (no Unity API calls inside).
        /// For rateCenti == 100, returns immediately with IsPassthrough = true.
        /// </summary>
        public Task<CachedSpeedAudioResult> PrepareWavFileAsync(
            string sourceAudioPath,
            float[] decodedSourcePcm,
            int sourceSampleRate,
            int sourceChannels,
            int rateCenti,
            bool preservePitch,
            Action<float> progressCallback = null,
            CancellationToken cancellationToken = default)
        {
            double rate = Math.Max(0.25, Math.Min(2.0, rateCenti / 100.0));
            if (rateCenti == 100)
            {
                progressCallback?.Invoke(1f);
                return Task.FromResult(new CachedSpeedAudioResult
                {
                    IsPassthrough = true,
                    PlaybackRate = 1.0,
                    PreservePitch = preservePitch,
                    SampleRate = sourceSampleRate,
                    Channels = sourceChannels,
                    TotalFrames = sourceChannels > 0 && decodedSourcePcm != null ? decodedSourcePcm.Length / sourceChannels : 0
                });
            }

            string targetWav = ComputeCacheFilePath(sourceAudioPath, rateCenti, preservePitch);
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (File.Exists(targetWav) && new FileInfo(targetWav).Length > 44)
                {
                    try { File.SetLastAccessTimeUtc(targetWav, DateTime.UtcNow); } catch { }
                    if (NativeAudioBridge.TryReadWavPcm(targetWav, out float[] existing, out int sr, out int ch))
                    {
                        progressCallback?.Invoke(1f);
                        return new CachedSpeedAudioResult
                        {
                            IsPassthrough = false,
                            CachedWavPath = targetWav,
                            SampleRate = sr,
                            Channels = ch,
                            TotalFrames = existing.Length / Math.Max(1, ch),
                            PlaybackRate = rate,
                            PreservePitch = preservePitch
                        };
                    }
                }

                // Prefer native Signalsmith Stretch / stb_vorbis pipeline when available (iOS __Internal / Desktop DLL)
                if (!string.IsNullOrEmpty(sourceAudioPath)
                    && sourceAudioPath.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)
                    && NativeAudioBridge.TryNativeRenderOggToFloatWav(
                        sourceAudioPath, targetWav, rate, preservePitch,
                        out int natSr, out int natCh, out long natFrames))
                {
                    EvictLruIfNeeded(targetWav);
                    progressCallback?.Invoke(1f);
                    return new CachedSpeedAudioResult
                    {
                        IsPassthrough = false,
                        CachedWavPath = targetWav,
                        SampleRate = natSr,
                        Channels = natCh,
                        TotalFrames = (int)Math.Min(int.MaxValue, natFrames),
                        PlaybackRate = rate,
                        PreservePitch = preservePitch
                    };
                }

                cancellationToken.ThrowIfCancellationRequested();

                // Managed Float32 DSP fallback (64-tap Blackman Sinc or WSOLA with <0.50x cascade)
                if (decodedSourcePcm == null || decodedSourcePcm.Length == 0 || sourceSampleRate < 8000 || sourceChannels < 1)
                    throw new InvalidOperationException("Source PCM not available for managed speed rendering.");

                float[] rendered = NativeAudioBridge.RenderManagedPcm(
                    decodedSourcePcm, sourceSampleRate, sourceChannels, rate, preservePitch, progressCallback);

                cancellationToken.ThrowIfCancellationRequested();

                NativeAudioBridge.WriteFloat32Wav(targetWav, rendered, sourceSampleRate, sourceChannels);
                EvictLruIfNeeded(targetWav);

                return new CachedSpeedAudioResult
                {
                    IsPassthrough = false,
                    CachedWavPath = targetWav,
                    SampleRate = sourceSampleRate,
                    Channels = sourceChannels,
                    TotalFrames = rendered.Length / sourceChannels,
                    PlaybackRate = rate,
                    PreservePitch = preservePitch
                };
            }, cancellationToken);
        }

        /// <summary>
        /// Main-thread helper that loads a rendered Float32 WAV cache file into a ready-to-play AudioClip.
        /// </summary>
        public static AudioClip LoadCachedWavAsAudioClip(string wavPath, string clipName)
        {
            if (!NativeAudioBridge.TryReadWavPcm(wavPath, out float[] pcm, out int sr, out int ch))
                return null;
            int frames = pcm.Length / Math.Max(1, ch);
            if (frames <= 0) return null;
            var clip = AudioClip.Create(clipName, frames, ch, sr, stream: false);
            clip.SetData(pcm, 0);
            return clip;
        }

        public void EvictLruIfNeeded(string protectPath = null)
        {
            try
            {
                if (!Directory.Exists(CacheDirectory)) return;
                var files = new List<FileInfo>(new DirectoryInfo(CacheDirectory).GetFiles("*.wav"));
                long total = 0;
                for (int i = 0; i < files.Count; i++) total += files[i].Length;
                if (total <= MaxCacheBytes) return;

                files.Sort((a, b) => a.LastAccessTimeUtc.CompareTo(b.LastAccessTimeUtc));
                for (int i = 0; i < files.Count && total > MaxCacheBytes; i++)
                {
                    if (!string.IsNullOrEmpty(protectPath)
                        && string.Equals(files[i].FullName, protectPath, StringComparison.OrdinalIgnoreCase))
                        continue;
                    long len = files[i].Length;
                    try
                    {
                        files[i].Delete();
                        total -= len;
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}
