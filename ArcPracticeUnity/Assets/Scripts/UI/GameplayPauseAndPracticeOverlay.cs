using System;
using System.Globalization;
using ArcPractice.Audio;
using ArcPractice.Chart;
using UnityEngine;
using UnityEngine.UI;

namespace ArcPractice.UI
{
    public struct PracticePanelDraft
    {
        public double SegmentStartMs;
        public double SegmentEndMs;
        public int RateCenti;
        public float BaseScrollSpeed;
        public double UserBaseOffsetMs;
        public bool LoopEnabled;
        public bool AutoPlayEnabled;
        public bool PreservePitch;
        public bool ScrollFollowsRate;
        public float PanelOpacity;
    }

    /// <summary>
    /// Authentic Arcaea-styled PAUSED overlay (frosted full-width dark-violet band, GeosansLight PAUSED
    /// heading with diamond ornament &amp; side hairlines, 2x-supersampled chamfered hex buttons 返回/重试/退出,
    /// bottom-right 练习 button) + 45°-chamfered Arcaea crystal Practice Settings Panel with 1,536-bucket
    /// waveform timeline, diamond-knob sliders, active-highlighted rate presets, and diamond-pip switches.
    /// </summary>
    public sealed class GameplayPauseAndPracticeOverlay
    {
        private const string PrefKeyOpacity = "ArcPractice.PanelOpacity";

        private Font _titleFont;
        private Font _cjkFont;
        private Font _numFont;

        // PAUSED Overlay
        private GameObject _pauseRoot;
        private Text _pausePracticeBadgeText;
        private Button _resumeBtn;
        private Button _retryBtn;
        private Button _exitBtn;
        private Button _practiceEntryBtn;

        // Practice Settings Panel
        private GameObject _practicePanelRoot;
        private Image _practiceBackdropImage;
        private CanvasGroup _practicePanelGroup;
        private PracticeTimelineWidget _timelineWidget;
        private Text _timelineReadoutText;

        private InputField _startInput;
        private InputField _endInput;
        private Text _rateValueText;
        private Slider _rateSlider;
        private readonly int[] _ratePresetValues = { 50, 80, 100, 120, 150 };
        private Image[] _ratePresetImages;
        private Text[] _ratePresetTexts;

        private Text _scrollValueText;
        private Slider _scrollSlider;
        private Text _offsetValueText;
        private Slider _offsetSlider;
        private Text _opacityValueText;
        private Slider _opacitySlider;

        private Image _loopBtnImg;
        private Image _loopPipImg;
        private Text _loopBtnText;
        private Text _loopStateText;

        private Image _autoBtnImg;
        private Image _autoPipImg;
        private Text _autoBtnText;
        private Text _autoStateText;

        private Image _pitchBtnImg;
        private Image _pitchPipImg;
        private Text _pitchBtnText;
        private Text _pitchStateText;

        private Image _flowBtnImg;
        private Image _flowPipImg;
        private Text _flowBtnText;
        private Text _flowStateText;

        private GameObject _endPracticeBtnGo;
        private GameObject _busyBannerGo;
        private Text _busyBannerText;

        private PracticePanelDraft _draft;
        private double _chartDurationMs = 60000.0;
        private double _previewCursorMs;
        private bool _practiceCurrentlyActive;
        private bool _suppressCallbacks;

        // In-play lead-in & cache status toast
        private GameObject _statusToastGo;
        private Text _statusToastText;

        public event Action ResumeRequested;
        public event Action RetryRequested;
        public event Action ExitToLibraryRequested;
        public event Action PracticePanelOpened;
        public event Action<double> PreviewSeekRequested;
        public event Action<PracticePanelDraft> ApplyPracticeRequested;
        public event Action EndPracticeRequested;
        public event Action CancelPracticeRequested;

        public bool IsPauseOverlayVisible => _pauseRoot != null && _pauseRoot.activeSelf;
        public bool IsPracticePanelVisible => _practicePanelRoot != null && _practicePanelRoot.activeSelf;
        public float SavedPanelOpacity => Mathf.Clamp(PlayerPrefs.GetFloat(PrefKeyOpacity, 0.88f), 0.45f, 0.98f);

        public void Initialize(Transform canvasRoot, Font titleFont, Font cjkFont, Font numericFont = null)
        {
            _titleFont = titleFont ?? cjkFont;
            _cjkFont = cjkFont ?? titleFont;
            _numFont = numericFont ?? _titleFont ?? _cjkFont;

            BuildPauseOverlay(canvasRoot);
            BuildPracticePanel(canvasRoot);
            BuildStatusToast(canvasRoot);

            HideAll();
        }

        public void HideAll()
        {
            if (_pauseRoot != null) _pauseRoot.SetActive(false);
            if (_practicePanelRoot != null) _practicePanelRoot.SetActive(false);
            if (_busyBannerGo != null) _busyBannerGo.SetActive(false);
        }

        public void ShowPauseOverlay(bool practiceActive, PracticeTransport transport, PlaybackSpeedConfig speedConfig, string customMessage = null)
        {
            _practiceCurrentlyActive = practiceActive;
            if (_practicePanelRoot != null) _practicePanelRoot.SetActive(false);
            if (_pauseRoot != null) _pauseRoot.SetActive(true);

            if (_pausePracticeBadgeText != null)
            {
                if (!string.IsNullOrEmpty(customMessage))
                {
                    _pausePracticeBadgeText.gameObject.SetActive(true);
                    _pausePracticeBadgeText.text = customMessage;
                }
                else if (practiceActive && transport != null)
                {
                    _pausePracticeBadgeText.gameObject.SetActive(true);
                    string loopStr = transport.LoopEnabled ? "A→B 循环" : "单次片段";
                    string leadHint = transport.HasPendingLeadInResume ? " · 点击「返回」从起点前 3.0s 预备开始" : "";
                    _pausePracticeBadgeText.text =
                        $"练习中  {FormatTime(transport.SegmentStartMs)} → {FormatTime(transport.SegmentEndMs)}  |  {speedConfig.FormattedRate}  |  {loopStr}{leadHint}";
                }
                else
                {
                    _pausePracticeBadgeText.gameObject.SetActive(false);
                }
            }
        }

        public void OpenPracticePanel(
            PracticePanelDraft currentState,
            double chartDurationMs,
            double currentCursorMs,
            bool practiceActive,
            ChartTimelineModel timelineData,
            float[] waveformPeaks)
        {
            _draft = currentState;
            _draft.PanelOpacity = SavedPanelOpacity;
            _chartDurationMs = Math.Max(PracticeTransport.MinSegmentSpanMs, chartDurationMs);
            _previewCursorMs = Math.Max(0.0, Math.Min(_chartDurationMs, currentCursorMs));
            _practiceCurrentlyActive = practiceActive;

            if (_pauseRoot != null) _pauseRoot.SetActive(false);
            if (_practicePanelRoot != null) _practicePanelRoot.SetActive(true);
            if (_busyBannerGo != null) _busyBannerGo.SetActive(false);
            if (_endPracticeBtnGo != null) _endPracticeBtnGo.SetActive(practiceActive);

            _timelineWidget.SetChartAndWaveform(_chartDurationMs, timelineData, waveformPeaks);
            _timelineWidget.SetState(_previewCursorMs, _draft.SegmentStartMs, _draft.SegmentEndMs);

            SyncControlsFromDraft();
        }

        public void UpdateWaveformData(double chartDurationMs, ChartTimelineModel timelineData, float[] waveformPeaks)
        {
            _chartDurationMs = Math.Max(PracticeTransport.MinSegmentSpanMs, chartDurationMs);
            _timelineWidget?.SetChartAndWaveform(_chartDurationMs, timelineData, waveformPeaks);
        }

        public void SetBusyMessage(bool busy, string message = null)
        {
            if (_busyBannerGo == null) return;
            _busyBannerGo.SetActive(busy);
            if (busy && _busyBannerText != null && !string.IsNullOrEmpty(message))
                _busyBannerText.text = message;
        }

        public void SetStatusToast(bool visible, string message = null)
        {
            if (_statusToastGo == null) return;
            _statusToastGo.SetActive(visible && !string.IsNullOrEmpty(message));
            if (visible && _statusToastText != null && !string.IsNullOrEmpty(message))
                _statusToastText.text = message;
        }

        private void BuildPauseOverlay(Transform root)
        {
            var overlay = CreateRect(root, "PauseOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _pauseRoot = overlay.gameObject;
            var dim = _pauseRoot.AddComponent<Image>();
            dim.color = new Color(0.04f, 0.03f, 0.09f, 0.46f);
            dim.raycastTarget = true;

            // Central full-width frosted dark-violet horizontal band
            var band = CreateRect(overlay, "PauseBand",
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 34f), new Vector2(0f, 246f));
            var bandBg = band.gameObject.AddComponent<Image>();
            bandBg.color = new Color(0.11f, 0.08f, 0.18f, 0.78f);
            bandBg.raycastTarget = false;

            // Delicate top & bottom double-hairline borders
            var topLine = CreateRect(band, "TopBorder", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 1.8f));
            topLine.gameObject.AddComponent<Image>().color = new Color(0.92f, 0.90f, 1f, 0.52f);
            var topInner = CreateRect(band, "TopInner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -5f), new Vector2(0f, 1f));
            topInner.gameObject.AddComponent<Image>().color = new Color(0.84f, 0.80f, 0.96f, 0.16f);

            var botLine = CreateRect(band, "BottomBorder", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 1.8f));
            botLine.gameObject.AddComponent<Image>().color = new Color(0.92f, 0.90f, 1f, 0.52f);
            var botInner = CreateRect(band, "BottomInner", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 5f), new Vector2(0f, 1f));
            botInner.gameObject.AddComponent<Image>().color = new Color(0.84f, 0.80f, 0.96f, 0.16f);

            // Subtle crystal diamond aura behind PAUSED
            var glowDia = CreateRect(band, "CenterDiamondAura", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 58f), new Vector2(116f, 116f));
            var glowImg = glowDia.gameObject.AddComponent<Image>();
            glowImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            glowImg.color = new Color(0.52f, 0.40f, 0.76f, 0.14f);
            glowImg.raycastTarget = false;

            // PAUSED heading + luminous side rules with diamond endpoints
            var pausedTitle = CreateText(band, "PausedHeading", "PAUSED", _titleFont, 46, TextAnchor.MiddleCenter, new Color(0.98f, 0.98f, 1f, 0.98f));
            AddShadow(pausedTitle);
            pausedTitle.rectTransform.anchorMin = pausedTitle.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            pausedTitle.rectTransform.anchoredPosition = new Vector2(0f, 62f);
            pausedTitle.rectTransform.sizeDelta = new Vector2(280f, 64f);

            var leftRule = CreateRect(band, "LeftRule", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-114f, 62f), new Vector2(300f, 1.5f));
            leftRule.gameObject.AddComponent<Image>().color = new Color(0.95f, 0.93f, 1f, 0.56f);
            var leftPip = CreateRect(band, "LeftPip", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-114f, 62f), new Vector2(8f, 8f));
            var lpImg = leftPip.gameObject.AddComponent<Image>();
            lpImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            lpImg.color = new Color(0.95f, 0.93f, 1f, 0.85f);

            var rightRule = CreateRect(band, "RightRule", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(114f, 62f), new Vector2(300f, 1.5f));
            rightRule.gameObject.AddComponent<Image>().color = new Color(0.95f, 0.93f, 1f, 0.56f);
            var rightPip = CreateRect(band, "RightPip", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(114f, 62f), new Vector2(8f, 8f));
            var rpImg = rightPip.gameObject.AddComponent<Image>();
            rpImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            rpImg.color = new Color(0.95f, 0.93f, 1f, 0.85f);

            // 3 retina 2x-supersampled chamfered hexagonal buttons
            _resumeBtn = CreateHexButton(band, "BtnResume", "返回", new Vector2(-304f, -32f), new Vector2(264f, 64f), HexagonUiFactory.GetPrimaryHexSprite(), 22, () => ResumeRequested?.Invoke());
            _retryBtn = CreateHexButton(band, "BtnRetry", "重试", new Vector2(0f, -32f), new Vector2(264f, 64f), HexagonUiFactory.GetSecondaryHexSprite(), 22, () => RetryRequested?.Invoke());
            _exitBtn = CreateHexButton(band, "BtnExit", "退出", new Vector2(304f, -32f), new Vector2(264f, 64f), HexagonUiFactory.GetSecondaryHexSprite(), 22, () => ExitToLibraryRequested?.Invoke());

            // Bottom-right hexagonal 练习 button
            var pracRect = CreateRect(overlay, "BtnPracticeEntry",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-28f, 24f), new Vector2(192f, 56f));
            var pracImg = pracRect.gameObject.AddComponent<Image>();
            pracImg.sprite = HexagonUiFactory.GetPracticeHexSprite();
            pracImg.type = Image.Type.Simple;
            _practiceEntryBtn = pracRect.gameObject.AddComponent<Button>();
            _practiceEntryBtn.onClick.AddListener(() => PracticePanelOpened?.Invoke());
            var pracTxt = CreateText(pracRect, "Label", "练习", _cjkFont, 22, TextAnchor.MiddleCenter, Color.white);
            AddShadow(pracTxt);
            StretchFull(pracTxt.rectTransform);

            // Bottom-left practice status readout
            var badgeRect = CreateRect(overlay, "PausePracticeBadge",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(28f, 28f), new Vector2(820f, 36f));
            _pausePracticeBadgeText = CreateText(badgeRect, "Text", "", _cjkFont, 16, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f, 0.96f));
            AddShadow(_pausePracticeBadgeText);
            StretchFull(_pausePracticeBadgeText.rectTransform);
            _pausePracticeBadgeText.gameObject.SetActive(false);
        }

        private void BuildPracticePanel(Transform root)
        {
            var panelRoot = CreateRect(root, "PracticeSettingsPanel", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _practicePanelRoot = panelRoot.gameObject;
            _practiceBackdropImage = _practicePanelRoot.AddComponent<Image>();
            _practiceBackdropImage.color = new Color(0.08f, 0.06f, 0.16f, 0.56f);
            _practiceBackdropImage.raycastTarget = true;

            // Main 45°-chamfered Arcaea dark crystal glass panel (9-sliced SDF, razor-sharp bevel!)
            var card = CreateRect(panelRoot, "GlassCard",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1076f, 646f));
            _practicePanelGroup = card.gameObject.AddComponent<CanvasGroup>();
            var cardBg = card.gameObject.AddComponent<Image>();
            cardBg.sprite = HexagonUiFactory.GetGlassPanelSprite();
            cardBg.type = Image.Type.Sliced;
            cardBg.color = Color.white;

            // Chamfered Arcaea dialog top header bar (matches dialog_v2/top.png geometry!)
            var headerBar = CreateRect(card, "HeaderBar",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -2f), new Vector2(-4f, 54f));
            var headerImg = headerBar.gameObject.AddComponent<Image>();
            headerImg.sprite = HexagonUiFactory.GetHeaderBarSprite();
            headerImg.type = Image.Type.Sliced;

            var titlePip = CreateRect(headerBar, "TitlePip",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(32f, 0f), new Vector2(12f, 12f));
            var titlePipImg = titlePip.gameObject.AddComponent<Image>();
            titlePipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            titlePipImg.color = new Color(0.68f, 0.90f, 1f, 1f);

            var heading = CreateText(headerBar, "Title", "练习设置", _cjkFont, 24, TextAnchor.MiddleLeft, Color.white);
            AddShadow(heading);
            SetTopLeft(heading.rectTransform, 48f, -8f, 130f, 38f);

            var engTag = CreateText(headerBar, "EngTag", "PRACTICE", _titleFont, 15, TextAnchor.MiddleLeft, new Color(0.74f, 0.80f, 0.98f, 0.78f));
            SetTopLeft(engTag.rectTransform, 154f, -11f, 110f, 34f);

            var subtitle = CreateText(headerBar, "Subtitle", "拖动波形 / A·B 手柄实时预览 3D 轨道 · 应用后返回暂停界面，继续即从 A 前 3.0s 预备开始", _cjkFont, 13, TextAnchor.MiddleRight, new Color(0.84f, 0.82f, 0.95f, 0.88f));
            subtitle.rectTransform.anchorMin = new Vector2(0.24f, 0f);
            subtitle.rectTransform.anchorMax = new Vector2(1f, 1f);
            subtitle.rectTransform.offsetMin = Vector2.zero;
            subtitle.rectTransform.offsetMax = new Vector2(-28f, 0f);

            // 1,536-Bucket High-Precision Interactive Waveform A-B Timeline
            var waveRect = CreateRect(card, "WaveformTimeline",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -66f), new Vector2(-56f, 118f));
            var waveImg = waveRect.gameObject.AddComponent<RawImage>();
            waveImg.raycastTarget = true;
            _timelineWidget = waveRect.gameObject.AddComponent<PracticeTimelineWidget>();
            _timelineWidget.Initialize(waveImg);
            _timelineWidget.PreviewSeekRequested += ms =>
            {
                _previewCursorMs = ms;
                UpdateReadoutText();
                PreviewSeekRequested?.Invoke(ms);
            };
            _timelineWidget.MarkerChanged += (isStart, ms) =>
            {
                if (isStart) _draft.SegmentStartMs = ms;
                else _draft.SegmentEndMs = ms;
                _suppressCallbacks = true;
                _startInput.text = FormatTime(_draft.SegmentStartMs);
                _endInput.text = FormatTime(_draft.SegmentEndMs);
                _suppressCallbacks = false;
                UpdateReadoutText();
            };

            _timelineReadoutText = CreateText(card, "TimelineReadout", "0:00.000 / 0:00.000", _cjkFont, 14, TextAnchor.MiddleLeft, new Color(0.84f, 0.92f, 1f, 0.94f));
            SetTopLeft(_timelineReadoutText.rectTransform, 30f, -188f, 1016f, 24f);

            // Row 1: A Start & B End precise chamfered crystal editors + nudge chips
            float rowY = -220f;
            CreateAccentPip(card, new Vector2(34f, rowY - 19f), new Color(0.97f, 0.84f, 0.48f, 1f));
            var aLabel = CreateText(card, "ALabel", "A 起点", _cjkFont, 16, TextAnchor.MiddleLeft, new Color(0.98f, 0.86f, 0.54f, 1f));
            SetTopLeft(aLabel.rectTransform, 46f, rowY, 64f, 38f);
            _startInput = CreateTimeInput(card, "StartInput", new Vector2(110f, rowY), new Vector2(138f, 38f), new Color(0.97f, 0.84f, 0.48f, 0.85f), text => OnTimeInputEdited(true, text));
            CreateMiniChip(card, "A−1s", new Vector2(256f, rowY), new Vector2(58f, 38f), () => NudgeMarker(true, -1000.0), useNumericFont: true);
            CreateMiniChip(card, "A+1s", new Vector2(320f, rowY), new Vector2(58f, 38f), () => NudgeMarker(true, +1000.0), useNumericFont: true);
            CreateMiniChip(card, "设为当前", new Vector2(384f, rowY), new Vector2(92f, 38f), () => SetMarkerToCurrent(true));

            CreateAccentPip(card, new Vector2(548f, rowY - 19f), new Color(0.89f, 0.56f, 0.99f, 1f));
            var bLabel = CreateText(card, "BLabel", "B 终点", _cjkFont, 16, TextAnchor.MiddleLeft, new Color(0.90f, 0.62f, 1f, 1f));
            SetTopLeft(bLabel.rectTransform, 560f, rowY, 64f, 38f);
            _endInput = CreateTimeInput(card, "EndInput", new Vector2(624f, rowY), new Vector2(138f, 38f), new Color(0.89f, 0.56f, 0.99f, 0.85f), text => OnTimeInputEdited(false, text));
            CreateMiniChip(card, "B−1s", new Vector2(770f, rowY), new Vector2(58f, 38f), () => NudgeMarker(false, -1000.0), useNumericFont: true);
            CreateMiniChip(card, "B+1s", new Vector2(834f, rowY), new Vector2(58f, 38f), () => NudgeMarker(false, +1000.0), useNumericFont: true);
            CreateMiniChip(card, "设为当前", new Vector2(898f, rowY), new Vector2(92f, 38f), () => SetMarkerToCurrent(false));

            CreateSectionDivider(card, -268f);

            // Row 2: Playback Rate (0.25x .. 2.00x, 0.01x step) + highlighted preset chips
            rowY = -280f;
            _rateValueText = CreateText(card, "RateLabel", "倍率 1.00×", _cjkFont, 16, TextAnchor.MiddleLeft, Color.white);
            SetTopLeft(_rateValueText.rectTransform, 30f, rowY, 122f, 36f);
            CreateMiniChip(card, "−0.01", new Vector2(154f, rowY), new Vector2(64f, 36f), () => SetDraftRate(_draft.RateCenti - 1), useNumericFont: true);
            _rateSlider = CreateStyledSlider(card, "RateSlider", new Vector2(228f, rowY - 4f), new Vector2(334f, 28f), 25, 200, true, v => SetDraftRate(Mathf.RoundToInt(v)), new Color(0.55f, 0.84f, 0.98f, 1f));
            CreateMiniChip(card, "+0.01", new Vector2(572f, rowY), new Vector2(64f, 36f), () => SetDraftRate(_draft.RateCenti + 1), useNumericFont: true);

            _ratePresetImages = new Image[_ratePresetValues.Length];
            _ratePresetTexts = new Text[_ratePresetValues.Length];
            for (int i = 0; i < _ratePresetValues.Length; i++)
            {
                int preset = _ratePresetValues[i];
                var btn = CreateMiniChip(card, $"{preset / 100.0:0.00}×", new Vector2(656f + i * 78f, rowY), new Vector2(72f, 36f), () => SetDraftRate(preset), useNumericFont: true);
                _ratePresetImages[i] = btn.GetComponent<Image>();
                _ratePresetTexts[i] = btn.GetComponentInChildren<Text>();
            }

            // Row 3: Scroll Speed (1.0 .. 6.5) & Original-Speed Baseline Device Offset (-300 .. +300 ms)
            rowY = -330f;
            _scrollValueText = CreateText(card, "ScrollLabel", "流速 4.5", _cjkFont, 16, TextAnchor.MiddleLeft, Color.white);
            SetTopLeft(_scrollValueText.rectTransform, 30f, rowY, 108f, 36f);
            CreateMiniChip(card, "−", new Vector2(142f, rowY), new Vector2(44f, 36f), () => SetDraftScroll(_draft.BaseScrollSpeed - 0.1f), useNumericFont: true);
            _scrollSlider = CreateStyledSlider(card, "ScrollSlider", new Vector2(196f, rowY - 4f), new Vector2(216f, 28f), 10, 65, true, v => SetDraftScroll(v / 10f), new Color(0.74f, 0.64f, 0.98f, 1f));
            CreateMiniChip(card, "+", new Vector2(422f, rowY), new Vector2(44f, 36f), () => SetDraftScroll(_draft.BaseScrollSpeed + 0.1f), useNumericFont: true);

            _offsetValueText = CreateText(card, "OffsetLabel", "原速延迟 0ms", _cjkFont, 15, TextAnchor.MiddleLeft, Color.white);
            SetTopLeft(_offsetValueText.rectTransform, 502f, rowY, 214f, 36f);
            CreateMiniChip(card, "−5", new Vector2(720f, rowY), new Vector2(46f, 36f), () => SetDraftOffset(_draft.UserBaseOffsetMs - 5.0), useNumericFont: true);
            _offsetSlider = CreateStyledSlider(card, "OffsetSlider", new Vector2(776f, rowY - 4f), new Vector2(212f, 28f), -300, 300, true, v => SetDraftOffset(v), new Color(0.84f, 0.64f, 0.96f, 1f));
            CreateMiniChip(card, "+5", new Vector2(998f, rowY), new Vector2(46f, 36f), () => SetDraftOffset(_draft.UserBaseOffsetMs + 5.0), useNumericFont: true);

            CreateSectionDivider(card, -376f);

            // Row 4 & 5: 2x2 Crystal Toggle Switches with glowing diamond status pips
            rowY = -388f;
            CreateToggleChip(card, "LoopToggle", new Vector2(28f, rowY), new Vector2(496f, 46f), out _loopBtnImg, out _loopPipImg, out _loopBtnText, out _loopStateText, () => { _draft.LoopEnabled = !_draft.LoopEnabled; SyncToggleVisuals(); });
            CreateToggleChip(card, "AutoToggle", new Vector2(552f, rowY), new Vector2(496f, 46f), out _autoBtnImg, out _autoPipImg, out _autoBtnText, out _autoStateText, () => { _draft.AutoPlayEnabled = !_draft.AutoPlayEnabled; SyncToggleVisuals(); });

            rowY = -444f;
            CreateToggleChip(card, "PitchToggle", new Vector2(28f, rowY), new Vector2(496f, 46f), out _pitchBtnImg, out _pitchPipImg, out _pitchBtnText, out _pitchStateText, () => { _draft.PreservePitch = !_draft.PreservePitch; SyncToggleVisuals(); });
            CreateToggleChip(card, "FlowToggle", new Vector2(552f, rowY), new Vector2(496f, 46f), out _flowBtnImg, out _flowPipImg, out _flowBtnText, out _flowStateText, () => { _draft.ScrollFollowsRate = !_draft.ScrollFollowsRate; SyncToggleVisuals(); });

            // Row 6: Panel Opacity Slider (persisted, safe minimum 45%)
            rowY = -504f;
            _opacityValueText = CreateText(card, "OpacityLabel", "面板不透明度 88%", _cjkFont, 15, TextAnchor.MiddleLeft, new Color(0.86f, 0.84f, 0.96f, 0.92f));
            SetTopLeft(_opacityValueText.rectTransform, 30f, rowY, 206f, 32f);
            _opacitySlider = CreateStyledSlider(card, "OpacitySlider", new Vector2(244f, rowY - 3f), new Vector2(346f, 26f), 45, 98, true, v => SetDraftOpacity(v / 100f), new Color(0.68f, 0.78f, 0.98f, 1f));

            var noteHint = CreateText(card, "DspHint", "1.00× 原音直通 · 非 1.00× 自动缓存 Float32 变速音频", _cjkFont, 13, TextAnchor.MiddleRight, new Color(0.76f, 0.75f, 0.90f, 0.86f));
            SetTopLeft(noteHint.rectTransform, 610f, rowY, 436f, 32f);

            CreateSectionDivider(card, -546f);

            // Busy progress banner (shown while preparing speed audio cache)
            var busyRect = CreateRect(card, "BusyBanner",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 92f), new Vector2(580f, 38f));
            _busyBannerGo = busyRect.gameObject;
            var busyImg = busyRect.gameObject.AddComponent<Image>();
            busyImg.sprite = HexagonUiFactory.GetMiniChipActiveSprite();
            busyImg.type = Image.Type.Sliced;
            _busyBannerText = CreateText(busyRect, "Text", "正在准备变速音频缓存...", _cjkFont, 15, TextAnchor.MiddleCenter, Color.white);
            AddShadow(_busyBannerText);
            StretchFull(_busyBannerText.rectTransform);
            _busyBannerGo.SetActive(false);

            // Footer Retina Hexagonal Action Buttons: 取消 | 结束练习 (if active) | 应用修改
            CreateHexButton(card, "BtnCancelPractice", "取消", new Vector2(-318f, -274f), new Vector2(244f, 56f), HexagonUiFactory.GetSecondaryHexSprite(), 20, () => CancelPracticeRequested?.Invoke());
            var endBtn = CreateHexButton(card, "BtnEndPractice", "结束练习", new Vector2(0f, -274f), new Vector2(244f, 56f), HexagonUiFactory.GetSecondaryHexSprite(), 20, () => EndPracticeRequested?.Invoke());
            _endPracticeBtnGo = endBtn.gameObject;
            CreateHexButton(card, "BtnApplyPractice", "应用修改", new Vector2(318f, -274f), new Vector2(244f, 56f), HexagonUiFactory.GetPrimaryHexSprite(), 20, () => ApplyPracticeRequested?.Invoke(_draft));
        }

        private void BuildStatusToast(Transform root)
        {
            var toastRect = CreateRect(root, "PracticeStatusToast",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -20f), new Vector2(380f, 44f));
            _statusToastGo = toastRect.gameObject;
            var bg = _statusToastGo.AddComponent<Image>();
            bg.sprite = HexagonUiFactory.GetPracticeHexSprite();
            bg.type = Image.Type.Simple;
            bg.raycastTarget = false;
            _statusToastText = CreateText(toastRect, "Text", "", _cjkFont, 16, TextAnchor.MiddleCenter, Color.white);
            AddShadow(_statusToastText);
            StretchFull(_statusToastText.rectTransform);
            _statusToastGo.SetActive(false);
        }

        private void SyncControlsFromDraft()
        {
            _suppressCallbacks = true;
            _startInput.text = FormatTime(_draft.SegmentStartMs);
            _endInput.text = FormatTime(_draft.SegmentEndMs);
            _rateSlider.value = Mathf.Clamp(_draft.RateCenti, 25, 200);
            _scrollSlider.value = Mathf.Clamp(Mathf.RoundToInt(_draft.BaseScrollSpeed * 10f), 10, 65);
            _offsetSlider.value = Mathf.Clamp((float)_draft.UserBaseOffsetMs, -300f, 300f);
            _opacitySlider.value = Mathf.Clamp(Mathf.RoundToInt(_draft.PanelOpacity * 100f), 45, 98);
            _suppressCallbacks = false;

            UpdateRateScrollOffsetLabels();
            SyncToggleVisuals();
            ApplyOpacity(_draft.PanelOpacity);
            UpdateReadoutText();
            _timelineWidget.SetState(_previewCursorMs, _draft.SegmentStartMs, _draft.SegmentEndMs);
        }

        private void UpdateReadoutText()
        {
            double spanSec = Math.Max(0.0, (_draft.SegmentEndMs - _draft.SegmentStartMs) / 1000.0);
            _timelineReadoutText.text =
                $"预览位置 {FormatTime(_previewCursorMs)} / {FormatTime(_chartDurationMs)}   ·   片段长度 {spanSec:F3}s   ·   起点前预备 3.000s 现实墙钟";
        }

        private void UpdateRateScrollOffsetLabels()
        {
            double rate = _draft.RateCenti / 100.0;
            _rateValueText.text = $"倍率 {rate:F2}×";
            _scrollValueText.text = $"流速 {_draft.BaseScrollSpeed:F1}";
            double effOffset = HighRefreshClock.ComputeEffectiveDeviceOffsetMs(_draft.UserBaseOffsetMs, 0.0, rate);
            _offsetValueText.text = $"原速延迟 {_draft.UserBaseOffsetMs:+0;-0;0}ms (现 {effOffset:+0;-0;0})";
            _opacityValueText.text = $"面板不透明度 {Mathf.RoundToInt(_draft.PanelOpacity * 100f)}%";

            if (_ratePresetImages != null)
            {
                for (int i = 0; i < _ratePresetValues.Length; i++)
                {
                    bool active = _draft.RateCenti == _ratePresetValues[i];
                    _ratePresetImages[i].sprite = active ? HexagonUiFactory.GetMiniChipActiveSprite() : HexagonUiFactory.GetMiniChipSprite();
                    if (_ratePresetTexts != null && _ratePresetTexts[i] != null)
                        _ratePresetTexts[i].color = active ? Color.white : new Color(0.86f, 0.84f, 0.96f, 0.92f);
                }
            }
        }

        private void SyncToggleVisuals()
        {
            SetChipVisual(_loopBtnImg, _loopPipImg, _loopBtnText, _loopStateText, _draft.LoopEnabled,
                "A → B 片段循环", _draft.LoopEnabled ? "开启" : "关闭");
            SetChipVisual(_autoBtnImg, _autoPipImg, _autoBtnText, _autoStateText, _draft.AutoPlayEnabled,
                "自动播放 (AutoPlay)", _draft.AutoPlayEnabled ? "开启" : "关闭");
            SetChipVisual(_pitchBtnImg, _pitchPipImg, _pitchBtnText, _pitchStateText, _draft.PreservePitch,
                "倍速音高", _draft.PreservePitch ? "保持原调 (Signalsmith)" : "随倍速变调 (Sinc)");
            SetChipVisual(_flowBtnImg, _flowPipImg, _flowBtnText, _flowStateText, !_draft.ScrollFollowsRate,
                "谱面流速策略", _draft.ScrollFollowsRate ? "Note 同步变速" : "Note 流速恒定");
        }

        private static void SetChipVisual(Image img, Image pip, Text labelTxt, Text stateTxt, bool active, string title, string state)
        {
            img.sprite = active ? HexagonUiFactory.GetToggleOnSprite() : HexagonUiFactory.GetToggleOffSprite();
            pip.color = active ? new Color(0.68f, 0.95f, 1.00f, 1f) : new Color(0.55f, 0.50f, 0.68f, 0.65f);
            labelTxt.text = title;
            labelTxt.color = active ? Color.white : new Color(0.80f, 0.78f, 0.90f, 0.86f);
            stateTxt.text = state;
            stateTxt.color = active ? new Color(0.76f, 0.96f, 1f, 1f) : new Color(0.70f, 0.67f, 0.82f, 0.80f);
        }

        private void SetDraftRate(int rateCenti)
        {
            if (_suppressCallbacks) return;
            _draft.RateCenti = Mathf.Clamp(rateCenti, 25, 200);
            _suppressCallbacks = true;
            _rateSlider.value = _draft.RateCenti;
            _suppressCallbacks = false;
            UpdateRateScrollOffsetLabels();
        }

        private void SetDraftScroll(float scroll)
        {
            if (_suppressCallbacks) return;
            _draft.BaseScrollSpeed = Mathf.Clamp((float)Math.Round(scroll, 1), 1.0f, 6.5f);
            _suppressCallbacks = true;
            _scrollSlider.value = Mathf.RoundToInt(_draft.BaseScrollSpeed * 10f);
            _suppressCallbacks = false;
            UpdateRateScrollOffsetLabels();
        }

        private void SetDraftOffset(double offsetMs)
        {
            if (_suppressCallbacks) return;
            _draft.UserBaseOffsetMs = Math.Max(-300.0, Math.Min(300.0, Math.Round(offsetMs)));
            _suppressCallbacks = true;
            _offsetSlider.value = (float)_draft.UserBaseOffsetMs;
            _suppressCallbacks = false;
            UpdateRateScrollOffsetLabels();
        }

        private void SetDraftOpacity(float opacity)
        {
            if (_suppressCallbacks) return;
            _draft.PanelOpacity = Mathf.Clamp(opacity, 0.45f, 0.98f);
            PlayerPrefs.SetFloat(PrefKeyOpacity, _draft.PanelOpacity);
            PlayerPrefs.Save();
            ApplyOpacity(_draft.PanelOpacity);
            UpdateRateScrollOffsetLabels();
        }

        private void ApplyOpacity(float opacity)
        {
            if (_practicePanelGroup != null) _practicePanelGroup.alpha = opacity;
            if (_practiceBackdropImage != null)
                _practiceBackdropImage.color = new Color(0.08f, 0.06f, 0.16f, Mathf.Lerp(0.16f, 0.56f, (opacity - 0.45f) / 0.53f));
        }

        private void NudgeMarker(bool isStart, double deltaMs)
        {
            if (isStart)
            {
                _draft.SegmentStartMs = Math.Max(0.0, Math.Min(_draft.SegmentStartMs + deltaMs, _draft.SegmentEndMs - PracticeTransport.MinSegmentSpanMs));
                _previewCursorMs = _draft.SegmentStartMs;
            }
            else
            {
                _draft.SegmentEndMs = Math.Min(_chartDurationMs, Math.Max(_draft.SegmentEndMs + deltaMs, _draft.SegmentStartMs + PracticeTransport.MinSegmentSpanMs));
                _previewCursorMs = _draft.SegmentEndMs;
            }
            SyncControlsFromDraft();
            PreviewSeekRequested?.Invoke(_previewCursorMs);
        }

        private void SetMarkerToCurrent(bool isStart)
        {
            if (isStart)
                _draft.SegmentStartMs = Math.Max(0.0, Math.Min(_previewCursorMs, _draft.SegmentEndMs - PracticeTransport.MinSegmentSpanMs));
            else
                _draft.SegmentEndMs = Math.Min(_chartDurationMs, Math.Max(_previewCursorMs, _draft.SegmentStartMs + PracticeTransport.MinSegmentSpanMs));
            SyncControlsFromDraft();
        }

        private void OnTimeInputEdited(bool isStart, string raw)
        {
            if (_suppressCallbacks) return;
            if (!TryParseTimeMs(raw, out double ms))
            {
                SyncControlsFromDraft();
                return;
            }

            if (isStart)
            {
                _draft.SegmentStartMs = Math.Max(0.0, Math.Min(ms, _draft.SegmentEndMs - PracticeTransport.MinSegmentSpanMs));
                _previewCursorMs = _draft.SegmentStartMs;
            }
            else
            {
                _draft.SegmentEndMs = Math.Min(_chartDurationMs, Math.Max(ms, _draft.SegmentStartMs + PracticeTransport.MinSegmentSpanMs));
                _previewCursorMs = _draft.SegmentEndMs;
            }
            SyncControlsFromDraft();
            PreviewSeekRequested?.Invoke(_previewCursorMs);
        }

        public static bool TryParseTimeMs(string text, out double ms)
        {
            ms = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text.Trim().Split(':');
            if (parts.Length == 1)
            {
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec < 0) return false;
                ms = sec * 1000.0;
                return true;
            }
            if (parts.Length == 2)
            {
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double min) || min < 0) return false;
                if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec < 0 || sec >= 60.0) return false;
                ms = (min * 60.0 + sec) * 1000.0;
                return true;
            }
            return false;
        }

        public static string FormatTime(double ms)
        {
            double clamped = Math.Max(0.0, ms);
            int totalMs = (int)Math.Round(clamped);
            int min = totalMs / 60000;
            int sec = (totalMs / 1000) % 60;
            int rem = totalMs % 1000;
            return $"{min}:{sec:D2}.{rem:D3}";
        }

        private static void CreateAccentPip(Transform parent, Vector2 topLeftCenter, Color color)
        {
            var r = CreateRect(parent, "Pip", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), topLeftCenter, new Vector2(10f, 10f));
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetDiamondPipSprite();
            img.color = color;
            img.raycastTarget = false;
        }

        private static void CreateSectionDivider(Transform parent, float topY)
        {
            var left = CreateRect(parent, "DivL", new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(14f, topY), new Vector2(-42f, 1.2f));
            left.gameObject.AddComponent<Image>().color = new Color(0.80f, 0.76f, 0.96f, 0.24f);
            var right = CreateRect(parent, "DivR", new Vector2(0.5f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-14f, topY), new Vector2(-42f, 1.2f));
            right.gameObject.AddComponent<Image>().color = new Color(0.80f, 0.76f, 0.96f, 0.24f);
            var pip = CreateRect(parent, "DivPip", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, topY), new Vector2(7f, 7f));
            var img = pip.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetDiamondPipSprite();
            img.color = new Color(0.84f, 0.80f, 0.98f, 0.55f);
            img.raycastTarget = false;
        }

        private Button CreateHexButton(Transform parent, string name, string label, Vector2 centerPos, Vector2 size, Sprite sprite, int fontSize, Action onClick)
        {
            var rect = CreateRect(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), centerPos, size);
            var img = rect.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Simple;
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rect, "Label", label, _cjkFont, fontSize, TextAnchor.MiddleCenter, Color.white);
            AddShadow(txt);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private void CreateToggleChip(
            Transform parent,
            string name,
            Vector2 topLeftPos,
            Vector2 size,
            out Image img,
            out Image pipImg,
            out Text labelTxt,
            out Text stateTxt,
            Action onClick)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            img = rect.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetToggleOffSprite();
            img.type = Image.Type.Simple;
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            var pipRect = CreateRect(rect, "StatusPip",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(36f, 0f), new Vector2(12f, 12f));
            pipImg = pipRect.gameObject.AddComponent<Image>();
            pipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            pipImg.raycastTarget = false;

            labelTxt = CreateText(rect, "Label", "", _cjkFont, 15, TextAnchor.MiddleLeft, Color.white);
            AddShadow(labelTxt);
            labelTxt.rectTransform.anchorMin = new Vector2(0f, 0f);
            labelTxt.rectTransform.anchorMax = new Vector2(0.54f, 1f);
            labelTxt.rectTransform.offsetMin = new Vector2(54f, 0f);
            labelTxt.rectTransform.offsetMax = Vector2.zero;

            stateTxt = CreateText(rect, "State", "", _cjkFont, 15, TextAnchor.MiddleRight, Color.white);
            AddShadow(stateTxt);
            stateTxt.rectTransform.anchorMin = new Vector2(0.46f, 0f);
            stateTxt.rectTransform.anchorMax = new Vector2(1f, 1f);
            stateTxt.rectTransform.offsetMin = Vector2.zero;
            stateTxt.rectTransform.offsetMax = new Vector2(-34f, 0f);
        }

        private Button CreateMiniChip(Transform parent, string label, Vector2 topLeftPos, Vector2 size, Action onClick, bool useNumericFont = false)
        {
            var rect = CreateRect(parent, "Btn_" + label, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            var img = rect.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetMiniChipSprite();
            img.type = Image.Type.Sliced;
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rect, "Text", label, useNumericFont ? _numFont : _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            AddShadow(txt);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private InputField CreateTimeInput(Transform parent, string name, Vector2 topLeftPos, Vector2 size, Color accentColor, Action<string> onEndEdit)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            var bg = rect.gameObject.AddComponent<Image>();
            bg.sprite = HexagonUiFactory.GetInputFieldSprite();
            bg.type = Image.Type.Sliced;

            var accentBar = CreateRect(rect, "Accent", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(3f, 0f), new Vector2(3f, -12f));
            var accImg = accentBar.gameObject.AddComponent<Image>();
            accImg.color = accentColor;
            accImg.raycastTarget = false;

            var textComp = CreateText(rect, "Text", "0:00.000", _numFont, 17, TextAnchor.MiddleCenter, Color.white);
            textComp.supportRichText = false;
            StretchFull(textComp.rectTransform);

            var input = rect.gameObject.AddComponent<InputField>();
            input.textComponent = textComp;
            input.lineType = InputField.LineType.SingleLine;
            input.onEndEdit.AddListener(v => onEndEdit?.Invoke(v));
            return input;
        }

        private Slider CreateStyledSlider(Transform parent, string name, Vector2 topLeftPos, Vector2 size, float minVal, float maxVal, bool wholeNumbers, Action<float> onChanged, Color fillColor)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);

            var bg = CreateRect(rect, "Bg", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 5f));
            bg.gameObject.AddComponent<Image>().color = new Color(0.28f, 0.23f, 0.44f, 0.88f);

            var fillArea = CreateRect(rect, "FillArea", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 5f));
            var fill = CreateRect(fillArea, "Fill", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            fill.gameObject.AddComponent<Image>().color = fillColor;

            var handleArea = CreateRect(rect, "HandleArea", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 22f));
            var handle = CreateRect(handleArea, "Handle", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(22f, 0f));
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.sprite = HexagonUiFactory.GetDiamondKnobSprite();
            handleImg.type = Image.Type.Simple;
            handleImg.preserveAspect = true;
            handleImg.color = Color.white;

            var slider = rect.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImg;
            slider.minValue = minVal;
            slider.maxValue = maxVal;
            slider.wholeNumbers = wholeNumbers;
            slider.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            return slider;
        }

        private static void SetTopLeft(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
        }

        private static RectTransform CreateRect(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var r = go.AddComponent<RectTransform>();
            r.anchorMin = anchorMin;
            r.anchorMax = anchorMax;
            r.pivot = pivot;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            return r;
        }

        private static Text CreateText(Transform parent, string name, string content, Font font, int size, TextAnchor align, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.text = content;
            t.font = font;
            t.fontSize = size;
            t.alignment = align;
            t.color = color;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private static void AddShadow(Text text)
        {
            var s = text.gameObject.AddComponent<Shadow>();
            s.effectColor = new Color(0.05f, 0.04f, 0.12f, 0.72f);
            s.effectDistance = new Vector2(1.4f, -1.4f);
        }

        private static void StretchFull(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
