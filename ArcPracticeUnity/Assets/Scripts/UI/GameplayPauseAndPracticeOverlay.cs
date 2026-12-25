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
        public double PreviewCursorMs;
        public bool UsePreviewCursorAsResumePoint;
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
    /// bottom-right 练习 button) + ultra-transparent Arcaea crystal Practice Settings Panel (matching Image #15)
    /// where the 3D gameplay track remains clearly visible right through the controls.
    /// </summary>
    public sealed class GameplayPauseAndPracticeOverlay
    {
        private const string PrefKeyOpacity = "ArcPractice.PanelOpacityV2";
        private const float DefaultPanelOpacity = 0.22f;
        private const float MinPanelOpacity = 0.00f;
        private const float MaxPanelOpacity = 0.85f;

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

        private const float SettingsCollapsedHeight = 194f;
        private const float SettingsExpandedHeight = 290f;

        // Practice Settings Panel
        private GameObject _practicePanelRoot;
        private RectTransform _practicePanelRect;
        private RectTransform _settingsCardRect;
        private RectTransform _waveformCardRect;
        private RectTransform _waveformTimelineRect;
        private Image _practiceBackdropImage;
        private Image _practiceCardFillImage;
        private Image _waveformCardFillImage;
        private CanvasGroup _practicePanelGroup;
        private PracticeTimelineWidget _timelineWidget;
        private Text _timelineReadoutText;

        private GameObject _advancedSectionGo;
        private bool _advancedExpanded;
        private RectTransform _cancelBtnRect;
        private RectTransform _advancedBtnRect;
        private Image _advancedBtnImg;
        private Text _advancedBtnText;
        private RectTransform _endPracticeBtnRect;
        private RectTransform _applyBtnRect;

        private InputField _startInput;
        private InputField _endInput;
        private Text _rateValueText;
        private Slider _rateSlider;
        private readonly int[] _ratePresetValues = { 50, 75, 80, 100, 150 };
        private Image[] _ratePresetImages;
        private Text[] _ratePresetTexts;

        private Text _scrollValueText;
        private Slider _scrollSlider;
        private Text _offsetValueText;
        private Slider _offsetSlider;
        private Text _opacityValueText;
        private Slider _opacitySlider;

        private Image _loopRowBgImg;
        private Image _loopCheckImg;
        private Text _loopBtnText;

        private Image _autoRowBgImg;
        private Image _autoCheckImg;
        private Text _autoBtnText;

        private Image _pitchRowBgImg;
        private Image _pitchCheckImg;
        private Text _pitchBtnText;

        private Image _flowRowBgImg;
        private Image _flowCheckImg;
        private Text _flowBtnText;

        private GameObject _endPracticeBtnGo;
        private GameObject _busyBannerGo;
        private Text _busyBannerText;

        private PracticePanelDraft _draft;
        private double _chartDurationMs = 60000.0;
        private double _previewCursorMs;
        private bool _cursorScrubbedByUser;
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
        public float SavedPanelOpacity => Mathf.Clamp(PlayerPrefs.GetFloat(PrefKeyOpacity, DefaultPanelOpacity), MinPanelOpacity, MaxPanelOpacity);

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
                    bool customCursor = Math.Abs(transport.ActiveResumeStartMs - transport.SegmentStartMs) > 50.0;
                    string startStr = customCursor
                        ? $"定位 {FormatTime(transport.ActiveResumeStartMs)}  |  范围 {FormatTime(transport.SegmentStartMs)}→{FormatTime(transport.SegmentEndMs)}"
                        : $"{FormatTime(transport.SegmentStartMs)} → {FormatTime(transport.SegmentEndMs)}";
                    string leadHint = transport.HasPendingLeadInResume
                        ? $" · 点击「返回」从 {FormatTime(transport.ActiveResumeStartMs)} 前 3.0s 预备开始"
                        : "";
                    _pausePracticeBadgeText.text =
                        $"练习中  {startStr}  |  {speedConfig.FormattedRate}  |  {loopStr}{leadHint}";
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
            _cursorScrubbedByUser = false;
            _practiceCurrentlyActive = practiceActive;

            if (_pauseRoot != null) _pauseRoot.SetActive(false);
            if (_practicePanelRoot != null) _practicePanelRoot.SetActive(true);
            if (_busyBannerGo != null) _busyBannerGo.SetActive(false);
            if (_endPracticeBtnGo != null) _endPracticeBtnGo.SetActive(practiceActive);

            // Reset advanced settings to collapsed each time panel opens so default view stays minimal & unobstructed
            SetAdvancedExpanded(false);
            LayoutFooterButtons();
            UpdatePanelVerticalLayout();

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
            const float panelWidth = 1076f;
            const float defaultWaveformCardHeight = 176f;

            var panelRoot = CreateRect(root, "PracticeSettingsPanel", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _practicePanelRoot = panelRoot.gameObject;
            _practicePanelRect = panelRoot;
            _practiceBackdropImage = _practicePanelRoot.AddComponent<Image>();
            _practiceBackdropImage.color = new Color(0.06f, 0.04f, 0.14f, 0.18f);
            _practiceBackdropImage.raycastTarget = true;

            // Upper compact 3D-beveled crystal settings panel (no title bar; positioned cleanly above the judgment line)
            var card = CreateRect(panelRoot, "GlassCard",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 200f), new Vector2(panelWidth, SettingsCollapsedHeight));
            _settingsCardRect = card;
            _practicePanelGroup = card.gameObject.AddComponent<CanvasGroup>();
            _practicePanelGroup.alpha = 1f;

            // Inset glass fill snugly inside the 3D outer shadow & beveled rim
            var fillLayer = CreateRect(card, "GlassFillTint", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-18f, -18f));
            _practiceCardFillImage = fillLayer.gameObject.AddComponent<Image>();
            _practiceCardFillImage.sprite = HexagonUiFactory.GetTranslucentPanelFillSprite();
            _practiceCardFillImage.type = Image.Type.Sliced;
            _practiceCardFillImage.color = new Color(0.11f, 0.08f, 0.22f, 0.20f);
            _practiceCardFillImage.raycastTarget = false;

            var cardBg = card.gameObject.AddComponent<Image>();
            cardBg.sprite = HexagonUiFactory.GetTranslucentPanelBorderSprite();
            cardBg.type = Image.Type.Sliced;
            cardBg.color = Color.white;

            // Row 1: Playback Rate (0.25x .. 2.00x, 0.01x step) + highlighted preset chips (0.50x, 0.75x, 0.80x, 1.00x, 1.50x)
            float rowY = -20f;
            _rateValueText = CreateText(card, "RateLabel", "倍率 1.00×", _cjkFont, 16, TextAnchor.MiddleLeft, Color.white);
            AddStrongShadow(_rateValueText);
            SetTopLeft(_rateValueText.rectTransform, 32f, rowY, 120f, 36f);
            CreateMiniChip(card, "−0.01", new Vector2(154f, rowY), new Vector2(64f, 36f), () => SetDraftRate(_draft.RateCenti - 1), useNumericFont: true);
            _rateSlider = CreateStyledSlider(card, "RateSlider", new Vector2(228f, rowY - 4f), new Vector2(334f, 28f), 25, 200, true, v => SetDraftRate(Mathf.RoundToInt(v)), new Color(0.68f, 0.88f, 1.00f, 0.94f));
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

            // Row 2: 4 Compact Crystal Checkboxes on a single row (A->B Loop placed on the far right!)
            rowY = -68f;
            const float cbWidth = 245f;
            const float cbGap = 12f;
            CreateCheckboxItem(card, "AutoCheckbox", "自动播放 (Auto)", new Vector2(30f + 0f * (cbWidth + cbGap), rowY), new Vector2(cbWidth, 38f), out _autoRowBgImg, out _autoCheckImg, out _autoBtnText, () => { _draft.AutoPlayEnabled = !_draft.AutoPlayEnabled; SyncToggleVisuals(); });
            CreateCheckboxItem(card, "PitchCheckbox", "保持原调", new Vector2(30f + 1f * (cbWidth + cbGap), rowY), new Vector2(cbWidth, 38f), out _pitchRowBgImg, out _pitchCheckImg, out _pitchBtnText, () => { _draft.PreservePitch = !_draft.PreservePitch; SyncToggleVisuals(); });
            CreateCheckboxItem(card, "FlowCheckbox", "Note 流速恒定", new Vector2(30f + 2f * (cbWidth + cbGap), rowY), new Vector2(cbWidth, 38f), out _flowRowBgImg, out _flowCheckImg, out _flowBtnText, () => { _draft.ScrollFollowsRate = !_draft.ScrollFollowsRate; SyncToggleVisuals(); });
            CreateCheckboxItem(card, "LoopCheckbox", "A→B 片段循环", new Vector2(30f + 3f * (cbWidth + cbGap), rowY), new Vector2(cbWidth, 38f), out _loopRowBgImg, out _loopCheckImg, out _loopBtnText, () => { _draft.LoopEnabled = !_draft.LoopEnabled; SyncToggleVisuals(); });

            CreateSectionDivider(card, -116f);

            // Collapsible Advanced Settings container (hidden by default; revealed via 「高级设置」 button)
            var advRect = CreateRect(card, "AdvancedSection",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -124f), new Vector2(0f, 92f));
            _advancedSectionGo = advRect.gameObject;

            // Advanced Row 1: Scroll Speed (1.0 .. 6.5) & Original-Speed Baseline Device Offset (-300 .. +300 ms)
            float advY = -4f;
            _scrollValueText = CreateText(advRect, "ScrollLabel", "流速 4.5", _cjkFont, 16, TextAnchor.MiddleLeft, Color.white);
            AddStrongShadow(_scrollValueText);
            SetTopLeft(_scrollValueText.rectTransform, 32f, advY, 108f, 36f);
            CreateMiniChip(advRect, "−", new Vector2(144f, advY), new Vector2(44f, 36f), () => SetDraftScroll(_draft.BaseScrollSpeed - 0.1f), useNumericFont: true);
            _scrollSlider = CreateStyledSlider(advRect, "ScrollSlider", new Vector2(198f, advY - 4f), new Vector2(214f, 28f), 10, 65, true, v => SetDraftScroll(v / 10f), new Color(0.82f, 0.70f, 1.00f, 0.94f));
            CreateMiniChip(advRect, "+", new Vector2(422f, advY), new Vector2(44f, 36f), () => SetDraftScroll(_draft.BaseScrollSpeed + 0.1f), useNumericFont: true);

            _offsetValueText = CreateText(advRect, "OffsetLabel", "原速延迟 0ms", _cjkFont, 15, TextAnchor.MiddleLeft, Color.white);
            AddStrongShadow(_offsetValueText);
            SetTopLeft(_offsetValueText.rectTransform, 502f, advY, 214f, 36f);
            CreateMiniChip(advRect, "−5", new Vector2(720f, advY), new Vector2(46f, 36f), () => SetDraftOffset(_draft.UserBaseOffsetMs - 5.0), useNumericFont: true);
            _offsetSlider = CreateStyledSlider(advRect, "OffsetSlider", new Vector2(776f, advY - 4f), new Vector2(212f, 28f), -300, 300, true, v => SetDraftOffset(v), new Color(0.88f, 0.72f, 1.00f, 0.94f));
            CreateMiniChip(advRect, "+5", new Vector2(998f, advY), new Vector2(46f, 36f), () => SetDraftOffset(_draft.UserBaseOffsetMs + 5.0), useNumericFont: true);

            // Advanced Row 2: Background Glass Opacity Slider + DSP hint
            advY = -48f;
            _opacityValueText = CreateText(advRect, "OpacityLabel", "背景浓度 22%", _cjkFont, 15, TextAnchor.MiddleLeft, new Color(0.95f, 0.94f, 1f, 0.96f));
            AddStrongShadow(_opacityValueText);
            SetTopLeft(_opacityValueText.rectTransform, 32f, advY, 188f, 30f);
            _opacitySlider = CreateStyledSlider(advRect, "OpacitySlider", new Vector2(224f, advY - 2f), new Vector2(346f, 26f), 0, 85, true, v => SetDraftOpacity(v / 100f), new Color(0.76f, 0.84f, 1.00f, 0.92f));

            var noteHint = CreateText(advRect, "DspHint", "1.00× 原音直通 · 非 1.00× 自动缓存 Float32 变速音频", _cjkFont, 13, TextAnchor.MiddleRight, new Color(0.92f, 0.91f, 1f, 0.92f));
            AddStrongShadow(noteHint);
            SetTopLeft(noteHint.rectTransform, 588f, advY, 456f, 30f);

            CreateSectionDivider(advRect, -86f);
            _advancedSectionGo.SetActive(false);

            // Footer Airy Translucent Hexagonal Action Buttons anchored cleanly to bottom of GlassCard:
            // 取消 | 高级设置 ▾ | 结束练习 (when active) | 应用修改
            var cancelBtn = CreateBottomHexButton(card, "BtnCancelPractice", "取消", new Vector2(-330f, 42f), new Vector2(224f, 48f), HexagonUiFactory.GetTranslucentSecondaryHexSprite(), 19, () => CancelPracticeRequested?.Invoke());
            _cancelBtnRect = cancelBtn.GetComponent<RectTransform>();

            var advBtn = CreateBottomHexButton(card, "BtnAdvancedSettings", "高级设置 ▾", new Vector2(0f, 42f), new Vector2(224f, 48f), HexagonUiFactory.GetTranslucentSecondaryHexSprite(), 19, () =>
            {
                SetAdvancedExpanded(!_advancedExpanded);
                UpdatePanelVerticalLayout();
            });
            _advancedBtnRect = advBtn.GetComponent<RectTransform>();
            _advancedBtnImg = advBtn.GetComponent<Image>();
            _advancedBtnText = advBtn.GetComponentInChildren<Text>();

            var endBtn = CreateBottomHexButton(card, "BtnEndPractice", "结束练习", new Vector2(124f, 42f), new Vector2(216f, 48f), HexagonUiFactory.GetTranslucentSecondaryHexSprite(), 19, () => EndPracticeRequested?.Invoke());
            _endPracticeBtnGo = endBtn.gameObject;
            _endPracticeBtnRect = endBtn.GetComponent<RectTransform>();

            var applyBtn = CreateBottomHexButton(card, "BtnApplyPractice", "应用修改", new Vector2(330f, 42f), new Vector2(224f, 48f), HexagonUiFactory.GetTranslucentPrimaryHexSprite(), 19, () =>
            {
                _draft.PreviewCursorMs = _previewCursorMs;
                _draft.UsePreviewCursorAsResumePoint = _cursorScrubbedByUser;
                ApplyPracticeRequested?.Invoke(_draft);
            });
            _applyBtnRect = applyBtn.GetComponent<RectTransform>();

            // Busy progress banner (centered overlay over settings card while preparing speed audio cache)
            var busyRect = CreateRect(card, "BusyBanner",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(580f, 42f));
            _busyBannerGo = busyRect.gameObject;
            var busyImg = busyRect.gameObject.AddComponent<Image>();
            busyImg.sprite = HexagonUiFactory.GetTranslucentChipActiveSprite();
            busyImg.type = Image.Type.Sliced;
            _busyBannerText = CreateText(busyRect, "Text", "正在准备变速音频缓存...", _cjkFont, 15, TextAnchor.MiddleCenter, Color.white);
            AddStrongShadow(_busyBannerText);
            StretchFull(_busyBannerText.rectTransform);
            _busyBannerGo.SetActive(false);

            // Lower 3D-beveled Waveform Dock positioned below the settings panel & below the judgment line,
            // containing A/B segment controls directly above the readout & interactive waveform!
            var waveCard = CreateRect(panelRoot, "WaveformDockCard",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 6f), new Vector2(panelWidth, defaultWaveformCardHeight));
            _waveformCardRect = waveCard;

            var waveFillLayer = CreateRect(waveCard, "WaveformFillTint", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-18f, -18f));
            _waveformCardFillImage = waveFillLayer.gameObject.AddComponent<Image>();
            _waveformCardFillImage.sprite = HexagonUiFactory.GetTranslucentPanelFillSprite();
            _waveformCardFillImage.type = Image.Type.Sliced;
            _waveformCardFillImage.color = new Color(0.11f, 0.08f, 0.22f, 0.20f);
            _waveformCardFillImage.raycastTarget = false;

            var waveCardBg = waveCard.gameObject.AddComponent<Image>();
            waveCardBg.sprite = HexagonUiFactory.GetTranslucentPanelBorderSprite();
            waveCardBg.type = Image.Type.Sliced;
            waveCardBg.color = Color.white;

            // A Start & B End precise crystal editors directly above the waveform
            float abY = -14f;
            CreateAccentPip(waveCard, new Vector2(36f, abY - 16f), new Color(0.98f, 0.86f, 0.50f, 1f));
            var aLabel = CreateText(waveCard, "ALabel", "A 起点", _cjkFont, 15, TextAnchor.MiddleLeft, new Color(1.00f, 0.90f, 0.58f, 1f));
            AddStrongShadow(aLabel);
            SetTopLeft(aLabel.rectTransform, 48f, abY, 60f, 32f);
            _startInput = CreateTimeInput(waveCard, "StartInput", new Vector2(108f, abY), new Vector2(134f, 32f), new Color(0.98f, 0.86f, 0.50f, 0.92f), text => OnTimeInputEdited(true, text));
            CreateMiniChip(waveCard, "A−1s", new Vector2(250f, abY), new Vector2(56f, 32f), () => NudgeMarker(true, -1000.0), useNumericFont: true);
            CreateMiniChip(waveCard, "A+1s", new Vector2(312f, abY), new Vector2(56f, 32f), () => NudgeMarker(true, +1000.0), useNumericFont: true);
            CreateMiniChip(waveCard, "设为当前", new Vector2(374f, abY), new Vector2(88f, 32f), () => SetMarkerToCurrent(true));

            CreateAccentPip(waveCard, new Vector2(604f, abY - 16f), new Color(0.92f, 0.62f, 1f, 1f));
            var bLabel = CreateText(waveCard, "BLabel", "B 终点", _cjkFont, 15, TextAnchor.MiddleLeft, new Color(0.94f, 0.70f, 1f, 1f));
            AddStrongShadow(bLabel);
            SetTopLeft(bLabel.rectTransform, 616f, abY, 60f, 32f);
            _endInput = CreateTimeInput(waveCard, "EndInput", new Vector2(676f, abY), new Vector2(134f, 32f), new Color(0.92f, 0.62f, 1f, 0.92f), text => OnTimeInputEdited(false, text));
            CreateMiniChip(waveCard, "B−1s", new Vector2(818f, abY), new Vector2(56f, 32f), () => NudgeMarker(false, -1000.0), useNumericFont: true);
            CreateMiniChip(waveCard, "B+1s", new Vector2(880f, abY), new Vector2(56f, 32f), () => NudgeMarker(false, +1000.0), useNumericFont: true);
            CreateMiniChip(waveCard, "设为当前", new Vector2(942f, abY), new Vector2(96f, 32f), () => SetMarkerToCurrent(false));

            _timelineReadoutText = CreateText(waveCard, "TimelineReadout", "0:00.000 / 0:00.000", _cjkFont, 13, TextAnchor.MiddleLeft, new Color(0.94f, 0.97f, 1f, 0.98f));
            AddStrongShadow(_timelineReadoutText);
            SetTopLeft(_timelineReadoutText.rectTransform, 32f, -49f, 1012f, 19f);

            // 1,536-Bucket High-Precision Translucent Interactive Waveform A-B Timeline
            var waveRect = CreateRect(waveCard, "WaveformTimeline",
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero);
            waveRect.offsetMin = new Vector2(30f, 14f);
            waveRect.offsetMax = new Vector2(-30f, -71f);
            _waveformTimelineRect = waveRect;
            var waveImg = waveRect.gameObject.AddComponent<RawImage>();
            waveImg.raycastTarget = true;
            _timelineWidget = waveRect.gameObject.AddComponent<PracticeTimelineWidget>();
            _timelineWidget.Initialize(waveImg);
            _timelineWidget.PlayheadScrubbed += ms =>
            {
                _previewCursorMs = ms;
                _cursorScrubbedByUser = true;
                UpdateReadoutText();
            };
            _timelineWidget.PreviewSeekRequested += ms =>
            {
                _previewCursorMs = ms;
                UpdateReadoutText();
                PreviewSeekRequested?.Invoke(ms);
            };
            _timelineWidget.MarkerChanged += (isStart, ms) =>
            {
                if (isStart)
                {
                    _draft.SegmentStartMs = ms;
                    _cursorScrubbedByUser = false;
                }
                else
                {
                    _draft.SegmentEndMs = ms;
                }
                _suppressCallbacks = true;
                _startInput.text = FormatTime(_draft.SegmentStartMs);
                _endInput.text = FormatTime(_draft.SegmentEndMs);
                _suppressCallbacks = false;
                UpdateReadoutText();
            };
        }

        public void SetAdvancedExpanded(bool expanded)
        {
            _advancedExpanded = expanded;
            if (_advancedSectionGo != null)
                _advancedSectionGo.SetActive(expanded);
            if (_settingsCardRect != null)
                _settingsCardRect.sizeDelta = new Vector2(_settingsCardRect.sizeDelta.x, expanded ? SettingsExpandedHeight : SettingsCollapsedHeight);
            if (_advancedBtnText != null)
                _advancedBtnText.text = expanded ? "高级设置 ▴" : "高级设置 ▾";
            if (_advancedBtnImg != null)
                _advancedBtnImg.sprite = expanded
                    ? HexagonUiFactory.GetTranslucentPrimaryHexSprite()
                    : HexagonUiFactory.GetTranslucentSecondaryHexSprite();
        }

        private void LayoutFooterButtons()
        {
            if (_cancelBtnRect == null || _advancedBtnRect == null || _applyBtnRect == null) return;
            const float btnY = 42f;
            const float btnH = 48f;

            if (_practiceCurrentlyActive && _endPracticeBtnRect != null)
            {
                _cancelBtnRect.anchoredPosition = new Vector2(-368f, btnY);
                _cancelBtnRect.sizeDelta = new Vector2(214f, btnH);
                _advancedBtnRect.anchoredPosition = new Vector2(-123f, btnY);
                _advancedBtnRect.sizeDelta = new Vector2(214f, btnH);
                _endPracticeBtnRect.anchoredPosition = new Vector2(123f, btnY);
                _endPracticeBtnRect.sizeDelta = new Vector2(214f, btnH);
                _applyBtnRect.anchoredPosition = new Vector2(368f, btnY);
                _applyBtnRect.sizeDelta = new Vector2(214f, btnH);
            }
            else
            {
                _cancelBtnRect.anchoredPosition = new Vector2(-330f, btnY);
                _cancelBtnRect.sizeDelta = new Vector2(224f, btnH);
                _advancedBtnRect.anchoredPosition = new Vector2(0f, btnY);
                _advancedBtnRect.sizeDelta = new Vector2(224f, btnH);
                _applyBtnRect.anchoredPosition = new Vector2(330f, btnY);
                _applyBtnRect.sizeDelta = new Vector2(224f, btnH);
            }
        }

        private void UpdatePanelVerticalLayout()
        {
            if (_practicePanelRect == null || _settingsCardRect == null || _waveformCardRect == null) return;

            float panelHeight = _practicePanelRect.rect.height;
            if (panelHeight < 100f) panelHeight = 720f;

            // Project the 3D Critical Judgment Line (0, 0.02, 0) into canvas coordinates so the
            // waveform dock (with A/B controls above waveform) sits cleanly below the judgment line
            // and the compact settings panel sits above it.
            float critYFromBottom = panelHeight * 0.194f;
            var cam = Camera.main;
            if (cam != null)
            {
                Vector3 vpCrit = cam.WorldToViewportPoint(new Vector3(0f, 0.02f, 0f));
                if (vpCrit.z > 0f && vpCrit.y > 0.05f && vpCrit.y < 0.6f)
                    critYFromBottom = vpCrit.y * panelHeight;
            }

            float settingsH = _settingsCardRect.sizeDelta.y;
            float waveBottom;
            float waveCardH;
            float settingsBottom;

            if (critYFromBottom >= 170f)
            {
                // 4:3 / iPad & tall viewports: entire waveform dock sits cleanly below judgment line,
                // keeping the judgment line visible in the open strip between the two 3D crystal frames.
                waveBottom = 6f;
                waveCardH = Mathf.Clamp(critYFromBottom - waveBottom - 6f, 152f, 176f);
                settingsBottom = Mathf.Max(waveBottom + waveCardH + 14f, critYFromBottom + 14f);
            }
            else
            {
                // 16:9 / wide viewports: compact waveform dock at bottom while avoiding top HUD overlap
                waveBottom = 6f;
                waveCardH = Mathf.Clamp(critYFromBottom + 44f, 146f, 160f);
                settingsBottom = waveBottom + waveCardH + 10f;
            }

            float maxSettingsBottom = Mathf.Max(waveBottom + waveCardH + 8f, panelHeight - settingsH - 16f);
            settingsBottom = Mathf.Min(settingsBottom, maxSettingsBottom);

            _waveformCardRect.anchoredPosition = new Vector2(0f, waveBottom);
            _waveformCardRect.sizeDelta = new Vector2(_waveformCardRect.sizeDelta.x, waveCardH);
            _settingsCardRect.anchoredPosition = new Vector2(0f, settingsBottom);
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
            _opacitySlider.value = Mathf.Clamp(Mathf.RoundToInt(_draft.PanelOpacity * 100f), 0, 85);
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
            string resumeHint = _cursorScrubbedByUser
                ? $"应用后定位于 {FormatTime(_previewCursorMs)}（继续前 3.0s 预备）"
                : "起点前预备 3.000s 现实墙钟";
            _timelineReadoutText.text =
                $"预览位置 {FormatTime(_previewCursorMs)} / {FormatTime(_chartDurationMs)}   ·   片段长度 {spanSec:F3}s   ·   {resumeHint}";
        }

        private void UpdateRateScrollOffsetLabels()
        {
            double rate = _draft.RateCenti / 100.0;
            _rateValueText.text = $"倍率 {rate:F2}×";
            _scrollValueText.text = $"流速 {_draft.BaseScrollSpeed:F1}";
            double effOffset = HighRefreshClock.ComputeEffectiveDeviceOffsetMs(_draft.UserBaseOffsetMs, 0.0, rate);
            _offsetValueText.text = $"原速延迟 {_draft.UserBaseOffsetMs:+0;-0;0}ms (现 {effOffset:+0;-0;0})";
            _opacityValueText.text = $"背景浓度 {Mathf.RoundToInt(_draft.PanelOpacity * 100f)}%";

            if (_ratePresetImages != null)
            {
                for (int i = 0; i < _ratePresetValues.Length; i++)
                {
                    bool active = _draft.RateCenti == _ratePresetValues[i];
                    _ratePresetImages[i].sprite = active ? HexagonUiFactory.GetTranslucentChipActiveSprite() : HexagonUiFactory.GetTranslucentChipSprite();
                    if (_ratePresetTexts != null && _ratePresetTexts[i] != null)
                        _ratePresetTexts[i].color = active ? Color.white : new Color(0.94f, 0.92f, 1f, 0.96f);
                }
            }
        }

        private void SyncToggleVisuals()
        {
            SetCheckboxVisual(_loopRowBgImg, _loopCheckImg, _loopBtnText, _draft.LoopEnabled);
            SetCheckboxVisual(_autoRowBgImg, _autoCheckImg, _autoBtnText, _draft.AutoPlayEnabled);
            SetCheckboxVisual(_pitchRowBgImg, _pitchCheckImg, _pitchBtnText, _draft.PreservePitch);
            SetCheckboxVisual(_flowRowBgImg, _flowCheckImg, _flowBtnText, !_draft.ScrollFollowsRate);
        }

        private static void SetCheckboxVisual(Image rowBgImg, Image checkImg, Text labelTxt, bool isChecked)
        {
            if (rowBgImg != null)
                rowBgImg.sprite = isChecked ? HexagonUiFactory.GetTranslucentChipActiveSprite() : HexagonUiFactory.GetTranslucentChipSprite();
            if (checkImg != null)
                checkImg.sprite = isChecked ? HexagonUiFactory.GetCheckboxOnSprite() : HexagonUiFactory.GetCheckboxOffSprite();
            if (labelTxt != null)
                labelTxt.color = isChecked ? Color.white : new Color(0.90f, 0.88f, 0.98f, 0.90f);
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
            _draft.PanelOpacity = Mathf.Clamp(opacity, MinPanelOpacity, MaxPanelOpacity);
            PlayerPrefs.SetFloat(PrefKeyOpacity, _draft.PanelOpacity);
            PlayerPrefs.Save();
            ApplyOpacity(_draft.PanelOpacity);
            UpdateRateScrollOffsetLabels();
        }

        private void ApplyOpacity(float opacity)
        {
            float t = Mathf.Clamp01((opacity - MinPanelOpacity) / Mathf.Max(0.01f, MaxPanelOpacity - MinPanelOpacity));
            // Keep CanvasGroup at 1.0 so text, borders, waveform peaks & diamond knobs remain 100% razor-sharp!
            if (_practicePanelGroup != null) _practicePanelGroup.alpha = 1f;
            Color fillCol = new Color(0.09f, 0.07f, 0.19f, Mathf.Lerp(0.02f, 0.76f, t));
            if (_practiceCardFillImage != null)
                _practiceCardFillImage.color = fillCol;
            if (_waveformCardFillImage != null)
                _waveformCardFillImage.color = fillCol;
            if (_practiceBackdropImage != null)
                _practiceBackdropImage.color = new Color(0.06f, 0.04f, 0.14f, Mathf.Lerp(0.06f, 0.48f, t));
            _timelineWidget?.SetGlassOpacity(t);
        }

        private void NudgeMarker(bool isStart, double deltaMs)
        {
            if (isStart)
            {
                _draft.SegmentStartMs = Math.Max(0.0, Math.Min(_draft.SegmentStartMs + deltaMs, _draft.SegmentEndMs - PracticeTransport.MinSegmentSpanMs));
                _previewCursorMs = _draft.SegmentStartMs;
                _cursorScrubbedByUser = false;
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
            {
                _draft.SegmentStartMs = Math.Max(0.0, Math.Min(_previewCursorMs, _draft.SegmentEndMs - PracticeTransport.MinSegmentSpanMs));
                _cursorScrubbedByUser = false;
            }
            else
            {
                _draft.SegmentEndMs = Math.Min(_chartDurationMs, Math.Max(_previewCursorMs, _draft.SegmentStartMs + PracticeTransport.MinSegmentSpanMs));
            }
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
                _cursorScrubbedByUser = false;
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
            // Subtle 3D engraved groove: dark upper shadow hairline + luminous lower specular rim
            var leftDark = CreateRect(parent, "DivLDark", new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(16f, topY + 0.8f), new Vector2(-46f, 1.2f));
            leftDark.gameObject.AddComponent<Image>().color = new Color(0.06f, 0.04f, 0.16f, 0.42f);
            var left = CreateRect(parent, "DivL", new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(16f, topY - 0.5f), new Vector2(-46f, 1.2f));
            left.gameObject.AddComponent<Image>().color = new Color(0.88f, 0.86f, 1.00f, 0.34f);

            var rightDark = CreateRect(parent, "DivRDark", new Vector2(0.5f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-16f, topY + 0.8f), new Vector2(-46f, 1.2f));
            rightDark.gameObject.AddComponent<Image>().color = new Color(0.06f, 0.04f, 0.16f, 0.42f);
            var right = CreateRect(parent, "DivR", new Vector2(0.5f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-16f, topY - 0.5f), new Vector2(-46f, 1.2f));
            right.gameObject.AddComponent<Image>().color = new Color(0.88f, 0.86f, 1.00f, 0.34f);

            var pip = CreateRect(parent, "DivPip", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, topY), new Vector2(8f, 8f));
            var img = pip.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetDiamondPipSprite();
            img.color = new Color(0.90f, 0.88f, 1.00f, 0.72f);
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

        private Button CreateBottomHexButton(Transform parent, string name, string label, Vector2 bottomCenterPos, Vector2 size, Sprite sprite, int fontSize, Action onClick)
        {
            var rect = CreateRect(parent, name, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), bottomCenterPos, size);
            var img = rect.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Simple;
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rect, "Label", label, _cjkFont, fontSize, TextAnchor.MiddleCenter, Color.white);
            AddStrongShadow(txt);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private void CreateCheckboxItem(
            Transform parent,
            string name,
            string label,
            Vector2 topLeftPos,
            Vector2 size,
            out Image rowBgImg,
            out Image checkImg,
            out Text labelTxt,
            Action onClick)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            rowBgImg = rect.gameObject.AddComponent<Image>();
            rowBgImg.sprite = HexagonUiFactory.GetTranslucentChipSprite();
            rowBgImg.type = Image.Type.Sliced;
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            var boxRect = CreateRect(rect, "CheckBox",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(24f, 0f), new Vector2(22f, 22f));
            checkImg = boxRect.gameObject.AddComponent<Image>();
            checkImg.sprite = HexagonUiFactory.GetCheckboxOffSprite();
            checkImg.type = Image.Type.Simple;
            checkImg.preserveAspect = true;
            checkImg.raycastTarget = false;

            labelTxt = CreateText(rect, "Label", label, _cjkFont, 15, TextAnchor.MiddleLeft, Color.white);
            AddStrongShadow(labelTxt);
            labelTxt.rectTransform.anchorMin = new Vector2(0f, 0f);
            labelTxt.rectTransform.anchorMax = new Vector2(1f, 1f);
            labelTxt.rectTransform.offsetMin = new Vector2(44f, 0f);
            labelTxt.rectTransform.offsetMax = new Vector2(-10f, 0f);
        }

        private Button CreateMiniChip(Transform parent, string label, Vector2 topLeftPos, Vector2 size, Action onClick, bool useNumericFont = false)
        {
            var rect = CreateRect(parent, "Btn_" + label, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            var img = rect.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetTranslucentChipSprite();
            img.type = Image.Type.Sliced;
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rect, "Text", label, useNumericFont ? _numFont : _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            AddStrongShadow(txt);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private InputField CreateTimeInput(Transform parent, string name, Vector2 topLeftPos, Vector2 size, Color accentColor, Action<string> onEndEdit)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            var bg = rect.gameObject.AddComponent<Image>();
            bg.sprite = HexagonUiFactory.GetTranslucentInputSprite();
            bg.type = Image.Type.Sliced;

            var accentBar = CreateRect(rect, "Accent", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(3f, 0f), new Vector2(3f, -12f));
            var accImg = accentBar.gameObject.AddComponent<Image>();
            accImg.color = accentColor;
            accImg.raycastTarget = false;

            var textComp = CreateText(rect, "Text", "0:00.000", _numFont, 17, TextAnchor.MiddleCenter, Color.white);
            AddStrongShadow(textComp);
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

            var bg = CreateRect(rect, "Bg", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 4f));
            bg.gameObject.AddComponent<Image>().color = new Color(0.76f, 0.64f, 0.98f, 0.34f);

            var fillArea = CreateRect(rect, "FillArea", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 4f));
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

        private static void AddStrongShadow(Text text)
        {
            var s = text.gameObject.AddComponent<Shadow>();
            s.effectColor = new Color(0.02f, 0.01f, 0.07f, 0.92f);
            s.effectDistance = new Vector2(1.6f, -1.6f);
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
