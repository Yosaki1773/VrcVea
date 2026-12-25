using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using ArcPractice.Audio;
using ArcPractice.Chart;
using ArcPractice.Library;
using ArcPractice.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace ArcPractice.Gameplay3D
{
    /// <summary>
    /// Stage 2 + Stage 3 + Stage 4 main gameplay orchestrator:
    /// - 3D 1/100 scale track, Affdata.Core notes &amp; sorted arcs, 3-layer hit VFX, authentic 3-zone HUD,
    ///   interlocking shutters (with zoom+fade opening card &amp; closing hold), Clear Banner, and Result Screen.
    /// - Stage 3: HighRefreshClock (32ms poll, 3000ms window, 24*rate deadband, 8% slew, original-speed baseline offset),
    ///   SpeedAudioCache (1.00x passthrough, Signalsmith Stretch / 64-tap Sinc Float32 WAV disk LRU cache),
    ///   1,536-bucket AudioWaveformExtractor, PracticeTransport (3.000s absolute wall-clock lead-in &amp; A-B loop),
    ///   and authentic PAUSED overlay -> bottom-right Practice button -> Practice Panel -> Apply returns to PAUSED -> Resume from lead-in.
    /// </summary>
    public sealed class PracticeGameplayController : MonoBehaviour
    {
        public enum PlaybackPhase
        {
            IdleInLibrary,
            OpeningShutterHold,
            OpeningCardFadeOut,
            OpeningShutterOpen,
            Playing,
            ClearBanner,
            ClosingShutter,
            ClosingShutterHold,
            ResultShutterOpen,
            Result
        }

        [Header("Default PlayMode Chart (Relative to Workspace Root)")]
        public string SonglistRelativePath = "songlist";
        public string SonglistSongId = "";
        public int DifficultyRatingClass = 2;
        public string ChartRelativePath = "- Rotaeno/rotaeno_vulcanus/2.aff";
        public string AudioRelativePath = "- Rotaeno/rotaeno_vulcanus/base.ogg";
        public string JacketRelativePath = "- Rotaeno/rotaeno_vulcanus/1080_base.jpg";
        public string SongTitle = "Vulcānus";
        public string SongArtist = "Team Grimoire vs Aoi";
        public string DifficultyLabel = "Future 10+";
        public string ChartDesigner = "Volution IV";
        public string JacketDesigner = "";
        public string BackgroundName = "vulcanus";
        public int SongSide = 0;
        public double ConfiguredBaseBpm = 0.0;

        [Header("Practice Controls")]
        public bool AutoPlay = true;
        [Range(1.0f, 6.5f)] public float BaseScrollSpeed = 4.5f;
        [Range(25, 200)] public int RateCenti = 100;
        public bool PreservePitch = true;
        public bool ScrollFollowsRate = false;
        public double UserBaseOffsetMs = 0.0;
        public double HardwareLatencyMs = 0.0;
        public bool SkipOpeningShutter = false;
        public double InitialStartTimeMs = 0.0;

        private Camera _mainCamera;
        private GameplayCameraRig _cameraRig;
        private SkinTextureLoader _loader;
        private AssetSkinManager _skinManager;
        private ThemeOverrideManager _themeOverrides;
        private ResolvedGameplaySkin _resolvedSkin;

        private TrackAndGuidesRenderer _trackRenderer;
        private NoteAndArcRenderer _noteRenderer;
        private HitVfxRenderer _vfxRenderer;
        private GameplayAudioSfxPlayer _audioPlayer;
        private GameplayHudAndOverlayController _hud;

        private ChartDocument _document;
        private ChartTimingEngine _timingEngine;
        private ChartStateReplayer _stateReplayer;
        private JudgmentEngine _judgmentEngine;
        private PlaybackSpeedConfig _speedConfig;
        private ChartTimelineModel _timelineModel;
        private float[] _waveformPeaks;

        private readonly HighRefreshClock _clock = new HighRefreshClock();
        private readonly PracticeTransport _transport = new PracticeTransport();
        private SpeedAudioCache _speedAudioCache;
        private CancellationTokenSource _renderCts;
        private Coroutine _applyPracticeCoroutine;
        private string _currentAudioPath;

        private string _songDirectory;
        private PlaybackPhase _phase = PlaybackPhase.OpeningShutterHold;
        private float _phaseElapsed;
        private bool _isPaused;
        private bool _isPreviewingInPracticePanel;
        private double _pausedBeforePanelMs;
        private bool _musicStartedForSegment;
        private double _chartTimeMs;
        private double _chartEndTimeMs;

        private readonly List<TouchContactSample> _touchBuffer = new List<TouchContactSample>(16);

        public event Action ExitToLibraryRequested;

        public AssetSkinManager SkinManager => _skinManager;
        public ThemeOverrideManager ThemeOverrides => _themeOverrides;
        public SkinTextureLoader TextureLoader => _loader;
        public GameplayHudAndOverlayController Hud => _hud;
        public PracticeTransport Transport => _transport;
        public HighRefreshClock Clock => _clock;
        public bool IsPaused => _isPaused;
        public bool HasLoadedChart => _document != null;

        private void Awake()
        {
            Application.targetFrameRate = 120;
            EnsureEventSystem();

            _mainCamera = Camera.main;
            if (_mainCamera == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                _mainCamera = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
            }
            _mainCamera.backgroundColor = Color.black;
            _cameraRig = new GameplayCameraRig(_mainCamera);

            _loader = new SkinTextureLoader();
            string bundledSkin = Path.Combine(Application.streamingAssetsPath, "BundledSkinAssets");
            string libRoot = Path.Combine(Application.persistentDataPath, "ArcPracticeLibrary");
            _skinManager = new AssetSkinManager(libRoot, SandboxBootstrap.SkinAssetsPath, bundledSkin);
            _themeOverrides = new ThemeOverrideManager(Path.Combine(libRoot, "ThemeOverrides"));
            _speedAudioCache = new SpeedAudioCache(Path.Combine(Application.persistentDataPath, "AudioCache"));

            _trackRenderer = new TrackAndGuidesRenderer(_loader);
            _noteRenderer = new NoteAndArcRenderer(_loader);
            _vfxRenderer = new HitVfxRenderer(_loader);
            _audioPlayer = new GameplayAudioSfxPlayer(gameObject);

            _hud = new GameplayHudAndOverlayController();
            _hud.Initialize(_mainCamera, _cameraRig, transform);
            _hud.PauseToggleRequested += OnPauseButtonClicked;
            _hud.ReplayRequested += RestartPlayback;
            _hud.ExitToLibraryRequested += HandleExitToLibrary;

            var pp = _hud.PauseAndPractice;
            pp.ResumeRequested += ResumeFromPause;
            pp.RetryRequested += RetryFromPause;
            pp.ExitToLibraryRequested += HandleExitToLibrary;
            pp.PracticePanelOpened += OpenPracticePanelFromPause;
            pp.PreviewSeekRequested += OnPracticePreviewSeek;
            pp.ApplyPracticeRequested += OnApplyPracticeSettings;
            pp.EndPracticeRequested += OnEndPracticeMode;
            pp.CancelPracticeRequested += OnCancelPracticePanel;
        }

        private void Start()
        {
            _speedConfig = new PlaybackSpeedConfig(
                RateCenti,
                preservePitch: PreservePitch,
                scrollFollowsRate: ScrollFollowsRate,
                baseScrollSpeed: BaseScrollSpeed);

            var libNav = GetComponent<LibraryNavigationController>() ?? gameObject.AddComponent<LibraryNavigationController>();
            libNav.AttachToGameplay(this);

            if (!LoadConfiguredChart())
            {
                EnterLibraryIdleMode();
                libNav.OpenLibrary();
            }
        }

        public bool LoadConfiguredChart()
        {
            string workspaceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            TryApplyMetadataFromSonglist(workspaceRoot);

            string affPath = ResolveChartAssetPath(ChartRelativePath, workspaceRoot);
            if (string.IsNullOrEmpty(affPath) || !File.Exists(affPath))
            {
                Debug.Log($"[PracticeGameplayController] Default dev chart not present ('{ChartRelativePath}'); opening Library UI.");
                return false;
            }

            string audioPath = ResolveChartAssetPath(AudioRelativePath, workspaceRoot);
            string jacketPath = ResolveChartAssetPath(JacketRelativePath, workspaceRoot);

            LoadChartFiles(
                affPath,
                audioPath,
                jacketPath,
                !string.IsNullOrEmpty(SonglistSongId) ? SonglistSongId : Path.GetFileName(Path.GetDirectoryName(affPath)),
                SongTitle,
                SongArtist,
                DifficultyLabel,
                DifficultyRatingClass,
                ChartDesigner,
                JacketDesigner,
                BackgroundName,
                SongSide,
                ConfiguredBaseBpm,
                InitialStartTimeMs,
                useOpeningShutter: !SkipOpeningShutter);
            return true;
        }

        /// <summary>
        /// Stage 4 entry point: launches any SongEntry + difficulty from LibraryRepository directly into 3D gameplay.
        /// </summary>
        public void LoadChartFromSongEntry(SongEntry song, int ratingClass, string songDir, bool useOpeningShutter = true)
        {
            if (song == null || string.IsNullOrEmpty(songDir)) return;

            string affPath = Path.Combine(songDir, $"{ratingClass}.aff");
            if (!File.Exists(affPath))
            {
                Debug.LogError($"[PracticeGameplayController] Missing chart file: {affPath}");
                return;
            }

            string audioPath = Path.Combine(songDir, $"{ratingClass}.ogg");
            if (!File.Exists(audioPath)) audioPath = Path.Combine(songDir, "base.ogg");
            if (!File.Exists(audioPath)) audioPath = Path.Combine(songDir, "base.wav");

            string jacketPath = Path.Combine(songDir, $"1080_{ratingClass}.jpg");
            if (!File.Exists(jacketPath)) jacketPath = Path.Combine(songDir, "1080_base.jpg");
            if (!File.Exists(jacketPath)) jacketPath = Path.Combine(songDir, "base.jpg");

            string diffLabel = $"Future {ratingClass}";
            string chartDesigner = "ArcPractice";
            string jacketDesigner = "";
            string bg = song.Bg ?? "base_light";
            int side = song.Side;

            if (song.Difficulties != null)
            {
                for (int i = 0; i < song.Difficulties.Count; i++)
                {
                    var d = song.Difficulties[i];
                    if (d.RatingClass != ratingClass) continue;
                    string clsName = d.RatingClass switch
                    {
                        0 => "Past",
                        1 => "Present",
                        2 => "Future",
                        3 => "Beyond",
                        4 => "Eternal",
                        _ => "Future"
                    };
                    string plus = d.RatingPlus == true ? "+" : "";
                    diffLabel = $"{clsName} {d.Rating}{plus}";
                    if (!string.IsNullOrEmpty(d.ChartDesigner)) chartDesigner = d.ChartDesigner;
                    if (!string.IsNullOrEmpty(d.JacketDesigner)) jacketDesigner = d.JacketDesigner;
                    if (d.ExtraFields != null)
                    {
                        for (int k = 0; k < d.ExtraFields.Count; k++)
                        {
                            var kv = d.ExtraFields[k];
                            if (string.Equals(kv.Key, "bg", StringComparison.OrdinalIgnoreCase)
                                && kv.Value != null && kv.Value.Kind == JsonValueKind.String
                                && !string.IsNullOrEmpty(kv.Value.StringValue))
                            {
                                bg = kv.Value.StringValue;
                                break;
                            }
                        }
                    }
                    break;
                }
            }

            SonglistSongId = song.Id;
            SongTitle = song.DisplayTitle;
            SongArtist = song.Artist;
            DifficultyLabel = diffLabel;
            DifficultyRatingClass = ratingClass;
            ChartDesigner = chartDesigner;
            JacketDesigner = jacketDesigner;
            BackgroundName = bg;
            SongSide = side;
            ConfiguredBaseBpm = song.BpmBase;

            LoadChartFiles(
                affPath, audioPath, jacketPath,
                song.Id, SongTitle, SongArtist, diffLabel, ratingClass,
                chartDesigner, jacketDesigner, bg, side, song.BpmBase,
                0.0, useOpeningShutter);
        }

        public void EnterLibraryIdleMode()
        {
            CancelPendingAudioRender();
            _isPaused = true;
            _isPreviewingInPracticePanel = false;
            _audioPlayer.StopMusic();
            _transport.EndPracticeMode();
            _hud.PauseAndPractice.HideAll();
            _hud.PauseAndPractice.SetStatusToast(false);
            _hud.SetClearBannerState(false, 0f, default);
            _hud.SetResultOverlayState(false, default, _skinManager, _loader);
            _hud.SetShutterState(0f, false);
            _phase = PlaybackPhase.IdleInLibrary;
        }

        public void RefreshActiveThemeOverride()
        {
            if (_document == null || string.IsNullOrEmpty(_songDirectory)) return;
            var songMeta = new SongEntry(
                id: !string.IsNullOrEmpty(SonglistSongId) ? SonglistSongId : Path.GetFileName(_songDirectory),
                titleLocalized: new Dictionary<string, string> { ["en"] = SongTitle },
                artist: SongArtist,
                side: SongSide,
                bg: BackgroundName);
            _resolvedSkin = _skinManager.ResolveGameplaySkin(songMeta, _songDirectory, _themeOverrides);
            _trackRenderer.ApplySkin(_resolvedSkin, _loader);
            _noteRenderer.ApplySkin(_resolvedSkin, _loader);
            _vfxRenderer.ApplySkin(_resolvedSkin, _loader);
        }

        private void LoadChartFiles(
            string affPath,
            string audioPath,
            string jacketPath,
            string songId,
            string title,
            string artist,
            string difficultyLabel,
            int ratingClass,
            string chartDesigner,
            string jacketDesigner,
            string backgroundName,
            int songSide,
            double baseBpm,
            double initialStartMs,
            bool useOpeningShutter)
        {
            if (!File.Exists(affPath))
            {
                Debug.LogError($"[PracticeGameplayController] Chart not found: {affPath}");
                return;
            }

            CancelPendingAudioRender();
            _songDirectory = Path.GetDirectoryName(affPath);
            _currentAudioPath = audioPath;
            _document = new AffParser(new AffParserOptions(strictMode: true)).ParseFile(affPath);
            _timingEngine = new ChartTimingEngine(_document, baseBpm);
            _stateReplayer = new ChartStateReplayer(_document, _timingEngine);
            _judgmentEngine = new JudgmentEngine(_document, _timingEngine);
            _timelineModel = TimelineBuilder.Build(_document, 256);
            _waveformPeaks = null;
            _chartEndTimeMs = _document.PlayableEndTimeMs + 1600.0;
            _transport.InitializeForChart(_document.PlayableEndTimeMs);

            RateCenti = 100;
            _speedConfig = new PlaybackSpeedConfig(100, PreservePitch, ScrollFollowsRate, BaseScrollSpeed);

            var songMeta = new SongEntry(
                id: songId,
                titleLocalized: new Dictionary<string, string> { ["en"] = title },
                artist: artist,
                side: songSide,
                bg: backgroundName);

            _resolvedSkin = _skinManager.ResolveGameplaySkin(songMeta, _songDirectory, _themeOverrides);
            _trackRenderer.ApplySkin(_resolvedSkin, _loader);
            _trackRenderer.LoadChart(_document);
            _noteRenderer.ApplySkin(_resolvedSkin, _loader);
            _noteRenderer.LoadChart(_document);
            _vfxRenderer.ApplySkin(_resolvedSkin, _loader);
            _audioPlayer.LoadSkinSfx(_resolvedSkin, _loader);

            _hud.ApplySkinAndSong(
                _resolvedSkin,
                _loader,
                title,
                artist,
                difficultyLabel,
                jacketPath,
                chartDesigner,
                ratingClass,
                jacketDesigner);

            if (File.Exists(audioPath))
            {
                StartCoroutine(_audioPlayer.LoadSongMusicCoroutine(audioPath, ok =>
                {
                    if (!ok) return;
                    ExtractWaveformForCurrentSong();
                }));
            }

            BeginPlaybackFlow(initialStartMs, useOpeningShutter);
        }

        private void ExtractWaveformForCurrentSong()
        {
            if (_document == null) return;
            string audioPath = _currentAudioPath;
            float[] pcm = _audioPlayer.OriginalPcm;
            int sr = _audioPlayer.OriginalSampleRate;
            int ch = _audioPlayer.OriginalChannels;
            int offsetMs = _document.Header.AudioOffsetMs;
            double durMs = _document.PlayableEndTimeMs;

            System.Threading.Tasks.Task.Run(() =>
            {
                float[] peaks = AudioWaveformExtractor.ExtractBestAvailable(
                    audioPath, pcm, sr, ch, offsetMs, durMs, AudioWaveformExtractor.DefaultBucketCount);
                _waveformPeaks = peaks;
            });
        }

        private void TryApplyMetadataFromSonglist(string workspaceRoot)
        {
            if (string.IsNullOrEmpty(SonglistRelativePath) || string.IsNullOrEmpty(SonglistSongId))
                return;

            string songlistPath = ResolveChartAssetPath(SonglistRelativePath, workspaceRoot);
            if (!File.Exists(songlistPath)) return;

            try
            {
                var doc = SonglistDocument.Parse(File.ReadAllBytes(songlistPath));
                SongEntry matched = null;
                for (int i = 0; i < doc.Songs.Count; i++)
                {
                    var s = doc.Songs[i];
                    if (string.Equals(s.Id, SonglistSongId, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = s;
                        break;
                    }
                }
                if (matched == null) return;

                if (!string.IsNullOrEmpty(matched.DisplayTitle)) SongTitle = matched.DisplayTitle;
                if (!string.IsNullOrEmpty(matched.Artist)) SongArtist = matched.Artist;
                if (!string.IsNullOrEmpty(matched.Bg)) BackgroundName = matched.Bg;
                SongSide = matched.Side;
                if (matched.BpmBase > 0.0) ConfiguredBaseBpm = matched.BpmBase;

                if (matched.Difficulties != null)
                {
                    for (int i = 0; i < matched.Difficulties.Count; i++)
                    {
                        var d = matched.Difficulties[i];
                        if (d.RatingClass != DifficultyRatingClass) continue;
                        string clsName = d.RatingClass switch
                        {
                            0 => "Past",
                            1 => "Present",
                            2 => "Future",
                            3 => "Beyond",
                            4 => "Eternal",
                            _ => "Future"
                        };
                        string plus = d.RatingPlus == true ? "+" : "";
                        DifficultyLabel = $"{clsName} {d.Rating}{plus}";
                        if (!string.IsNullOrEmpty(d.ChartDesigner)) ChartDesigner = d.ChartDesigner;
                        if (!string.IsNullOrEmpty(d.JacketDesigner)) JacketDesigner = d.JacketDesigner;
                        if (d.ExtraFields != null)
                        {
                            for (int k = 0; k < d.ExtraFields.Count; k++)
                            {
                                var kv = d.ExtraFields[k];
                                if (string.Equals(kv.Key, "bg", StringComparison.OrdinalIgnoreCase)
                                    && kv.Value != null && kv.Value.Kind == JsonValueKind.String
                                    && !string.IsNullOrEmpty(kv.Value.StringValue))
                                {
                                    BackgroundName = kv.Value.StringValue;
                                    break;
                                }
                            }
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PracticeGameplayController] Failed to read songlist '{songlistPath}': {ex.Message}");
            }
        }

        public void BeginPlaybackFlow(double startTimeMs, bool useOpeningShutter)
        {
            _isPaused = false;
            _isPreviewingInPracticePanel = false;
            _musicStartedForSegment = false;
            _vfxRenderer.Clear();
            _cameraRig.ResetTilt();
            _audioPlayer.ResetHitSoundDeduplication();
            _hud.ResetScoreRoll(0.0);
            _hud.PauseAndPractice.HideAll();
            _hud.PauseAndPractice.SetStatusToast(false);
            _hud.SetClearBannerState(false, 0f, default);
            _hud.SetResultOverlayState(false, default, _skinManager, _loader);

            _judgmentEngine?.Reset(Math.Max(0.0, startTimeMs));

            if (useOpeningShutter)
            {
                _chartTimeMs = _speedConfig.LeadInStartChartTimeMs(startTimeMs, 1.8);
                _clock.Reset(_chartTimeMs, _speedConfig.PlaybackRate);
                _phase = PlaybackPhase.OpeningShutterHold;
                _phaseElapsed = 0f;
                _hud.SetShutterState(1f, showSongLoadCard: true);
                _audioPlayer.PlaySongConfirm();
            }
            else
            {
                _chartTimeMs = startTimeMs > 0.0
                    ? startTimeMs - PracticeTransport.AbsoluteLeadInWallSec * 1000.0 * _speedConfig.PlaybackRate
                    : _speedConfig.LeadInStartChartTimeMs(0.0, 1.5);
                _clock.Reset(_chartTimeMs, _speedConfig.PlaybackRate);
                _phase = PlaybackPhase.Playing;
                _phaseElapsed = 0f;
                _hud.SetShutterState(0f, showSongLoadCard: false);
                SyncMusicOnSeek(_chartTimeMs);
            }
        }

        public void JumpToChartTimeMs(double targetMs)
        {
            if (_document == null) return;
            _isPaused = false;
            _isPreviewingInPracticePanel = false;
            _vfxRenderer.Clear();
            _cameraRig.ResetTilt();
            _audioPlayer.ResetHitSoundDeduplication();
            _hud.ResetScoreRoll(0.0);
            _hud.PauseAndPractice.HideAll();
            _hud.SetClearBannerState(false, 0f, default);
            _hud.SetResultOverlayState(false, default, _skinManager, _loader);
            _hud.SetShutterState(0f, showSongLoadCard: false);

            _chartTimeMs = Math.Max(0.0, Math.Min(targetMs, _document.MaxTimeMs));
            _clock.Reset(_chartTimeMs, _speedConfig.PlaybackRate);
            _judgmentEngine.Reset(_chartTimeMs);
            _phase = PlaybackPhase.Playing;
            _phaseElapsed = 0f;
            SyncMusicOnSeek(_chartTimeMs);
        }

        public void OnPauseButtonClicked()
        {
            if (_phase != PlaybackPhase.Playing) return;
            if (_isPaused)
            {
                if (!_hud.PauseAndPractice.IsPracticePanelVisible)
                    ResumeFromPause();
            }
            else
            {
                EnterPauseOverlay();
            }
        }

        public void EnterPauseOverlay(string customMessage = null)
        {
            if (_phase != PlaybackPhase.Playing) return;
            _isPaused = true;
            _isPreviewingInPracticePanel = false;
            _audioPlayer.PauseMusic();
            _hud.PauseAndPractice.SetStatusToast(false);
            _hud.PauseAndPractice.ShowPauseOverlay(_transport.PracticeEnabled, _transport, _speedConfig, customMessage);
        }

        public void ResumeFromPause()
        {
            if (_phase != PlaybackPhase.Playing) return;
            _isPreviewingInPracticePanel = false;
            _hud.PauseAndPractice.HideAll();

            if (_transport.PracticeEnabled && _transport.HasPendingLeadInResume)
            {
                _transport.ConsumePendingLeadInResume();
                StartPracticeSegmentFromLeadIn(useResumeCursor: true);
                return;
            }

            _isPaused = false;
            _clock.ResetSyncWindow();
            if (_musicStartedForSegment)
                _audioPlayer.ResumeMusic();
            else
                SyncMusicOnSeek(_chartTimeMs);
        }

        private void StartPracticeSegmentFromLeadIn(bool useResumeCursor = false)
        {
            _isPaused = false;
            _musicStartedForSegment = false;
            _audioPlayer.StopMusic();
            _vfxRenderer.Clear();
            _cameraRig.ResetTilt();
            _audioPlayer.ResetHitSoundDeduplication();
            _hud.ResetScoreRoll(0.0);

            double targetStartMs = useResumeCursor ? _transport.ActiveResumeStartMs : _transport.SegmentStartMs;
            _transport.SetActiveLeadInTarget(targetStartMs);
            double leadStartMs = _transport.ComputeLeadInForTargetMs(targetStartMs, _speedConfig.PlaybackRate);
            _chartTimeMs = leadStartMs;
            _clock.Reset(_chartTimeMs, _speedConfig.PlaybackRate);
            // Skip notes strictly before targetStartMs so lead-in doesn't auto-hit earlier notes
            _judgmentEngine.Reset(targetStartMs);
            SyncMusicOnSeek(_chartTimeMs);
        }

        private void RetryFromPause()
        {
            _hud.PauseAndPractice.HideAll();
            if (_transport.PracticeEnabled)
            {
                StartPracticeSegmentFromLeadIn(useResumeCursor: !_transport.LoopEnabled);
            }
            else
            {
                RestartPlayback();
            }
        }

        private void OpenPracticePanelFromPause()
        {
            if (_document == null) return;
            _pausedBeforePanelMs = Math.Max(0.0, _chartTimeMs);
            _isPreviewingInPracticePanel = true;

            var draft = new PracticePanelDraft
            {
                SegmentStartMs = _transport.PracticeEnabled ? _transport.SegmentStartMs : 0.0,
                SegmentEndMs = _transport.PracticeEnabled ? _transport.SegmentEndMs : _document.PlayableEndTimeMs,
                RateCenti = _speedConfig.RateCenti,
                BaseScrollSpeed = (float)_speedConfig.BaseScrollSpeed,
                UserBaseOffsetMs = UserBaseOffsetMs,
                LoopEnabled = _transport.LoopEnabled,
                AutoPlayEnabled = AutoPlay,
                PreservePitch = PreservePitch,
                ScrollFollowsRate = ScrollFollowsRate,
                PanelOpacity = _hud.PauseAndPractice.SavedPanelOpacity
            };

            _hud.PauseAndPractice.OpenPracticePanel(
                draft,
                _document.PlayableEndTimeMs,
                _pausedBeforePanelMs,
                _transport.PracticeEnabled,
                _timelineModel,
                _waveformPeaks);
        }

        private void OnPracticePreviewSeek(double previewMs)
        {
            if (_document == null) return;
            _chartTimeMs = Math.Max(0.0, Math.Min(_document.PlayableEndTimeMs, previewMs));
            _vfxRenderer.Clear();
            _cameraRig.ResetTilt();
        }

        private void OnApplyPracticeSettings(PracticePanelDraft draft)
        {
            if (_document == null) return;
            if (_applyPracticeCoroutine != null)
                StopCoroutine(_applyPracticeCoroutine);
            _applyPracticeCoroutine = StartCoroutine(ApplyPracticeSettingsRoutine(draft));
        }

        private IEnumerator ApplyPracticeSettingsRoutine(PracticePanelDraft draft)
        {
            CancelPendingAudioRender();

            AutoPlay = draft.AutoPlayEnabled;
            BaseScrollSpeed = draft.BaseScrollSpeed;
            RateCenti = draft.RateCenti;
            PreservePitch = draft.PreservePitch;
            ScrollFollowsRate = draft.ScrollFollowsRate;
            UserBaseOffsetMs = draft.UserBaseOffsetMs;

            _speedConfig = new PlaybackSpeedConfig(
                RateCenti,
                preservePitch: PreservePitch,
                scrollFollowsRate: ScrollFollowsRate,
                baseScrollSpeed: BaseScrollSpeed);

            double? customResumeMs = draft.UsePreviewCursorAsResumePoint ? draft.PreviewCursorMs : (double?)null;
            _transport.ApplyPracticeSettings(
                draft.SegmentStartMs,
                draft.SegmentEndMs,
                draft.LoopEnabled,
                enablePractice: true,
                resumeStartMs: customResumeMs);

            if (RateCenti == 100)
            {
                _audioPlayer.UseOriginalPassthrough();
            }
            else if (_audioPlayer.IsMusicReady || File.Exists(_currentAudioPath))
            {
                _hud.PauseAndPractice.SetBusyMessage(true, $"正在准备 {RateCenti / 100.0:F2}× 高质量变速音频缓存... 0%");
                _renderCts = new CancellationTokenSource();
                float renderProgress = 0f;
                var task = _speedAudioCache.PrepareWavFileAsync(
                    _currentAudioPath,
                    _audioPlayer.OriginalPcm,
                    _audioPlayer.OriginalSampleRate,
                    _audioPlayer.OriginalChannels,
                    RateCenti,
                    PreservePitch,
                    p => renderProgress = p,
                    _renderCts.Token);

                while (!task.IsCompleted)
                {
                    _hud.PauseAndPractice.SetBusyMessage(
                        true,
                        $"正在准备 {RateCenti / 100.0:F2}× {(PreservePitch ? "保调" : "变调")}音频缓存... {Mathf.RoundToInt(renderProgress * 100f)}%");
                    yield return null;
                }

                _hud.PauseAndPractice.SetBusyMessage(false);

                if (task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && task.Result != null && !string.IsNullOrEmpty(task.Result.CachedWavPath))
                {
                    var speedClip = SpeedAudioCache.LoadCachedWavAsAudioClip(
                        task.Result.CachedWavPath,
                        $"speed_{RateCenti}_{(PreservePitch ? "pp" : "vs")}");
                    if (speedClip != null)
                        _audioPlayer.SetPreRenderedSpeedClip(speedClip, task.Result.PlaybackRate);
                    else
                        _audioPlayer.UseOriginalPassthrough();
                }
                else
                {
                    Debug.LogWarning("[PracticeGameplayController] Speed audio cache render fallback to pitch.");
                    _audioPlayer.UseOriginalPassthrough();
                }
            }

            // Keep preview at the resolved start point (waveform cursor if scrubbed, else SegmentStartMs)
            // and RETURN TO PAUSED OVERLAY; clicking Resume starts from target - 3.000s lead-in!
            _isPreviewingInPracticePanel = false;
            _chartTimeMs = _transport.ActiveResumeStartMs;
            _clock.Reset(_chartTimeMs, _speedConfig.PlaybackRate);
            _judgmentEngine?.Reset(_chartTimeMs);
            _audioPlayer.StopMusic();
            _musicStartedForSegment = false;
            _isPaused = true;

            _hud.PauseAndPractice.ShowPauseOverlay(_transport.PracticeEnabled, _transport, _speedConfig);
            _applyPracticeCoroutine = null;
        }

        private void OnEndPracticeMode()
        {
            CancelPendingAudioRender();
            _transport.EndPracticeMode();
            RateCenti = 100;
            _speedConfig = new PlaybackSpeedConfig(100, PreservePitch, ScrollFollowsRate, BaseScrollSpeed);
            _audioPlayer.UseOriginalPassthrough();

            _isPreviewingInPracticePanel = false;
            _chartTimeMs = 0.0;
            _clock.Reset(0.0, 1.0);
            _judgmentEngine?.Reset(0.0);
            _audioPlayer.StopMusic();
            _musicStartedForSegment = false;
            _isPaused = true;
            _hud.PauseAndPractice.ShowPauseOverlay(false, _transport, _speedConfig, "已结束练习模式 · 点击「返回」或「重试」恢复完整正常游玩");
        }

        private void OnCancelPracticePanel()
        {
            CancelPendingAudioRender();
            _isPreviewingInPracticePanel = false;
            _chartTimeMs = _pausedBeforePanelMs;
            _hud.PauseAndPractice.ShowPauseOverlay(_transport.PracticeEnabled, _transport, _speedConfig);
        }

        private void HandleExitToLibrary()
        {
            EnterLibraryIdleMode();
            ExitToLibraryRequested?.Invoke();
        }

        public void TogglePause()
        {
            OnPauseButtonClicked();
        }

        public void RestartPlayback()
        {
            _audioPlayer.StopMusic();
            _transport.EndPracticeMode();
            RateCenti = 100;
            _speedConfig = new PlaybackSpeedConfig(100, PreservePitch, ScrollFollowsRate, BaseScrollSpeed);
            _audioPlayer.UseOriginalPassthrough();
            BeginPlaybackFlow(0.0, useOpeningShutter: !SkipOpeningShutter);
        }

        private void CancelPendingAudioRender()
        {
            if (_renderCts != null)
            {
                try { _renderCts.Cancel(); _renderCts.Dispose(); } catch { }
                _renderCts = null;
            }
        }

        private void Update()
        {
            if (_document == null || _phase == PlaybackPhase.IdleInLibrary) return;

            HandleEditorHotkeys();
            _speedConfig.BaseScrollSpeed = BaseScrollSpeed;
            _speedConfig.SetRateCenti(RateCenti);
            _speedConfig.PreservePitch = PreservePitch;
            _speedConfig.ScrollFollowsRate = ScrollFollowsRate;
            _clock.SetPlaybackRate(_speedConfig.PlaybackRate);

            // Refresh timeline waveform once async background extraction completes
            if (_hud.PauseAndPractice.IsPracticePanelVisible && _waveformPeaks != null)
                _hud.PauseAndPractice.UpdateWaveformData(_document.PlayableEndTimeMs, _timelineModel, _waveformPeaks);

            float dt = Time.unscaledDeltaTime;
            float nowSec = Time.unscaledTime;

            if (!_isPaused)
                AdvancePhaseAndClock(dt, nowSec * 1000.0);

            bool isActivelyPlaying = !_isPaused && _phase == PlaybackPhase.Playing;
            bool inPracticeLeadIn = _transport.PracticeEnabled && _chartTimeMs < _transport.CurrentLeadInTargetMs;
            bool judgmentSuspended = !isActivelyPlaying || _chartTimeMs < 0.0 || inPracticeLeadIn || _isPreviewingInPracticePanel;

            if (isActivelyPlaying && inPracticeLeadIn)
            {
                double rem = _transport.RemainingLeadInWallSec(_chartTimeMs, _speedConfig.PlaybackRate);
                _hud.PauseAndPractice.SetStatusToast(true, $"预备 {rem:F1}s  →  起点 {GameplayPauseAndPracticeOverlay.FormatTime(_transport.CurrentLeadInTargetMs)}");
            }
            else if (isActivelyPlaying)
            {
                _hud.PauseAndPractice.SetStatusToast(false);
            }

            var snapshot = _stateReplayer.Evaluate(_chartTimeMs, isScrubbing: judgmentSuspended);

            _cameraRig.ApplySnapshot(
                snapshot,
                _noteRenderer.ArcJudgePosLeft,
                _noteRenderer.ArcJudgePosRight,
                enableArcTilt: isActivelyPlaying);

            CollectTouches(snapshot.Scene.IsSixKeyActive);

            var judgeResult = _judgmentEngine.Update(
                _chartTimeMs,
                nowSec,
                _speedConfig.PlaybackRate,
                AutoPlay,
                judgmentSuspended,
                _touchBuffer,
                _cameraRig.CameraHitboxScale,
                _cameraRig.SkyHeightScale);

            if (!judgmentSuspended)
                _audioPlayer.PlayJudgmentTriggers(judgeResult.SoundTriggers, _skinManager, _songDirectory, _loader);

            _trackRenderer.RenderFrame(
                _chartTimeMs,
                dt,
                nowSec,
                isActivelyPlaying,
                _cameraRig,
                _timingEngine,
                _speedConfig,
                snapshot,
                judgeResult.PressedLanes);
            _noteRenderer.RenderFrame(_chartTimeMs, _timingEngine, _speedConfig, snapshot, judgeResult);

            _vfxRenderer.IngestJudgmentEffects(judgeResult.ActiveHitEffects, nowSec);
            _vfxRenderer.IngestInstantArcContacts(judgeResult.InstantArcContacts, nowSec);
            _vfxRenderer.RenderFrame(_mainCamera, nowSec, _noteRenderer.ActiveArcContacts, _noteRenderer.ActiveHoldContacts);

            _hud.UpdateGameplayHud(
                judgeResult.Stats,
                _chartTimeMs,
                _document.PlayableEndTimeMs,
                _isPaused,
                AutoPlay,
                _speedConfig,
                nowSec,
                dt,
                snapshot);
        }

        private void AdvancePhaseAndClock(float dt, double wallClockMs)
        {
            _phaseElapsed += dt;

            switch (_phase)
            {
                case PlaybackPhase.OpeningShutterHold:
                    _hud.SetShutterState(1f, showSongLoadCard: true, cardAlphaOverride: 1f, isOpeningMotion: false, cardScaleMultiplier: 1f, shadowAlphaOverride: 1f);
                    if (_phaseElapsed >= 1.65f)
                    {
                        _phase = PlaybackPhase.OpeningShutterOpen;
                        _phaseElapsed = 0f;
                        _audioPlayer.PlayShutterOpen();
                    }
                    break;

                case PlaybackPhase.OpeningCardFadeOut:
                    _phase = PlaybackPhase.OpeningShutterOpen;
                    _phaseElapsed = 0f;
                    _audioPlayer.PlayShutterOpen();
                    break;

                case PlaybackPhase.OpeningShutterOpen:
                {
                    const float openDuration = 0.44f;
                    float t = Mathf.Clamp01(_phaseElapsed / openDuration);
                    float p = 1f - t;
                    float zoomEase = 1f - (1f - t) * (1f - t);
                    float cardScale = Mathf.Lerp(1.0f, 1.28f, zoomEase);
                    float cardAlpha = Mathf.Clamp01(1f - Mathf.Pow(t, 1.15f));
                    float shadowAlpha = Mathf.Clamp01(1f - t / 0.45f);
                    _hud.SetShutterState(
                        p,
                        showSongLoadCard: true,
                        cardAlphaOverride: cardAlpha,
                        isOpeningMotion: true,
                        cardScaleMultiplier: cardScale,
                        shadowAlphaOverride: shadowAlpha);
                    if (_phaseElapsed >= openDuration)
                    {
                        _hud.SetShutterState(0f, showSongLoadCard: false);
                        _phase = PlaybackPhase.Playing;
                        _phaseElapsed = 0f;
                        _clock.Reset(_chartTimeMs, _speedConfig.PlaybackRate);
                    }
                    break;
                }

                case PlaybackPhase.Playing:
                {
                    bool audioAvailable = _musicStartedForSegment && _audioPlayer.IsMusicPlaying;
                    _chartTimeMs = _clock.AdvanceFrame(
                        dt * 1000.0,
                        wallClockMs,
                        audioAvailable,
                        () => HighRefreshClock.AudioSourceMsToChartTime(
                            _audioPlayer.SourceAudioTimeSec * 1000.0,
                            _document.Header.AudioOffsetMs,
                            UserBaseOffsetMs,
                            HardwareLatencyMs,
                            _speedConfig.PlaybackRate));

                    StartMusicIfCrossedZero();

                    if (_transport.PracticeEnabled)
                    {
                        var action = _transport.EvaluateBoundary(_chartTimeMs);
                        if (action == PracticeSegmentBoundaryAction.LoopToStartLeadIn)
                        {
                            StartPracticeSegmentFromLeadIn(useResumeCursor: false);
                            return;
                        }
                        if (action == PracticeSegmentBoundaryAction.PauseAtEndBoundary)
                        {
                            EnterPauseOverlay($"已到达练习终点 {GameplayPauseAndPracticeOverlay.FormatTime(_transport.SegmentEndMs)} · 点击「重试」或「练习」重新开始");
                            return;
                        }
                    }
                    else if (_chartTimeMs >= _chartEndTimeMs)
                    {
                        _phase = PlaybackPhase.ClearBanner;
                        _phaseElapsed = 0f;
                        if (_judgmentEngine.Stats.IsPureMemory) _audioPlayer.PlayTrackPure();
                        else _audioPlayer.PlayTrackClear();
                    }
                    break;
                }

                case PlaybackPhase.ClearBanner:
                {
                    const float bannerTotal = 3.35f;
                    const float shutterOverlapStart = 3.05f;
                    _hud.SetClearBannerState(true, 1f, _judgmentEngine.Stats, _phaseElapsed, bannerTotal);
                    if (_phaseElapsed >= shutterOverlapStart)
                    {
                        _phase = PlaybackPhase.ClosingShutter;
                        _phaseElapsed = 0f;
                        _audioPlayer.PlayShutterClose();
                    }
                    break;
                }

                case PlaybackPhase.ClosingShutter:
                {
                    if (_phaseElapsed < 0.30f)
                        _hud.SetClearBannerState(true, 1f, _judgmentEngine.Stats, 3.05f + _phaseElapsed, 3.35f);
                    else
                        _hud.SetClearBannerState(false, 0f, _judgmentEngine.Stats);

                    float p = Mathf.Clamp01(_phaseElapsed / 0.60f);
                    _hud.SetShutterState(p, showSongLoadCard: false, isOpeningMotion: false);
                    if (_phaseElapsed >= 0.60f)
                    {
                        _hud.SetClearBannerState(false, 0f, _judgmentEngine.Stats);
                        _phase = PlaybackPhase.ClosingShutterHold;
                        _phaseElapsed = 0f;
                    }
                    break;
                }

                case PlaybackPhase.ClosingShutterHold:
                {
                    _hud.SetShutterState(1f, showSongLoadCard: false, isOpeningMotion: false);
                    if (_phaseElapsed >= 0.80f)
                    {
                        _audioPlayer.StopMusic();
                        _hud.SetResultOverlayState(true, _judgmentEngine.Stats, _skinManager, _loader);
                        _phase = PlaybackPhase.ResultShutterOpen;
                        _phaseElapsed = 0f;
                        _audioPlayer.PlayShutterOpen();
                    }
                    break;
                }

                case PlaybackPhase.ResultShutterOpen:
                {
                    const float revealDuration = 0.48f;
                    float p = 1f - Mathf.Clamp01(_phaseElapsed / revealDuration);
                    _hud.SetShutterState(p, showSongLoadCard: false, isOpeningMotion: true);
                    if (_phaseElapsed >= revealDuration)
                    {
                        _hud.SetShutterState(0f, showSongLoadCard: false);
                        _audioPlayer.PlayGradeAppear();
                        _phase = PlaybackPhase.Result;
                        _phaseElapsed = 0f;
                    }
                    break;
                }

                case PlaybackPhase.Result:
                    break;
            }
        }

        private void StartMusicIfCrossedZero()
        {
            if (!_audioPlayer.IsMusicReady || _musicStartedForSegment) return;
            double sourceAudioMs = HighRefreshClock.ChartTimeToAudioSourceMs(
                _chartTimeMs,
                _document.Header.AudioOffsetMs,
                UserBaseOffsetMs,
                HardwareLatencyMs,
                _speedConfig.PlaybackRate);

            if (sourceAudioMs >= 0.0)
            {
                _musicStartedForSegment = true;
                _clock.ResetSyncWindow();
                _audioPlayer.PlayMusicAt(sourceAudioMs / 1000.0, (float)_speedConfig.PlaybackRate);
            }
        }

        private void SyncMusicOnSeek(double chartMs)
        {
            _musicStartedForSegment = false;
            _audioPlayer.StopMusic();
            if (!_audioPlayer.IsMusicReady) return;
            double sourceAudioMs = HighRefreshClock.ChartTimeToAudioSourceMs(
                chartMs,
                _document.Header.AudioOffsetMs,
                UserBaseOffsetMs,
                HardwareLatencyMs,
                _speedConfig.PlaybackRate);
            if (sourceAudioMs >= 0.0)
            {
                _musicStartedForSegment = true;
                _clock.ResetSyncWindow();
                _audioPlayer.PlayMusicAt(sourceAudioMs / 1000.0, (float)_speedConfig.PlaybackRate);
            }
        }

        private void CollectTouches(bool isSixKeyActive)
        {
            _touchBuffer.Clear();
            if (AutoPlay || _isPaused) return;

            var ts = Touchscreen.current;
            if (ts != null)
            {
                for (int i = 0; i < ts.touches.Count; i++)
                {
                    var touch = ts.touches[i];
                    if (!touch.press.isPressed) continue;
                    bool began = touch.press.wasPressedThisFrame;
                    _touchBuffer.Add(_cameraRig.UnprojectScreenPoint(
                        touch.touchId.ReadValue(),
                        touch.position.ReadValue(),
                        began,
                        isSixKeyActive));
                }
            }

            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.isPressed && _touchBuffer.Count == 0)
            {
                _touchBuffer.Add(_cameraRig.UnprojectScreenPoint(
                    999,
                    mouse.position.ReadValue(),
                    mouse.leftButton.wasPressedThisFrame,
                    isSixKeyActive));
            }
        }

        private void HandleEditorHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            // Don't hijack typing when an InputField inside Practice Panel is focused
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null
                && EventSystem.current.currentSelectedGameObject.GetComponent<InputField>() != null)
                return;

            if (kb.spaceKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)
            {
                if (_hud.PauseAndPractice.IsPracticePanelVisible) OnCancelPracticePanel();
                else OnPauseButtonClicked();
            }
            if (kb.rKey.wasPressedThisFrame && !_isPaused) RestartPlayback();
            if (kb.aKey.wasPressedThisFrame && !_isPaused) AutoPlay = !AutoPlay;
            if (kb.leftBracketKey.wasPressedThisFrame) BaseScrollSpeed = Mathf.Clamp(BaseScrollSpeed - 0.5f, 1.0f, 6.5f);
            if (kb.rightBracketKey.wasPressedThisFrame) BaseScrollSpeed = Mathf.Clamp(BaseScrollSpeed + 0.5f, 1.0f, 6.5f);
            if (!_isPaused && (kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame))
            {
                bool fast = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                double deltaMs = (fast ? 15000.0 : 5000.0) * (kb.rightArrowKey.wasPressedThisFrame ? 1.0 : -1.0);
                double maxMs = _document != null ? _document.PlayableEndTimeMs : 0.0;
                JumpToChartTimeMs(Math.Max(0.0, Math.Min(_chartTimeMs + deltaMs, maxMs)));
            }
            if (!_isPaused && kb.digit1Key.wasPressedThisFrame) JumpToChartTimeMs(0.0);
            if (!_isPaused && kb.digit2Key.wasPressedThisFrame) JumpToChartTimeMs(87000.0);
            if (!_isPaused && kb.digit3Key.wasPressedThisFrame) JumpToChartTimeMs(155500.0);
        }

        private static string ResolveChartAssetPath(string relativeOrAbsolute, string workspaceRoot)
        {
            if (string.IsNullOrEmpty(relativeOrAbsolute)) return string.Empty;
            if (Path.IsPathRooted(relativeOrAbsolute)) return relativeOrAbsolute;
            return Path.Combine(workspaceRoot, relativeOrAbsolute.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<InputSystemUIInputModule>();
        }

        private void OnDestroy()
        {
            CancelPendingAudioRender();
            _trackRenderer?.Dispose();
            _noteRenderer?.Dispose();
            _vfxRenderer?.Dispose();
            _loader?.Dispose();
        }
    }
}
