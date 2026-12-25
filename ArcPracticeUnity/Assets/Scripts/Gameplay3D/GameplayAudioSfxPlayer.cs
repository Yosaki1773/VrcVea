using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ArcPractice.Audio;
using ArcPractice.Chart;
using ArcPractice.Library;
using UnityEngine;
using UnityEngine.Networking;

namespace ArcPractice.Gameplay3D
{
    /// <summary>
    /// Plays authentic WAV hit SFX (tap.wav, arc.wav, custom arc fx, shutter &amp; result audio)
    /// and Stage-3 music playback:
    /// - 1.00x: lossless original AudioClip passthrough (zero DSP overhead).
    /// - Non-1.00x: pre-rendered high-quality Float32 WAV speed clip played at pitch = 1.0
    ///   (mapping clipTimeSec &lt;-&gt; sourceAudioSec via ActiveClipRate).
    /// Hold &amp; Arc continuous ticks are strictly silent and never emit audio triggers.
    /// </summary>
    public sealed class GameplayAudioSfxPlayer
    {
        private readonly AudioSource _musicSource;
        private readonly AudioSource _sfxSource;
        private readonly Dictionary<string, AudioClip> _customClipCache = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);

        private AudioClip _tapClip;
        private AudioClip _arcClip;
        private AudioClip _songConfirmClip;
        private AudioClip _shutterCloseClip;
        private AudioClip _shutterOpenClip;
        private AudioClip _trackPureClip;
        private AudioClip _trackClearClip;
        private AudioClip _gradeAppearClip;

        private AudioClip _originalSongClip;
        private AudioClip _speedSongClip;
        private float[] _originalPcm;
        private int _originalSampleRate;
        private int _originalChannels;
        private double _activeClipRate = 1.0;
        private bool _usingSpeedClip;

        private const double HitSoundDeduplicationSeconds = 0.010;
        private double _lastTapSoundTime = double.NegativeInfinity;
        private double _lastArcSoundTime = double.NegativeInfinity;

        public bool IsMusicReady => ActiveMusicClip != null;
        public bool IsMusicPlaying => _musicSource != null && _musicSource.isPlaying;
        public AudioClip ActiveMusicClip => _usingSpeedClip && _speedSongClip != null ? _speedSongClip : _originalSongClip;
        public double ActiveClipRate => _usingSpeedClip && _speedSongClip != null ? _activeClipRate : 1.0;

        public float[] OriginalPcm => _originalPcm;
        public int OriginalSampleRate => _originalSampleRate;
        public int OriginalChannels => _originalChannels;

        /// <summary>Current playback position expressed in 1.00x source audio seconds.</summary>
        public double SourceAudioTimeSec
        {
            get
            {
                var clip = ActiveMusicClip;
                if (_musicSource == null || clip == null) return 0.0;
                return _musicSource.time * ActiveClipRate;
            }
        }

        public float MusicTimeSec => (float)SourceAudioTimeSec;
        public float MusicLengthSec => _originalSongClip != null ? _originalSongClip.length : 0f;

        public float SfxVolume { get; set; } = 0.78f;
        public float MusicVolume { get; set; } = 0.85f;

        public GameplayAudioSfxPlayer(GameObject host)
        {
            _musicSource = host.AddComponent<AudioSource>();
            _musicSource.playOnAwake = false;
            _musicSource.loop = false;
            _musicSource.spatialBlend = 0f;

            _sfxSource = host.AddComponent<AudioSource>();
            _sfxSource.playOnAwake = false;
            _sfxSource.loop = false;
            _sfxSource.spatialBlend = 0f;
        }

        public void LoadSkinSfx(ResolvedGameplaySkin skin, SkinTextureLoader loader)
        {
            _tapClip = loader.LoadWavClip(skin.TapAudioPath);
            _arcClip = loader.LoadWavClip(skin.ArcAudioPath);
            _songConfirmClip = loader.LoadWavClip(skin.SongConfirmAudioPath);
            _shutterCloseClip = loader.LoadWavClip(skin.ShutterCloseAudioPath);
            _shutterOpenClip = loader.LoadWavClip(skin.ShutterOpenAudioPath);
            _trackPureClip = loader.LoadWavClip(skin.TrackPureAudioPath);
            _trackClearClip = loader.LoadWavClip(skin.TrackClearAudioPath);
            _gradeAppearClip = loader.LoadWavClip(skin.GradeAppearAudioPath);
        }

        public IEnumerator LoadSongMusicCoroutine(string audioFilePath, Action<bool> onComplete = null)
        {
            StopMusic();
            ClearSpeedClip();
            if (_originalSongClip != null)
            {
                UnityEngine.Object.Destroy(_originalSongClip);
                _originalSongClip = null;
            }
            _originalPcm = null;
            _originalSampleRate = 0;
            _originalChannels = 0;

            if (string.IsNullOrEmpty(audioFilePath) || !File.Exists(audioFilePath))
            {
                onComplete?.Invoke(false);
                yield break;
            }

            AudioType audioType = ResolveAudioType(audioFilePath);
#if UNITY_IOS && !UNITY_EDITOR
            // iOS UnityWebRequestMultimedia does not natively decode Ogg Vorbis; use bundled stb_vorbis lossless passthrough.
            if (audioType == AudioType.OGGVORBIS && NativeAudioBridge.HasNativeSignalsmith)
            {
                yield return LoadOggViaNativeVorbisCoroutine(audioFilePath, onComplete);
                yield break;
            }
#endif
            string uri = new Uri(Path.GetFullPath(audioFilePath)).AbsoluteUri;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, audioType))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    if (audioType == AudioType.OGGVORBIS && NativeAudioBridge.HasNativeSignalsmith)
                    {
                        yield return LoadOggViaNativeVorbisCoroutine(audioFilePath, onComplete);
                        yield break;
                    }
                    Debug.LogWarning($"[GameplayAudioSfxPlayer] Failed to load music '{audioFilePath}': {req.error}");
                    onComplete?.Invoke(false);
                    yield break;
                }

                _originalSongClip = DownloadHandlerAudioClip.GetContent(req);
                if (_originalSongClip != null)
                {
                    _originalSongClip.name = Path.GetFileNameWithoutExtension(audioFilePath);
                    _originalSampleRate = _originalSongClip.frequency;
                    _originalChannels = _originalSongClip.channels;
                    int totalSamples = _originalSongClip.samples * _originalSongClip.channels;
                    if (totalSamples > 0)
                    {
                        try
                        {
                            _originalPcm = new float[totalSamples];
                            if (!_originalSongClip.GetData(_originalPcm, 0))
                                _originalPcm = null;
                        }
                        catch
                        {
                            _originalPcm = null;
                        }
                    }

                    _musicSource.clip = _originalSongClip;
                    _musicSource.volume = MusicVolume;
                    _musicSource.pitch = 1f;
                    onComplete?.Invoke(true);
                }
                else
                {
                    onComplete?.Invoke(false);
                }
            }
        }

        public void UseOriginalPassthrough()
        {
            ClearSpeedClip();
            _usingSpeedClip = false;
            _activeClipRate = 1.0;
            if (_musicSource != null && _originalSongClip != null)
            {
                _musicSource.clip = _originalSongClip;
                _musicSource.pitch = 1f;
            }
        }

        public void SetPreRenderedSpeedClip(AudioClip speedClip, double renderedRate)
        {
            ClearSpeedClip();
            if (speedClip == null)
            {
                UseOriginalPassthrough();
                return;
            }
            _speedSongClip = speedClip;
            _activeClipRate = Math.Max(0.25, Math.Min(2.0, renderedRate));
            _usingSpeedClip = true;
            if (_musicSource != null)
            {
                _musicSource.clip = _speedSongClip;
                _musicSource.pitch = 1f;
            }
        }

        private void ClearSpeedClip()
        {
            if (_speedSongClip != null)
            {
                if (_musicSource != null && _musicSource.clip == _speedSongClip)
                    _musicSource.clip = _originalSongClip;
                UnityEngine.Object.Destroy(_speedSongClip);
                _speedSongClip = null;
            }
            _usingSpeedClip = false;
            _activeClipRate = 1.0;
        }

        /// <summary>
        /// Plays music starting at a 1.00x source audio timestamp.
        /// When a pre-rendered speed clip is active, seeks to sourceSec / activeClipRate at pitch = 1.0.
        /// </summary>
        public void PlayMusicAt(double sourceAudioSec, float fallbackPitch = 1f)
        {
            var clip = ActiveMusicClip;
            if (clip == null || _musicSource == null) return;

            _musicSource.clip = clip;
            _musicSource.volume = MusicVolume;

            double clipSec;
            if (_usingSpeedClip && _speedSongClip != null)
            {
                _musicSource.pitch = 1f;
                clipSec = sourceAudioSec / _activeClipRate;
            }
            else
            {
                _musicSource.pitch = Mathf.Clamp(fallbackPitch, 0.25f, 2.0f);
                clipSec = sourceAudioSec;
            }

            if (clipSec >= clip.length - 0.02f)
            {
                _musicSource.Stop();
                return;
            }

            _musicSource.time = Mathf.Clamp((float)clipSec, 0f, Mathf.Max(0f, clip.length - 0.02f));
            _musicSource.Play();
        }

        public void SetMusicPitch(float pitch)
        {
            if (_musicSource == null) return;
            float target = (_usingSpeedClip && _speedSongClip != null)
                ? 1f
                : Mathf.Clamp(pitch, 0.25f, 2.0f);
            if (!Mathf.Approximately(_musicSource.pitch, target))
                _musicSource.pitch = target;
        }

        public void PauseMusic()
        {
            if (_musicSource != null && _musicSource.isPlaying)
                _musicSource.Pause();
        }

        public void ResumeMusic()
        {
            if (_musicSource != null && ActiveMusicClip != null && !_musicSource.isPlaying)
                _musicSource.UnPause();
        }

        public void StopMusic()
        {
            if (_musicSource != null)
                _musicSource.Stop();
        }

        public void ResetHitSoundDeduplication()
        {
            _lastTapSoundTime = double.NegativeInfinity;
            _lastArcSoundTime = double.NegativeInfinity;
        }

        public void PlayJudgmentTriggers(
            IReadOnlyList<JudgedSoundTrigger> triggers,
            AssetSkinManager skinManager,
            string songDirectory,
            SkinTextureLoader loader)
        {
            if (triggers == null || triggers.Count == 0 || _sfxSource == null) return;
            double now = Time.unscaledTimeAsDouble;

            for (int i = 0; i < triggers.Count; i++)
            {
                var tr = triggers[i];
                switch (tr.Kind)
                {
                    case SoundTriggerKind.Tap:
                        if (_tapClip != null && (now - _lastTapSoundTime) > HitSoundDeduplicationSeconds)
                        {
                            _sfxSource.PlayOneShot(_tapClip, SfxVolume);
                            _lastTapSoundTime = now;
                        }
                        break;
                    case SoundTriggerKind.SkyTap:
                        if (_arcClip != null && (now - _lastArcSoundTime) > HitSoundDeduplicationSeconds)
                        {
                            _sfxSource.PlayOneShot(_arcClip, SfxVolume);
                            _lastArcSoundTime = now;
                        }
                        break;
                    case SoundTriggerKind.Custom:
                        AudioClip custom = ResolveCustomClip(tr.CustomClipName, skinManager, songDirectory, loader);
                        if (custom != null)
                        {
                            _sfxSource.PlayOneShot(custom, SfxVolume);
                        }
                        else if (_arcClip != null && (now - _lastArcSoundTime) > HitSoundDeduplicationSeconds)
                        {
                            _sfxSource.PlayOneShot(_arcClip, SfxVolume);
                            _lastArcSoundTime = now;
                        }
                        break;
                }
            }
        }

        public void PlaySongConfirm() => PlayOneShot(_songConfirmClip, 0.9f);
        public void PlayShutterClose() => PlayOneShot(_shutterCloseClip, 0.85f);
        public void PlayShutterOpen() => PlayOneShot(_shutterOpenClip, 0.85f);
        public void PlayTrackPure() => PlayOneShot(_trackPureClip, 0.95f);
        public void PlayTrackClear() => PlayOneShot(_trackClearClip, 0.95f);
        public void PlayGradeAppear() => PlayOneShot(_gradeAppearClip, 0.9f);

        private void PlayOneShot(AudioClip clip, float scale)
        {
            if (clip != null && _sfxSource != null)
                _sfxSource.PlayOneShot(clip, SfxVolume * scale);
        }

        private AudioClip ResolveCustomClip(string name, AssetSkinManager skinManager, string songDirectory, SkinTextureLoader loader)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_customClipCache.TryGetValue(name, out var cached)) return cached;
            string path = skinManager?.ResolveCustomArcSfx(name, songDirectory);
            var clip = !string.IsNullOrEmpty(path) ? loader.LoadWavClip(path) : null;
            _customClipCache[name] = clip;
            return clip;
        }

        private IEnumerator LoadOggViaNativeVorbisCoroutine(string oggPath, Action<bool> onComplete)
        {
            string tempWav = Path.Combine(
                Application.temporaryCachePath,
                $"arc_ogg_pass_{Guid.NewGuid():N}.wav");

            float[] decodedPcm = null;
            int sr = 0;
            int ch = 0;
            bool ok = false;

            var decodeTask = Task.Run(() =>
            {
                try
                {
                    if (NativeAudioBridge.TryNativeRenderOggToFloatWav(
                        oggPath, tempWav, 1.0, true,
                        out int natSr, out int natCh, out long natFrames)
                        && natFrames > 0
                        && NativeAudioBridge.TryReadWavPcm(tempWav, out float[] pcm, out int wavSr, out int wavCh)
                        && pcm != null && pcm.Length > 0)
                    {
                        decodedPcm = pcm;
                        sr = wavSr > 0 ? wavSr : natSr;
                        ch = wavCh > 0 ? wavCh : natCh;
                        ok = true;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameplayAudioSfxPlayer] Native stb_vorbis decode failed: {ex.Message}");
                }
                finally
                {
                    try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
                }
            });

            while (!decodeTask.IsCompleted)
                yield return null;

            if (!ok || decodedPcm == null || sr < 8000 || ch < 1)
            {
                Debug.LogWarning($"[GameplayAudioSfxPlayer] Native OGG decode produced no samples for '{oggPath}'");
                onComplete?.Invoke(false);
                yield break;
            }

            int frameCount = decodedPcm.Length / ch;
            _originalSongClip = AudioClip.Create(
                Path.GetFileNameWithoutExtension(oggPath),
                frameCount,
                ch,
                sr,
                false);
            _originalSongClip.SetData(decodedPcm, 0);
            _originalPcm = decodedPcm;
            _originalSampleRate = sr;
            _originalChannels = ch;
            _musicSource.clip = _originalSongClip;
            _musicSource.volume = MusicVolume;
            _musicSource.pitch = 1f;
            onComplete?.Invoke(true);
        }

        private static AudioType ResolveAudioType(string filePath)
        {
            switch (Path.GetExtension(filePath).ToLowerInvariant())
            {
                case ".ogg": return AudioType.OGGVORBIS;
                case ".wav": return AudioType.WAV;
                case ".mp3": return AudioType.MPEG;
                case ".aif":
                case ".aiff": return AudioType.AIFF;
                default: return AudioType.UNKNOWN;
            }
        }
    }
}
