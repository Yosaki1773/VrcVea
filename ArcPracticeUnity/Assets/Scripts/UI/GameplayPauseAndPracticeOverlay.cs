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
    /// Authentic Arcaea PAUSED overlay (matching reference screenshot: full-width dark-violet frosted band,
    /// PAUSED heading with side hairlines, 3 chamfered hexagonal buttons 返回/重试/退出, and bottom-right 练习 button)
    /// plus the translucent blue-violet glass Practice Settings Panel (fusing ArcPrac &amp; Arcaea-practice-main
    /// with a 1,536-bucket waveform A-B timeline, 0.01x rate control, pitch/flow/AutoPlay/offset/opacity controls).
    /// </summary>
    public sealed class GameplayPauseAndPracticeOverlay
    {
        private const string PrefKeyOpacity = "ArcPractice.PanelOpacity";

        private Font _titleFont;
        private Font _cjkFont;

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
        private Text _scrollValueText;
        private Slider _scrollSlider;
        private Text _offsetValueText;
        private Slider _offsetSlider;
        private Text _opacityValueText;
        private Slider _opacitySlider;

        private Image _loopBtnImg;
        private Text _loopBtnText;
        private Image _autoBtnImg;
        private Text _autoBtnText;
        private Image _pitchBtnImg;
        private Text _pitchBtnText;
        private Image _flowBtnImg;
        private Text _flowBtnText;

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
        public float SavedPanelOpacity => Mathf.Clamp(PlayerPrefs.GetFloat(PrefKeyOpacity, 0.86f), 0.45f, 0.98f);

        public void Initialize(Transform canvasRoot, Font titleFont, Font cjkFont)
        {
            _titleFont = titleFont ?? cjkFont;
            _cjkFont = cjkFont ?? titleFont;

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
            dim.color = new Color(0.04f, 0.03f, 0.08f, 0.44f);
            dim.raycastTarget = true;

            // Central full-width frosted horizontal band matching reference [Image #12]
            var band = CreateRect(overlay, "PauseBand",
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 34f), new Vector2(0f, 242f));
            var bandBg = band.gameObject.AddComponent<Image>();
            bandBg.color = new Color(0.11f, 0.08f, 0.17f, 0.72f);
            bandBg.raycastTarget = false;

            // Thin luminous top & bottom horizontal hairline borders
            var topLine = CreateRect(band, "TopBorder", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 1.8f));
            topLine.gameObject.AddComponent<Image>().color = new Color(0.92f, 0.90f, 1f, 0.42f);
            var botLine = CreateRect(band, "BottomBorder", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 1.8f));
            botLine.gameObject.AddComponent<Image>().color = new Color(0.92f, 0.90f, 1f, 0.42f);

            // Subtle geometric glow behind PAUSED
            var glow = CreateRect(band, "CenterGlow", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 36f), new Vector2(540f, 82f));
            var glowImg = glow.gameObject.AddComponent<Image>();
            glowImg.color = new Color(0.46f, 0.34f, 0.66f, 0.18f);
            glowImg.raycastTarget = false;

            // PAUSED heading + left & right thin white lines
            var pausedTitle = CreateText(band, "PausedHeading", "PAUSED", _titleFont, 46, TextAnchor.MiddleCenter, new Color(0.97f, 0.97f, 1f, 0.96f));
            AddShadow(pausedTitle);
            pausedTitle.rectTransform.anchorMin = pausedTitle.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            pausedTitle.rectTransform.anchoredPosition = new Vector2(0f, 62f);
            pausedTitle.rectTransform.sizeDelta = new Vector2(260f, 64f);

            var leftRule = CreateRect(band, "LeftRule", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-108f, 62f), new Vector2(280f, 1.5f));
            leftRule.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.52f);
            var rightRule = CreateRect(band, "RightRule", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(108f, 62f), new Vector2(280f, 1.5f));
            rightRule.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.52f);

            // 3 chamfered hexagonal buttons: 返回 (highlighted white border), 重试, 退出
            _resumeBtn = CreateHexButton(band, "BtnResume", "返回", new Vector2(-300f, -32f), new Vector2(260f, 62f), HexagonUiFactory.GetPrimaryHexSprite(), 22, () => ResumeRequested?.Invoke());
            _retryBtn = CreateHexButton(band, "BtnRetry", "重试", new Vector2(0f, -32f), new Vector2(260f, 62f), HexagonUiFactory.GetSecondaryHexSprite(), 22, () => RetryRequested?.Invoke());
            _exitBtn = CreateHexButton(band, "BtnExit", "退出", new Vector2(300f, -32f), new Vector2(260f, 62f), HexagonUiFactory.GetSecondaryHexSprite(), 22, () => ExitToLibraryRequested?.Invoke());

            // Bottom-right hexagonal 练习 button (exact position from [Image #12]!)
            var pracRect = CreateRect(overlay, "BtnPracticeEntry",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-28f, 24f), new Vector2(184f, 56f));
            var pracImg = pracRect.gameObject.AddComponent<Image>();
            pracImg.sprite = HexagonUiFactory.GetPracticeHexSprite();
            pracImg.type = Image.Type.Simple;
            _practiceEntryBtn = pracRect.gameObject.AddComponent<Button>();
            _practiceEntryBtn.onClick.AddListener(() => PracticePanelOpened?.Invoke());
            var pracTxt = CreateText(pracRect, "Label", "练习", _cjkFont, 22, TextAnchor.MiddleCenter, Color.white);
            AddShadow(pracTxt);
            StretchFull(pracTxt.rectTransform);

            // Subtle bottom-left status readout when practice mode is active
            var badgeRect = CreateRect(overlay, "PausePracticeBadge",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(28f, 28f), new Vector2(820f, 36f));
            _pausePracticeBadgeText = CreateText(badgeRect, "Text", "", _cjkFont, 16, TextAnchor.MiddleLeft, new Color(0.88f, 0.93f, 1f, 0.94f));
            AddShadow(_pausePracticeBadgeText);
            StretchFull(_pausePracticeBadgeText.rectTransform);
            _pausePracticeBadgeText.gameObject.SetActive(false);
        }

        private void BuildPracticePanel(Transform root)
        {
            var panelRoot = CreateRect(root, "PracticeSettingsPanel", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _practicePanelRoot = panelRoot.gameObject;
            _practiceBackdropImage = _practicePanelRoot.AddComponent<Image>();
            _practiceBackdropImage.color = new Color(0.11f, 0.09f, 0.21f, 0.62f);
            _practiceBackdropImage.raycastTarget = true;

            // Main translucent blue-violet glass card (keeps frozen 3D track visible behind it during live scrubbing!)
            var card = CreateRect(panelRoot, "GlassCard",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1060f, 640f));
            _practicePanelGroup = card.gameObject.AddComponent<CanvasGroup>();
            var cardBg = card.gameObject.AddComponent<Image>();
            cardBg.color = new Color(0.12f, 0.10f, 0.22f, 0.88f);
            var cardOutline = card.gameObject.AddComponent<Outline>();
            cardOutline.effectColor = new Color(0.82f, 0.76f, 0.96f, 0.55f);
            cardOutline.effectDistance = new Vector2(1.5f, -1.5f);

            // Header
            var heading = CreateText(card, "Title", "练习设置", _cjkFont, 26, TextAnchor.MiddleLeft, Color.white);
            AddShadow(heading);
            SetTopLeft(heading.rectTransform, 28f, -16f, 220f, 36f);

            var subtitle = CreateText(card, "Subtitle", "拖动波形或顶部 A / B 手柄实时预览 3D 谱面 · 应用修改后返回暂停界面，继续后从 A 前 3 秒预备段开始", _cjkFont, 14, TextAnchor.MiddleLeft, new Color(0.84f, 0.82f, 0.94f, 0.90f));
            SetTopLeft(subtitle.rectTransform, 160f, -20f, 870f, 28f);

            // 1,536-Bucket Interactive Waveform A-B Timeline
            var waveRect = CreateRect(card, "WaveformTimeline",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -58f), new Vector2(-56f, 112f));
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

            _timelineReadoutText = CreateText(card, "TimelineReadout", "0:00.000 / 0:00.000", _cjkFont, 14, TextAnchor.MiddleLeft, new Color(0.86f, 0.92f, 1f, 0.92f));
            SetTopLeft(_timelineReadoutText.rectTransform, 28f, -174f, 980f, 24f);

            // Row 1: A Start & B End precise time editors + quick mark buttons
            float rowY = -208f;
            var aLabel = CreateText(card, "ALabel", "A 起点", _cjkFont, 17, TextAnchor.MiddleLeft, new Color(0.96f, 0.83f, 0.49f, 1f));
            SetTopLeft(aLabel.rectTransform, 28f, rowY, 68f, 38f);
            _startInput = CreateTimeInput(card, "StartInput", new Vector2(100f, rowY), new Vector2(138f, 38f), text => OnTimeInputEdited(true, text));
            CreateMiniButton(card, "A−1s", new Vector2(246f, rowY), new Vector2(56f, 38f), () => NudgeMarker(true, -1000.0));
            CreateMiniButton(card, "A+1s", new Vector2(308f, rowY), new Vector2(56f, 38f), () => NudgeMarker(true, +1000.0));
            CreateMiniButton(card, "设为当前", new Vector2(370f, rowY), new Vector2(92f, 38f), () => SetMarkerToCurrent(true));

            var bLabel = CreateText(card, "BLabel", "B 终点", _cjkFont, 17, TextAnchor.MiddleLeft, new Color(0.86f, 0.56f, 0.98f, 1f));
            SetTopLeft(bLabel.rectTransform, 520f, rowY, 68f, 38f);
            _endInput = CreateTimeInput(card, "EndInput", new Vector2(592f, rowY), new Vector2(138f, 38f), text => OnTimeInputEdited(false, text));
            CreateMiniButton(card, "B−1s", new Vector2(738f, rowY), new Vector2(56f, 38f), () => NudgeMarker(false, -1000.0));
            CreateMiniButton(card, "B+1s", new Vector2(800f, rowY), new Vector2(56f, 38f), () => NudgeMarker(false, +1000.0));
            CreateMiniButton(card, "设为当前", new Vector2(862f, rowY), new Vector2(92f, 38f), () => SetMarkerToCurrent(false));

            // Row 2: Playback Rate (0.25x .. 2.00x, 0.01x step) + presets
            rowY = -260f;
            _rateValueText = CreateText(card, "RateLabel", "倍率 1.00×", _cjkFont, 17, TextAnchor.MiddleLeft, Color.white);
            SetTopLeft(_rateValueText.rectTransform, 28f, rowY, 120f, 36f);
            CreateMiniButton(card, "−0.01", new Vector2(150f, rowY), new Vector2(64f, 36f), () => SetDraftRate(_draft.RateCenti - 1));
            _rateSlider = CreateStyledSlider(card, "RateSlider", new Vector2(222f, rowY - 4f), new Vector2(340f, 28f), 25, 200, true, v => SetDraftRate(Mathf.RoundToInt(v)));
            CreateMiniButton(card, "+0.01", new Vector2(570f, rowY), new Vector2(64f, 36f), () => SetDraftRate(_draft.RateCenti + 1));

            int[] presets = { 50, 80, 100, 120, 150 };
            for (int i = 0; i < presets.Length; i++)
            {
                int preset = presets[i];
                CreateMiniButton(card, $"{preset / 100.0:0.00}×", new Vector2(654f + i * 74f, rowY), new Vector2(68f, 36f), () => SetDraftRate(preset));
            }

            // Row 3: Scroll Speed (1.0 .. 6.5) & Original-Speed Baseline Device Offset (-300 .. +300 ms)
            rowY = -312f;
            _scrollValueText = CreateText(card, "ScrollLabel", "流速 4.5", _cjkFont, 17, TextAnchor.MiddleLeft, Color.white);
            SetTopLeft(_scrollValueText.rectTransform, 28f, rowY, 104f, 36f);
            CreateMiniButton(card, "−", new Vector2(136f, rowY), new Vector2(44f, 36f), () => SetDraftScroll(_draft.BaseScrollSpeed - 0.1f));
            _scrollSlider = CreateStyledSlider(card, "ScrollSlider", new Vector2(188f, rowY - 4f), new Vector2(220f, 28f), 10, 65, true, v => SetDraftScroll(v / 10f));
            CreateMiniButton(card, "+", new Vector2(416f, rowY), new Vector2(44f, 36f), () => SetDraftScroll(_draft.BaseScrollSpeed + 0.1f));

            _offsetValueText = CreateText(card, "OffsetLabel", "原速延迟 0ms", _cjkFont, 16, TextAnchor.MiddleLeft, Color.white);
            SetTopLeft(_offsetValueText.rectTransform, 496f, rowY, 210f, 36f);
            CreateMiniButton(card, "−5", new Vector2(710f, rowY), new Vector2(46f, 36f), () => SetDraftOffset(_draft.UserBaseOffsetMs - 5.0));
            _offsetSlider = CreateStyledSlider(card, "OffsetSlider", new Vector2(764f, rowY - 4f), new Vector2(210f, 28f), -300, 300, true, v => SetDraftOffset(v));
            CreateMiniButton(card, "+5", new Vector2(982f, rowY), new Vector2(46f, 36f), () => SetDraftOffset(_draft.UserBaseOffsetMs + 5.0));

            // Row 4 & 5: 2x2 Practice Toggle Switches
            rowY = -368f;
            CreateToggleChip(card, "LoopToggle", new Vector2(28f, rowY), new Vector2(486f, 44f), out _loopBtnImg, out _loopBtnText, () => { _draft.LoopEnabled = !_draft.LoopEnabled; SyncToggleVisuals(); });
            CreateToggleChip(card, "AutoToggle", new Vector2(546f, rowY), new Vector2(486f, 44f), out _autoBtnImg, out _autoBtnText, () => { _draft.AutoPlayEnabled = !_draft.AutoPlayEnabled; SyncToggleVisuals(); });

            rowY = -422f;
            CreateToggleChip(card, "PitchToggle", new Vector2(28f, rowY), new Vector2(486f, 44f), out _pitchBtnImg, out _pitchBtnText, () => { _draft.PreservePitch = !_draft.PreservePitch; SyncToggleVisuals(); });
            CreateToggleChip(card, "FlowToggle", new Vector2(546f, rowY), new Vector2(486f, 44f), out _flowBtnImg, out _flowBtnText, () => { _draft.ScrollFollowsRate = !_draft.ScrollFollowsRate; SyncToggleVisuals(); });

            // Row 6: Panel Opacity Slider (persisted, safe minimum 45%)
            rowY = -480f;
            _opacityValueText = CreateText(card, "OpacityLabel", "面板不透明度 86%", _cjkFont, 15, TextAnchor.MiddleLeft, new Color(0.86f, 0.84f, 0.95f, 0.92f));
            SetTopLeft(_opacityValueText.rectTransform, 28f, rowY, 210f, 32f);
            _opacitySlider = CreateStyledSlider(card, "OpacitySlider", new Vector2(246f, rowY - 3f), new Vector2(360f, 26f), 45, 98, true, v => SetDraftOpacity(v / 100f));

            var noteHint = CreateText(card, "DspHint", "1.00× 原音直通 · 非 1.00× 自动缓存高质量 Float32 变速音频", _cjkFont, 13, TextAnchor.MiddleRight, new Color(0.76f, 0.74f, 0.88f, 0.86f));
            SetTopLeft(noteHint.rectTransform, 616f, rowY, 416f, 32f);

            // Busy progress banner (shown while preparing speed audio cache)
            var busyRect = CreateRect(card, "BusyBanner",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 92f), new Vector2(560f, 36f));
            _busyBannerGo = busyRect.gameObject;
            busyRect.gameObject.AddComponent<Image>().color = new Color(0.24f, 0.19f, 0.42f, 0.94f);
            _busyBannerText = CreateText(busyRect, "Text", "正在准备变速音频缓存...", _cjkFont, 15, TextAnchor.MiddleCenter, Color.white);
            StretchFull(_busyBannerText.rectTransform);
            _busyBannerGo.SetActive(false);

            // Footer Hexagonal Action Buttons: 取消 | 结束练习 (if active) | 应用修改
            CreateHexButton(card, "BtnCancelPractice", "取消", new Vector2(-310f, -274f), new Vector2(236f, 54f), HexagonUiFactory.GetSecondaryHexSprite(), 20, () => CancelPracticeRequested?.Invoke());
            var endBtn = CreateHexButton(card, "BtnEndPractice", "结束练习", new Vector2(0f, -274f), new Vector2(236f, 54f), HexagonUiFactory.GetSecondaryHexSprite(), 20, () => EndPracticeRequested?.Invoke());
            _endPracticeBtnGo = endBtn.gameObject;
            CreateHexButton(card, "BtnApplyPractice", "应用修改", new Vector2(310f, -274f), new Vector2(236f, 54f), HexagonUiFactory.GetPrimaryHexSprite(), 20, () => ApplyPracticeRequested?.Invoke(_draft));
        }

        private void BuildStatusToast(Transform root)
        {
            var toastRect = CreateRect(root, "PracticeStatusToast",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -22f), new Vector2(340f, 40f));
            _statusToastGo = toastRect.gameObject;
            var bg = _statusToastGo.AddComponent<Image>();
            bg.color = new Color(0.14f, 0.11f, 0.24f, 0.86f);
            bg.raycastTarget = false;
            var outline = _statusToastGo.AddComponent<Outline>();
            outline.effectColor = new Color(0.80f, 0.72f, 0.96f, 0.65f);
            _statusToastText = CreateText(toastRect, "Text", "", _cjkFont, 16, TextAnchor.MiddleCenter, Color.white);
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
                $"预览位置 {FormatTime(_previewCursorMs)} / {FormatTime(_chartDurationMs)}   |   片段长度 {spanSec:F3}s   |   起点前预备 3.000s 现实墙钟";
        }

        private void UpdateRateScrollOffsetLabels()
        {
            double rate = _draft.RateCenti / 100.0;
            _rateValueText.text = $"倍率 {rate:F2}×";
            _scrollValueText.text = $"流速 {_draft.BaseScrollSpeed:F1}";
            double effOffset = HighRefreshClock.ComputeEffectiveDeviceOffsetMs(_draft.UserBaseOffsetMs, 0.0, rate);
            _offsetValueText.text = $"原速延迟 {_draft.UserBaseOffsetMs:+0;-0;0}ms (现 {effOffset:+0;-0;0})";
            _opacityValueText.text = $"面板不透明度 {Mathf.RoundToInt(_draft.PanelOpacity * 100f)}%";
        }

        private void SyncToggleVisuals()
        {
            SetChipVisual(_loopBtnImg, _loopBtnText, _draft.LoopEnabled, $"A → B 循环：{(_draft.LoopEnabled ? "开启" : "关闭")}");
            SetChipVisual(_autoBtnImg, _autoBtnText, _draft.AutoPlayEnabled, $"自动播放 (AutoPlay)：{(_draft.AutoPlayEnabled ? "开启" : "关闭")}");
            SetChipVisual(_pitchBtnImg, _pitchBtnText, _draft.PreservePitch, $"倍速音高：{(_draft.PreservePitch ? "保持原调 (Signalsmith)" : "随倍速变调 (Sinc)")}");
            SetChipVisual(_flowBtnImg, _flowBtnText, !_draft.ScrollFollowsRate, $"谱面流速：{(_draft.ScrollFollowsRate ? "Note 同步变速" : "Note 流速不变")}");
        }

        private static void SetChipVisual(Image img, Text txt, bool active, string label)
        {
            img.sprite = active ? HexagonUiFactory.GetToggleOnSprite() : HexagonUiFactory.GetToggleOffSprite();
            txt.text = label;
            txt.color = active ? Color.white : new Color(0.80f, 0.78f, 0.88f, 0.88f);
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
                _practiceBackdropImage.color = new Color(0.10f, 0.08f, 0.20f, Mathf.Lerp(0.18f, 0.62f, (opacity - 0.45f) / 0.53f));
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

        private void CreateToggleChip(Transform parent, string name, Vector2 topLeftPos, Vector2 size, out Image img, out Text txt, Action onClick)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            img = rect.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetToggleOffSprite();
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());
            txt = CreateText(rect, "Label", "", _cjkFont, 16, TextAnchor.MiddleCenter, Color.white);
            AddShadow(txt);
            StretchFull(txt.rectTransform);
        }

        private Button CreateMiniButton(Transform parent, string label, Vector2 topLeftPos, Vector2 size, Action onClick)
        {
            var rect = CreateRect(parent, "Btn_" + label, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            var img = rect.gameObject.AddComponent<Image>();
            img.color = new Color(0.26f, 0.21f, 0.40f, 0.88f);
            var ol = rect.gameObject.AddComponent<Outline>();
            ol.effectColor = new Color(0.76f, 0.68f, 0.94f, 0.55f);
            var btn = rect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rect, "Text", label, _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private InputField CreateTimeInput(Transform parent, string name, Vector2 topLeftPos, Vector2 size, Action<string> onEndEdit)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            var bg = rect.gameObject.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.06f, 0.14f, 0.92f);
            var ol = rect.gameObject.AddComponent<Outline>();
            ol.effectColor = new Color(0.78f, 0.70f, 0.96f, 0.65f);

            var textComp = CreateText(rect, "Text", "0:00.000", _cjkFont, 16, TextAnchor.MiddleCenter, Color.white);
            textComp.supportRichText = false;
            StretchFull(textComp.rectTransform);

            var input = rect.gameObject.AddComponent<InputField>();
            input.textComponent = textComp;
            input.lineType = InputField.LineType.SingleLine;
            input.onEndEdit.AddListener(v => onEndEdit?.Invoke(v));
            return input;
        }

        private Slider CreateStyledSlider(Transform parent, string name, Vector2 topLeftPos, Vector2 size, float minVal, float maxVal, bool wholeNumbers, Action<float> onChanged)
        {
            var rect = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            var bg = CreateRect(rect, "Bg", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 6f));
            bg.gameObject.AddComponent<Image>().color = new Color(0.32f, 0.27f, 0.48f, 0.85f);

            var fillArea = CreateRect(rect, "FillArea", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 6f));
            var fill = CreateRect(fillArea, "Fill", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            fill.gameObject.AddComponent<Image>().color = new Color(0.74f, 0.63f, 0.95f, 1f);

            var handleArea = CreateRect(rect, "HandleArea", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var handle = CreateRect(handleArea, "Handle", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(16f, 22f));
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = new Color(0.98f, 0.97f, 1f, 1f);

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
