using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ArcPractice.Gameplay3D
{
    /// <summary>
    /// Synchronously loads and caches runtime skin PNG/JPG textures and uncompressed PCM WAV clips
    /// from StreamingAssets/BundledSkinAssets, persistentDataPath/SkinAssets, or song folders.
    /// </summary>
    public sealed class SkinTextureLoader : IDisposable
    {
        private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private Texture2D _whiteFallback;

        public Texture2D WhiteFallback
        {
            get
            {
                if (_whiteFallback == null)
                {
                    _whiteFallback = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    _whiteFallback.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                    _whiteFallback.Apply(false, true);
                }
                return _whiteFallback;
            }
        }

        public Texture2D LoadTexture(string filePath, TextureWrapMode wrapMode = TextureWrapMode.Clamp, bool mipChain = false)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return null;

            string key = $"{filePath}|{(int)wrapMode}|{(mipChain ? 1 : 0)}";
            if (_textures.TryGetValue(key, out var cached) && cached != null)
                return cached;

            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain, linear: false);
                if (!tex.LoadImage(bytes, markNonReadable: false))
                {
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                tex.name = Path.GetFileName(filePath);
                tex.wrapMode = wrapMode;
                tex.filterMode = FilterMode.Bilinear;
                tex.anisoLevel = mipChain ? 4 : 1;
                tex.Apply(updateMipmaps: mipChain, makeNoLongerReadable: true);
                _textures[key] = tex;
                return tex;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SkinTextureLoader] Failed to load texture '{filePath}': {ex.Message}");
                return null;
            }
        }

        public Sprite LoadSprite(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return null;
            if (_sprites.TryGetValue(filePath, out var cached) && cached != null)
                return cached;

            var tex = LoadTexture(filePath, TextureWrapMode.Clamp, mipChain: false);
            if (tex == null) return null;

            var sprite = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                100f);
            sprite.name = Path.GetFileNameWithoutExtension(filePath);
            _sprites[filePath] = sprite;
            return sprite;
        }

        /// <summary>Loads PCM 16-bit, 24-bit, or IEEE 32-bit float WAV files synchronously into an AudioClip.</summary>
        public AudioClip LoadWavClip(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return null;

            if (_clips.TryGetValue(filePath, out var cached) && cached != null)
                return cached;

            try
            {
                byte[] data = File.ReadAllBytes(filePath);
                var clip = ParseWavToClip(data, Path.GetFileNameWithoutExtension(filePath));
                if (clip != null)
                    _clips[filePath] = clip;
                return clip;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SkinTextureLoader] Failed to load WAV '{filePath}': {ex.Message}");
                return null;
            }
        }

        public static AudioClip ParseWavToClip(byte[] data, string clipName)
        {
            if (data == null || data.Length < 44) return null;
            if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F') return null;
            if (data[8] != 'W' || data[9] != 'A' || data[10] != 'V' || data[11] != 'E') return null;

            int audioFormat = 1;
            int channels = 0;
            int sampleRate = 0;
            int bitsPerSample = 0;
            int dataOffset = -1;
            int dataSize = 0;

            int pos = 12;
            while (pos + 8 <= data.Length)
            {
                string chunkId = System.Text.Encoding.ASCII.GetString(data, pos, 4);
                int chunkSize = BitConverter.ToInt32(data, pos + 4);
                pos += 8;
                if (chunkSize < 0 || pos + chunkSize > data.Length) break;

                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    audioFormat = BitConverter.ToUInt16(data, pos);
                    channels = BitConverter.ToUInt16(data, pos + 2);
                    sampleRate = BitConverter.ToInt32(data, pos + 4);
                    bitsPerSample = BitConverter.ToUInt16(data, pos + 14);
                }
                else if (chunkId == "data")
                {
                    dataOffset = pos;
                    dataSize = chunkSize;
                    break;
                }

                pos += chunkSize + (chunkSize & 1);
            }

            if (dataOffset < 0 || channels <= 0 || sampleRate <= 0 || bitsPerSample <= 0)
                return null;

            int bytesPerSample = bitsPerSample / 8;
            int totalSamples = dataSize / bytesPerSample;
            int frameCount = totalSamples / channels;
            if (frameCount <= 0) return null;

            float[] samples = new float[frameCount * channels];
            if (audioFormat == 1 && bitsPerSample == 16)
            {
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = BitConverter.ToInt16(data, dataOffset + i * 2) / 32768f;
            }
            else if (audioFormat == 1 && bitsPerSample == 24)
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    int o = dataOffset + i * 3;
                    int val = data[o] | (data[o + 1] << 8) | ((sbyte)data[o + 2] << 16);
                    samples[i] = val / 8388608f;
                }
            }
            else if (audioFormat == 3 && bitsPerSample == 32)
            {
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = BitConverter.ToSingle(data, dataOffset + i * 4);
            }
            else if (audioFormat == 1 && bitsPerSample == 8)
            {
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = (data[dataOffset + i] - 128) / 128f;
            }
            else
            {
                return null;
            }

            var clip = AudioClip.Create(clipName, frameCount, channels, sampleRate, stream: false);
            clip.SetData(samples, 0);
            return clip;
        }

        public void Dispose()
        {
            foreach (var sp in _sprites.Values)
                if (sp != null) UnityEngine.Object.Destroy(sp);
            _sprites.Clear();

            foreach (var tex in _textures.Values)
                if (tex != null) UnityEngine.Object.Destroy(tex);
            _textures.Clear();

            foreach (var clip in _clips.Values)
                if (clip != null) UnityEngine.Object.Destroy(clip);
            _clips.Clear();

            if (_whiteFallback != null)
            {
                UnityEngine.Object.Destroy(_whiteFallback);
                _whiteFallback = null;
            }
        }
    }
}
