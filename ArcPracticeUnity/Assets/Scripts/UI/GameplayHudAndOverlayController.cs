using System;
using ArcPractice.Chart;
using ArcPractice.Gameplay3D;
using ArcPractice.Library;
using UnityEngine;
using UnityEngine.UI;

namespace ArcPractice.UI
{
    /// <summary>
    /// Exact AffdataEdit-parity Background (1280x960 4:3 width-matched canvas with BackgroundOffset),
    /// FullPlaybackHud (authentic uileft.png pause panel, uiright.png score/song card, cutoff_dia_2.png,
    /// animated progress bar + progress_glow.png, bundled Exo/GeosansLight fonts, slender Recollection HP gauge,
    /// center Combo + dual PM/FR dots), collapsible dark-glass Practice Drawer (collapsed by default),
    /// interlocking shutters, Clear Banner, and Result Screen.
    /// </summary>
    public sealed class GameplayHudAndOverlayController
    {
        private Camera _mainCamera;
        private GameplayCameraRig _cameraRig;

        // Background Canvas (exact AffdataEdit ArcSkinManager: 1280x720 match-width, 1280x960 4:3 image)
        private Canvas _bgCanvas;
        private RectTransform _bgMainRect;
        private RawImage _bgMainImage;
        private RawImage _bgOverlayImage;
        private RawImage _bgDarkenImage;
        private RawImage _arcahvDistortImage;
        private RawImage _arcahvDebrisImage;
        private readonly System.Collections.Generic.List<RawImage> _redlinePool = new System.Collections.Generic.List<RawImage>(8);
        private Texture2D _redlineTex;
        private Material _bgShaderMat;
        private Material _bgOverlayShaderMat;

        // Foreground HUD Canvas (ScreenSpaceCamera at planeDistance = 0.5f so it sits crisply in front of 3D & renders in captures)
        private Canvas _hudCanvas;
        private CanvasGroup _gameplayHudGroup;
        private Font _exoRegularFont;
        private Font _exoSemiBoldFont;
        private Font _kazesawaRegularFont;
        private Font _kazesawaSemiBoldFont;
        private Font _geosansLightFont;
        private Font _cjkFallbackFont;

        // Top-Left: Recollection HP Bar + Authentic uileft.png Pause Button
        private RawImage _hpFillImage;
        private RawImage _hpGridImage;
        private RawImage _hpGradeImage;
        private Text _hpNumberText;
        private RectTransform _hpFillMaskRect;
        private RawImage _pausePanelImage;
        private Texture2D _pauseNormalTex;
        private Texture2D _pausePressedTex;
        private Button _pauseButton;

        // Top-Right: Authentic uiright.png + ScoreBitmap stroked 8-digit tabular counter + Song Card + Progress Bar + Glow
        private RawImage _scorePanelImage;
        private Material _scoreBitmapMat;
        private RawImage[] _scoreDigitImages;
        private readonly int[] _scoreDigitValues = new int[8];
        private int _lastDisplayedScore = -1;
        private RawImage _jacketImage;
        private RawImage _cutoffDiaImage;
        private Text _diffBadgeText;
        private Text _songTitleText;
        private Text _songArtistText;
        private RectTransform _songProgressFillRect;
        private RawImage _songProgressGlowImage;
        private const float SongProgressFullWidth = 380.05f;

        // Exact ScoreBitmap.asset glyph rects on 512x256 atlas for digits '0'..'9' (bottom-left origin, 4px padding)
        private static readonly Rect[] ScoreDigitAtlasRects =
        {
            new Rect(261f, 167f, 60f, 85f), // 0
            new Rect(329f, 167f, 32f, 85f), // 1
            new Rect(369f, 167f, 60f, 85f), // 2
            new Rect(437f, 166f, 59f, 86f), // 3
            new Rect(4f,   73f,  67f, 85f), // 4
            new Rect(79f,  72f,  57f, 86f), // 5
            new Rect(144f, 72f,  59f, 86f), // 6
            new Rect(211f, 73f,  58f, 85f), // 7
            new Rect(277f, 73f,  58f, 85f), // 8
            new Rect(343f, 73f,  59f, 85f)  // 9
        };
        private const float ScoreAtlasW = 512f;
        private const float ScoreAtlasH = 256f;
        private const float ScoreGlyphPadPx = 3f;
        private const float ScoreGlyphScale = 0.54f;

        // Smooth exponential ease-out score rolling (continuous velocity, feather-soft deceleration)
        private const double ScoreSmoothRate = 10.5;
        private double _rollValue;

        // Center: GeosansLight Combo + Dual PM/FR Dots
        private Text _comboText;
        private RawImage _pmDotImage;
        private RawImage _frDotImage;

        // Authentic PAUSED Overlay (with bottom-right Practice button) + Practice Settings Panel
        private GameplayPauseAndPracticeOverlay _pauseAndPractice;
        public GameplayPauseAndPracticeOverlay PauseAndPractice => _pauseAndPractice;
        public Canvas HudCanvas => _hudCanvas;
        public Font CjkFallbackFont => _cjkFallbackFont;
        public Font TitleFont => _kazesawaRegularFont ?? _exoRegularFont ?? _cjkFallbackFont;

        // 4-Layer Authentic Arcaea Clear Banner (end_mid diamond + end_back ribbon + scrolling stripes + clear text)
        private GameObject _clearBannerRoot;
        private CanvasGroup _clearBannerGroup;
        private RawImage _clearEndDiamondImage;
        private RawImage _clearEndBackImage;
        private RawImage _clearStripeTopImage;
        private RawImage _clearStripeBottomImage;
        private RawImage _clearBannerImage;
        private Texture2D _clearPureTex;
        private Texture2D _clearFullTex;
        private Texture2D _clearNormalTex;
        private Texture2D _clearFailTex;
        private Texture2D _clearMidPureTex;
        private Texture2D _clearMidFullTex;
        private Texture2D _clearMidNormalTex;
        private Texture2D _clearMidFailTex;

        // Interlocking Shutters (uniform scale, zero-gap chevron interlock on all aspect ratios)
        private GameObject _shutterRoot;
        private RectTransform _shutterRootRect;
        private RectTransform _shutterLeftRect;
        private RectTransform _shutterRightRect;
        private RawImage _shutterLeftImage;
        private RawImage _shutterRightImage;
        private GameObject _shutterCardRoot;
        private CanvasGroup _shutterCardGroup;
        private RectTransform _shutterCardContentRect;
        private RectTransform _shutterShadowRect;
        private CanvasGroup _shutterShadowGroup;
        private RawImage _shutterShadowImage;
        private RawImage _shutterJacketShadowImage;
        private RawImage _shutterJacketBackImage;
        private RawImage _shutterJacketImage;
        private Text _shutterTitleText;
        private Text _shutterMusicLabelText;
        private Text _shutterMusicValueText;
        private Text _shutterIllustLabelText;
        private Text _shutterIllustValueText;
        private Text _shutterChartLabelText;
        private Text _shutterChartValueText;

        // Authentic Arcaea Result Screen Overlay (vulcanus.mp4 03:03 1:1 layout)
        private GameObject _resultRoot;
        private RawImage _resultBgImage;
        private AspectRatioFitter _resultBgFitter;
        private Image _resultTopBarImage;
        private Text _resultTopBarLabel;
        private Image _resultHeaderBandImage;
        private Image _resultDiffDiamondImage;
        private Text _resultDiffRatingText;
        private Text _resultDiffClassText;
        private Text _resultMaxRecallLabel;
        private Text _resultMaxRecallText;
        private RawImage _resultJacketShadowImage;
        private RawImage _resultJacketImage;
        private RawImage _resultHpFillImage;
        private RawImage _resultHpGridImage;
        private RawImage _resultHpGradeImage;
        private Text _resultHpValueText;
        private RawImage _resultClearBannerImage;
        private Text _resultTitleText;
        private Text _resultArtistText;
        private Text _resultClearTitleText;
        private Image _resultScoreCardImage;
        private Text _resultScoreText;
        private Text _resultSubBarLeftText;
        private Text _resultSubBarRightText;
        private RawImage _resultGradeDiamondBg;
        private RawImage _resultGradeImage;
        private Text _resultPureCountText;
        private Text _resultPureSubText;
        private Text _resultFarCountText;
        private Text _resultFarSubText;
        private Text _resultLostCountText;
        private bool _resultIsDarkTheme;
        private int _currentDifficultyRatingClass = 2;
        private string _currentDifficultyLabel = "Future 10+";

        public event Action PauseToggleRequested;
        public event Action ReplayRequested;
        public event Action ExitToLibraryRequested;

        public void Initialize(Camera mainCamera, GameplayCameraRig cameraRig, Transform parent)
        {
            _mainCamera = mainCamera;
            _cameraRig = cameraRig;
            LoadFonts();
            BuildBackgroundCanvas(mainCamera, parent);
            BuildForegroundHudCanvas(mainCamera, parent);
        }

        public void ApplySkinAndSong(
            ResolvedGameplaySkin skin,
            SkinTextureLoader loader,
            string title,
            string artist,
            string difficultyLabel,
            string jacketPath,
            string chartDesigner = "ArcPractice",
            int difficultyRatingClass = 2,
            string jacketDesigner = "")
        {
            // Background (pure 1:1 white tint so vulcanus.jpg keeps its exact dark-indigo/cyan contrast!)
            var bgTex = loader.LoadTexture(skin.BackgroundPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback;
            _bgMainImage.texture = bgTex;
            _bgMainImage.color = Color.white;

            // Companion _clear.png (e.g. vulcanus_clear.png = 1920x716 -> strictly top-anchored slice of 1920x1440!)
            var bgOvTex = loader.LoadTexture(skin.BackgroundOverlayPath, TextureWrapMode.Clamp, false);
            _bgOverlayImage.texture = bgOvTex;
            if (bgOvTex != null && bgTex != null && bgTex.height > 0)
            {
                float heightRatio = Mathf.Clamp01((float)bgOvTex.height / bgTex.height);
                var ovRect = _bgOverlayImage.rectTransform;
                ovRect.anchorMin = new Vector2(0f, 1f - heightRatio);
                ovRect.anchorMax = new Vector2(1f, 1f);
                ovRect.offsetMin = Vector2.zero;
                ovRect.offsetMax = Vector2.zero;
                _bgOverlayImage.color = new Color(1f, 1f, 1f, 0f);
                _bgOverlayImage.gameObject.SetActive(true);
            }
            else
            {
                _bgOverlayImage.gameObject.SetActive(false);
            }

            var bgDarkenTex = loader.LoadTexture(skin.BgDarkenOverlayPath, TextureWrapMode.Clamp, false);
            _bgDarkenImage.texture = bgDarkenTex ?? loader.WhiteFallback;
            _bgDarkenImage.color = new Color(0f, 0f, 0f, 0f);
            _bgDarkenImage.gameObject.SetActive(false);

            var distortTex = loader.LoadTexture(skin.ArcahvDistortOverlayPath, TextureWrapMode.Clamp, false);
            _arcahvDistortImage.texture = distortTex;
            _arcahvDistortImage.gameObject.SetActive(false);

            var debrisTex = loader.LoadTexture(skin.ArcahvDebrisOverlayPath, TextureWrapMode.Clamp, false);
            _arcahvDebrisImage.texture = debrisTex;
            _arcahvDebrisImage.gameObject.SetActive(false);

            _redlineTex = loader.LoadTexture(skin.RedlineOverlayPath, TextureWrapMode.Clamp, false);
            for (int i = 0; i < _redlinePool.Count; i++)
            {
                _redlinePool[i].texture = _redlineTex ?? loader.WhiteFallback;
                _redlinePool[i].gameObject.SetActive(false);
            }

            // Authentic AffdataEdit FullPlaybackHud art panels
            _pauseNormalTex = loader.LoadTexture(skin.HudPausePanelPath, TextureWrapMode.Clamp, false);
            _pausePressedTex = loader.LoadTexture(skin.HudPausePressedPath, TextureWrapMode.Clamp, false);
            if (_pauseNormalTex != null)
            {
                _pausePanelImage.texture = _pauseNormalTex;
                _pausePanelImage.color = Color.white;
            }

            var rightPanelTex = loader.LoadTexture(skin.HudScorePanelPath, TextureWrapMode.Clamp, false);
            if (rightPanelTex != null)
            {
                _scorePanelImage.texture = rightPanelTex;
                _scorePanelImage.color = Color.white;
            }

            string cutoffPath = (skin.HudCutoffDiamondPaths != null
                                 && difficultyRatingClass >= 0
                                 && difficultyRatingClass < skin.HudCutoffDiamondPaths.Length
                                 && !string.IsNullOrEmpty(skin.HudCutoffDiamondPaths[difficultyRatingClass]))
                ? skin.HudCutoffDiamondPaths[difficultyRatingClass]
                : skin.HudCutoffDiamondPath;
            var cutoffTex = loader.LoadTexture(cutoffPath, TextureWrapMode.Clamp, false);
            _cutoffDiaImage.texture = cutoffTex;
            _cutoffDiaImage.gameObject.SetActive(cutoffTex != null);
            _cutoffDiaImage.color = Color.white;

            var glowTex = loader.LoadTexture(skin.HudProgressGlowPath, TextureWrapMode.Clamp, false);
            _songProgressGlowImage.texture = glowTex;
            _songProgressGlowImage.gameObject.SetActive(glowTex != null);

            // Authentic FreeType stroked ScoreBitmap.png (white face + #503C5A purple outline)
            var scoreAtlas = loader.LoadTexture(skin.HudScoreBitmapPath, TextureWrapMode.Clamp, false);
            if (_scoreDigitImages != null && scoreAtlas != null)
            {
                for (int i = 0; i < 8; i++)
                    _scoreDigitImages[i].texture = scoreAtlas;
                _lastDisplayedScore = -1;
                ApplyDisplayedScore((int)Math.Round(_rollValue));
            }

            // Top-Left Recollection HP Bar (and Result Screen Vertical Recall Gauge)
            var hpFill = loader.LoadTexture(skin.HpBarFillPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback;
            var hpClearFill = loader.LoadTexture(skin.HpBarClearFillPath, TextureWrapMode.Clamp, false) ?? hpFill;
            var hpGrid = loader.LoadTexture(skin.HpBarGridPath, TextureWrapMode.Clamp, false);
            var hpGrade = loader.LoadTexture(skin.HpBarGradeOverlayPath, TextureWrapMode.Clamp, false);
            _hpFillImage.texture = hpFill;
            _hpGridImage.texture = hpGrid;
            _hpGridImage.gameObject.SetActive(hpGrid != null);
            _hpGradeImage.texture = hpGrade;
            _hpGradeImage.gameObject.SetActive(hpGrade != null);

            if (_resultHpFillImage != null) _resultHpFillImage.texture = hpClearFill;
            if (_resultHpGridImage != null) { _resultHpGridImage.texture = hpGrid; _resultHpGridImage.gameObject.SetActive(hpGrid != null); }
            if (_resultHpGradeImage != null) { _resultHpGradeImage.texture = hpGrade; _resultHpGradeImage.gameObject.SetActive(hpGrade != null); }

            // Result Screen crystal background & theme adaptation (Light vs Conflict/Lephon)
            _resultIsDarkTheme = skin.Side.IsDarkTrackStyle();
            _currentDifficultyRatingClass = difficultyRatingClass;
            _currentDifficultyLabel = difficultyLabel ?? "Future 10";
            string resBgPath = _resultIsDarkTheme
                ? (skin.ResultBgDarkPath ?? skin.BackgroundPath)
                : (skin.ResultBgLightPath ?? skin.BackgroundPath);
            var resBgTex = loader.LoadTexture(resBgPath, TextureWrapMode.Clamp, false) ?? bgTex;
            if (_resultBgImage != null && resBgTex != null)
            {
                _resultBgImage.texture = resBgTex;
                _resultBgImage.color = _resultIsDarkTheme ? new Color(0.88f, 0.86f, 0.96f, 1f) : Color.white;
                if (_resultBgFitter != null && resBgTex.height > 0)
                    _resultBgFitter.aspectRatio = (float)resBgTex.width / resBgTex.height;
            }
            if (_resultScoreCardImage != null)
                _resultScoreCardImage.sprite = HexagonUiFactory.GetResultScoreCardSprite(_resultIsDarkTheme);
            if (_resultTopBarImage != null)
                _resultTopBarImage.color = _resultIsDarkTheme
                    ? new Color(0.11f, 0.09f, 0.19f, 0.86f)
                    : new Color(0.96f, 0.96f, 0.99f, 0.86f);
            if (_resultTopBarLabel != null)
                _resultTopBarLabel.color = _resultIsDarkTheme
                    ? new Color(0.92f, 0.90f, 0.98f, 0.95f)
                    : new Color(0.24f, 0.20f, 0.34f, 0.95f);
            if (_resultMaxRecallLabel != null)
                _resultMaxRecallLabel.color = _resultIsDarkTheme
                    ? new Color(0.76f, 0.74f, 0.88f, 0.92f)
                    : new Color(0.36f, 0.32f, 0.46f, 0.92f);
            if (_resultMaxRecallText != null)
                _resultMaxRecallText.color = _resultIsDarkTheme
                    ? Color.white
                    : new Color(0.18f, 0.15f, 0.28f, 1f);
            ApplyResultDifficultyBadge(difficultyRatingClass, difficultyLabel);

            // Jacket
            var jacketTex = loader.LoadTexture(jacketPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback;
            _jacketImage.texture = jacketTex;
            _shutterJacketImage.texture = jacketTex;
            if (_shutterJacketBackImage != null)
            {
                _shutterJacketBackImage.texture = loader.WhiteFallback;
                _shutterJacketBackImage.color = skin.Side == ChartVisualSide.Light
                    ? new Color(0.46f, 0.72f, 0.80f, 0.42f)
                    : new Color(0.38f, 0.24f, 0.40f, 0.28f);
            }
            _resultJacketImage.texture = jacketTex;

            // Song texts using authentic Kazesawa-Regular / Kazesawa-Semibold (falls back to CJK OS font only if unsupported)
            Font titleFont = SelectFontForText(_kazesawaRegularFont, title, _cjkFallbackFont);
            Font artistFont = SelectFontForText(_kazesawaSemiBoldFont, artist, _cjkFallbackFont);
            _songTitleText.font = titleFont;
            _songArtistText.font = artistFont;
            _diffBadgeText.font = _kazesawaSemiBoldFont ?? _exoSemiBoldFont;
            SetSongLineFitted(_songTitleText, title, 205f);
            SetSongLineFitted(_songArtistText, artist, 205f);
            _diffBadgeText.text = difficultyLabel;

            _shutterTitleText.font = titleFont;
            _shutterTitleText.text = title;
            _shutterMusicValueText.font = SelectFontForText(_kazesawaRegularFont, artist, _cjkFallbackFont);
            _shutterMusicValueText.text = artist ?? string.Empty;
            bool hasIllust = !string.IsNullOrEmpty(jacketDesigner);
            _shutterIllustLabelText.gameObject.SetActive(hasIllust);
            _shutterIllustValueText.gameObject.SetActive(hasIllust);
            if (hasIllust)
            {
                _shutterIllustValueText.font = SelectFontForText(_kazesawaRegularFont, jacketDesigner, _cjkFallbackFont);
                _shutterIllustValueText.text = jacketDesigner;
            }
            _shutterChartValueText.font = SelectFontForText(_kazesawaRegularFont, chartDesigner, _cjkFallbackFont);
            _shutterChartValueText.text = chartDesigner ?? string.Empty;
            _resultTitleText.font = titleFont;
            _resultTitleText.text = title;
            _resultArtistText.font = artistFont;
            _resultArtistText.text = artist;

            // Dual PM + FR dots under Combo
            var pmTex = loader.LoadTexture(skin.PmDotPath, TextureWrapMode.Clamp, false);
            var frTex = loader.LoadTexture(skin.FrDotPath, TextureWrapMode.Clamp, false);
            _pmDotImage.texture = pmTex;
            _frDotImage.texture = frTex;

            // Combo color matching light/conflict theme
            _comboText.color = skin.Side.IsDarkTrackStyle()
                ? new Color(0.84f, 0.78f, 0.96f, 0.85f)
                : new Color(0.45f, 0.36f, 0.58f, 0.82f);

            // 4-Layer Clear Banners & Interlocking Shutters
            _clearPureTex = loader.LoadTexture(skin.ClearPureBannerPath, TextureWrapMode.Clamp, false);
            _clearFullTex = loader.LoadTexture(skin.ClearFullBannerPath, TextureWrapMode.Clamp, false);
            _clearNormalTex = loader.LoadTexture(skin.ClearNormalBannerPath, TextureWrapMode.Clamp, false);
            _clearFailTex = loader.LoadTexture(skin.ClearFailBannerPath, TextureWrapMode.Clamp, false);
            _clearMidPureTex = loader.LoadTexture(skin.ClearEndMidPurePath, TextureWrapMode.Clamp, false);
            _clearMidFullTex = loader.LoadTexture(skin.ClearEndMidFullPath, TextureWrapMode.Clamp, false);
            _clearMidNormalTex = loader.LoadTexture(skin.ClearEndMidNormalPath, TextureWrapMode.Clamp, false);
            _clearMidFailTex = loader.LoadTexture(skin.ClearEndMidFailPath, TextureWrapMode.Clamp, false);

            var endBackTex = loader.LoadTexture(skin.ClearEndBackPath, TextureWrapMode.Clamp, false);
            _clearEndBackImage.texture = endBackTex ?? loader.WhiteFallback;
            _clearEndBackImage.color = endBackTex != null ? new Color(1f, 1f, 1f, 0.58f) : new Color(0.24f, 0.34f, 0.44f, 0.55f);

            var stripeTopTex = loader.LoadTexture(skin.ClearEndStripeTopPath, TextureWrapMode.Repeat, false);
            var stripeBotTex = loader.LoadTexture(skin.ClearEndStripeBottomPath, TextureWrapMode.Repeat, false);
            _clearStripeTopImage.texture = stripeTopTex;
            _clearStripeTopImage.gameObject.SetActive(stripeTopTex != null);
            _clearStripeBottomImage.texture = stripeBotTex;
            _clearStripeBottomImage.gameObject.SetActive(stripeBotTex != null);

            _shutterLeftImage.texture = loader.LoadTexture(skin.ShutterLeftPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback;
            _shutterRightImage.texture = loader.LoadTexture(skin.ShutterRightPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback;
            var loadShadow = loader.LoadTexture(skin.SongLoadShadowPath, TextureWrapMode.Clamp, false);
            _shutterShadowImage.texture = loadShadow;
            // songload_shadow.png is right-side up: tip at y=347 aligns with shutter_l tip at y=424 when placed at y=+92*s!
            _shutterShadowImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            _shutterShadowImage.gameObject.SetActive(loadShadow != null);
            var jShadowTex = loader.LoadTexture(skin.JacketShadowPath, TextureWrapMode.Clamp, false);
            _shutterJacketShadowImage.texture = jShadowTex;
            _shutterJacketShadowImage.gameObject.SetActive(jShadowTex != null);
            if (_resultJacketShadowImage != null)
            {
                _resultJacketShadowImage.texture = jShadowTex;
                _resultJacketShadowImage.gameObject.SetActive(jShadowTex != null);
            }

            var gradeBackTex = loader.LoadTexture(skin.ResultGradeBackPath, TextureWrapMode.Clamp, false)
                ?? loader.LoadTexture(skin.GradeDiamondBackPath, TextureWrapMode.Clamp, false);
            _resultGradeDiamondBg.texture = gradeBackTex;
            _resultGradeDiamondBg.gameObject.SetActive(gradeBackTex != null);
        }

        public void ResetScoreRoll(double value = 0.0)
        {
            _rollValue = Math.Max(0.0, value);
            _lastDisplayedScore = -1;
            ApplyDisplayedScore((int)Math.Round(_rollValue));
        }

        private void ApplyDisplayedScore(int displayedScore)
        {
            if (_scoreDigitImages == null) return;
            int clamped = Mathf.Clamp(displayedScore, 0, 99_999_999);
            if (clamped == _lastDisplayedScore) return;
            _lastDisplayedScore = clamped;

            int v = clamped;
            for (int i = 7; i >= 0; i--)
            {
                int digit = v % 10;
                v /= 10;
                if (_scoreDigitValues[i] != digit)
                {
                    _scoreDigitValues[i] = digit;
                    ApplyScoreDigitGlyph(_scoreDigitImages[i], digit);
                }
            }
        }

        private static void ApplyScoreDigitGlyph(RawImage img, int digit)
        {
            Rect r = ScoreDigitAtlasRects[Mathf.Clamp(digit, 0, 9)];
            float x = Mathf.Max(0f, r.x - ScoreGlyphPadPx);
            float y = Mathf.Max(0f, r.y - ScoreGlyphPadPx);
            float w = Mathf.Min(ScoreAtlasW - x, r.width + ScoreGlyphPadPx * 2f);
            float h = Mathf.Min(ScoreAtlasH - y, r.height + ScoreGlyphPadPx * 2f);

            img.uvRect = new Rect(x / ScoreAtlasW, y / ScoreAtlasH, w / ScoreAtlasW, h / ScoreAtlasH);
            img.rectTransform.sizeDelta = new Vector2(w * ScoreGlyphScale, h * ScoreGlyphScale);
        }

        private static void SetSongLineFitted(Text label, string value, float maxWidth)
        {
            label.text = value ?? string.Empty;
            label.rectTransform.localScale = Vector3.one;
            float prefW = label.preferredWidth;
            if (prefW > maxWidth && prefW > 1f)
            {
                float fit = maxWidth / prefW;
                label.rectTransform.localScale = new Vector3(fit, (1f + fit) * 0.5f, 1f);
            }
        }

        public void UpdateGameplayHud(
            JudgmentStats stats,
            double chartTimeMs,
            double durationMs,
            bool isPaused,
            bool isAutoPlay,
            PlaybackSpeedConfig speedConfig,
            float nowSec,
            float deltaTime = 0.016f,
            ChartVisualSnapshot snapshot = null)
        {
            // Keep 4:3 background vertically offset identically to AffdataEdit ArcSkinManager.LateUpdate
            if (_bgMainRect != null && _cameraRig != null)
            {
                Vector2 design = _cameraRig.DesignResolution;
                float bgOffsetY = GameplayCameraRig.BackgroundOffset(design);
                _bgMainRect.anchoredPosition = new Vector2(0f, bgOffsetY);
            }

            // Exact AffdataEdit ArcSceneControlManager BackgroundDarken + Arcahv Distort/Debris/Redline overlays
            if (snapshot != null && snapshot.Scene != null)
            {
                var sc = snapshot.Scene;
                if (_bgDarkenImage != null)
                {
                    float darkenAlpha = Mathf.Clamp01((float)sc.BackgroundDarkenAlpha);
                    bool showDarken = darkenAlpha > 0.002f;
                    _bgDarkenImage.gameObject.SetActive(showDarken);
                    if (showDarken)
                    {
                        float blend = _cameraRig != null ? _cameraRig.AspectBlend : 0f;
                        float tallBoost = Mathf.Lerp(1.0f, 1.5f / 1.2f, blend);
                        float baseSize = 1228.8f;
                        _bgDarkenImage.rectTransform.sizeDelta = new Vector2(
                            baseSize * (float)sc.BackgroundDarkenScaleX,
                            baseSize * (float)sc.BackgroundDarkenScaleY * tallBoost);
                        _bgDarkenImage.color = new Color(0f, 0f, 0f, darkenAlpha);
                    }
                }

                if (_arcahvDistortImage != null && _arcahvDistortImage.texture != null)
                {
                    float a = Mathf.Clamp01((float)sc.ArcahvDistortIntensity);
                    _arcahvDistortImage.gameObject.SetActive(a > 0.002f);
                    if (a > 0.002f) _arcahvDistortImage.color = new Color(1f, 1f, 1f, a);
                }

                if (_arcahvDebrisImage != null && _arcahvDebrisImage.texture != null)
                {
                    float a = Mathf.Clamp01((float)sc.ArcahvDebrisIntensity);
                    _arcahvDebrisImage.gameObject.SetActive(a > 0.002f);
                    if (a > 0.002f)
                    {
                        _arcahvDebrisImage.color = new Color(1f, 1f, 1f, a);
                        _arcahvDebrisImage.rectTransform.anchoredPosition = new Vector2((float)sc.ArcahvDebrisOffsetX, 0f);
                    }
                }

                if (sc.ActiveRedlines != null && sc.ActiveRedlines.Count > 0 && _redlineTex != null)
                {
                    while (_redlinePool.Count < sc.ActiveRedlines.Count)
                        _redlinePool.Add(CreateRedlineImage());
                    for (int i = 0; i < _redlinePool.Count; i++)
                    {
                        if (i < sc.ActiveRedlines.Count)
                        {
                            var rl = sc.ActiveRedlines[i];
                            _redlinePool[i].gameObject.SetActive(true);
                            _redlinePool[i].rectTransform.anchoredPosition = new Vector2(0f, rl.DesignY - 480f);
                            _redlinePool[i].color = new Color(1f, 1f, 1f, rl.Alpha);
                        }
                        else
                        {
                            _redlinePool[i].gameObject.SetActive(false);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < _redlinePool.Count; i++)
                        if (_redlinePool[i].gameObject.activeSelf) _redlinePool[i].gameObject.SetActive(false);
                }

                if (_gameplayHudGroup != null)
                    _gameplayHudGroup.alpha = Mathf.Clamp01(1f - (float)sc.HudDissolveAmount);
            }

            // Recollection HP Bar
            float hpPct = stats.TotalObjects > 0
                ? Mathf.Clamp01((stats.PureCount + stats.FarCount * 0.5f - stats.LostCount * 2f) / Mathf.Max(1f, stats.TotalObjects * 0.35f))
                : 0f;
            int hpVal = Mathf.Clamp(Mathf.RoundToInt(hpPct * 100f), 0, 100);
            _hpNumberText.text = hpVal.ToString();
            float fillFrac = Mathf.Clamp01(hpVal / 100f);
            _hpFillMaskRect.anchorMax = new Vector2(1f, fillFrac);
            _hpFillImage.uvRect = new Rect(0f, 0f, 1f, fillFrac);
            _hpFillImage.gameObject.SetActive(fillFrac > 0.005f);

            // Companion top _clear.png glow only fades in softly when HP >= 70 (Clear state)
            if (_bgOverlayImage != null && _bgOverlayImage.gameObject.activeSelf)
            {
                float clearFactor = Mathf.Clamp01((hpVal - 65f) / 35f);
                float breath = 0.24f + 0.14f * Mathf.Sin(nowSec * 1.4f);
                _bgOverlayImage.color = new Color(1f, 1f, 1f, clearFactor * breath);
            }

            // Smooth exponential ease-out score rolling with pixel-locked tabular digits (no horizontal jitter)
            double targetScore = stats.Score;
            if (isPaused || targetScore < _rollValue)
            {
                _rollValue = targetScore;
            }
            else if (targetScore > _rollValue)
            {
                double dtClamped = Math.Min(Math.Max(deltaTime, 0.0), 0.1);
                double diff = targetScore - _rollValue;
                if (diff <= 0.5)
                {
                    _rollValue = targetScore;
                }
                else
                {
                    double alpha = 1.0 - Math.Exp(-ScoreSmoothRate * dtClamped);
                    double step = diff * alpha;
                    // Guarantee smooth tail convergence without stalling on the final few points
                    double minStep = Math.Min(diff, Math.Max(1.0, diff * 0.08) * (dtClamped * 60.0));
                    _rollValue = Math.Min(targetScore, _rollValue + Math.Max(step, minStep));
                }
            }
            ApplyDisplayedScore((int)Math.Round(_rollValue));

            // Song progress bar & pulsing progress_glow.png (exact FullPlaybackHud.cs!)
            float frac = durationMs > 0.0 ? Mathf.Clamp01((float)(chartTimeMs / durationMs)) : 0f;
            float progW = SongProgressFullWidth * frac;
            _songProgressFillRect.sizeDelta = new Vector2(progW, 4f);
            if (_songProgressGlowImage != null && _songProgressGlowImage.gameObject.activeSelf)
            {
                _songProgressGlowImage.rectTransform.anchoredPosition = new Vector2(-405f + progW, -90f);
                float glowA = Mathf.Lerp(1f, 200f / 255f, Mathf.PingPong(nowSec, 0.7f) / 0.7f);
                _songProgressGlowImage.color = new Color(1f, 1f, 1f, glowA);
            }

            // Center Combo + Dual PM/FR indicator dots (exact ArcScoreManager: hidden when combo < 2!)
            if (stats.Combo >= 2)
            {
                _comboText.gameObject.SetActive(true);
                _comboText.text = stats.Combo.ToString();
                _pmDotImage.gameObject.SetActive(stats.IsPureMemory && _pmDotImage.texture != null);
                _frDotImage.gameObject.SetActive((stats.IsPureMemory || stats.IsFullRecall) && _frDotImage.texture != null);
            }
            else
            {
                _comboText.gameObject.SetActive(false);
                _pmDotImage.gameObject.SetActive(false);
                _frDotImage.gameObject.SetActive(false);
            }

            // Pause button visual feedback
            if (_pausePanelImage != null && _pauseNormalTex != null)
                _pausePanelImage.texture = isPaused && _pausePressedTex != null ? _pausePressedTex : _pauseNormalTex;
        }

        public void SetShutterState(
            float closeProgress,
            bool showSongLoadCard,
            float cardAlphaOverride = -1f,
            bool isOpeningMotion = false,
            float cardScaleMultiplier = 1f,
            float shadowAlphaOverride = -1f)
        {
            float p = Mathf.Clamp01(closeProgress);
            bool showCard = showSongLoadCard && (cardAlphaOverride < 0f || cardAlphaOverride > 0.002f);
            float cardAlpha = showCard
                ? (cardAlphaOverride >= 0f ? Mathf.Clamp01(cardAlphaOverride) : Mathf.Clamp01((p - 0.35f) / 0.65f))
                : 0f;
            float shadowAlpha = showSongLoadCard
                ? (shadowAlphaOverride >= 0f ? Mathf.Clamp01(shadowAlphaOverride) : cardAlpha)
                : 0f;

            bool visible = p > 0.002f || (showCard && cardAlpha > 0.002f) || shadowAlpha > 0.002f;
            _shutterRoot.SetActive(visible);
            if (!visible) return;

            // Exact uniform pixel-locked chevron interlock measured from shutter_l (1216x965, tip x=1195,y=424)
            // and shutter_r (425x965, V-notch x=320,y=428) -> seam offset = 874px (0.00px gap on every aspect ratio!)
            Vector2 canvasSize = _shutterRootRect != null && _shutterRootRect.rect.width > 10f
                ? _shutterRootRect.rect.size
                : new Vector2(1280f, 720f);
            float s = Mathf.Max(canvasSize.x / 1280f, canvasSize.y / 960f);

            _shutterLeftRect.sizeDelta = new Vector2(1216f * s, 965f * s);
            _shutterRightRect.sizeDelta = new Vector2(425f * s, 965f * s);

            // Match vulcanus.mp4 door motion: OutCubic on close, smooth quadratic-in-out on open
            float ease = isOpeningMotion
                ? 1f - Mathf.Pow(1f - p, 1.65f)
                : 1f - (1f - p) * (1f - p) * (1f - p);
            float closedLeftX = 0f;
            float openLeftX = -1240f * s;
            float closedRightX = 874f * s;
            float openRightX = canvasSize.x + 60f * s;

            float curLeftX = Mathf.Lerp(openLeftX, closedLeftX, ease);
            _shutterLeftRect.anchoredPosition = new Vector2(curLeftX, 0f);
            _shutterRightRect.anchoredPosition = new Vector2(Mathf.Lerp(openRightX, closedRightX, ease), 0f);

            if (_shutterShadowRect != null)
            {
                // Exact 1:1 measurement: songload_shadow (1199x612) tip at y_local=347 locks to shutter_l tip at y=424
                // when placed at y=+96*s; sits between ShutterLeft and ShutterRight so ZERO white bevel shows!
                bool showShadow = shadowAlpha > 0.002f;
                _shutterShadowRect.gameObject.SetActive(showShadow);
                _shutterShadowRect.sizeDelta = new Vector2(1199f * s, 612f * s);
                _shutterShadowRect.anchoredPosition = new Vector2(curLeftX, 96f * s);
                if (_shutterShadowGroup != null) _shutterShadowGroup.alpha = shadowAlpha;
            }

            if (_shutterCardContentRect != null)
            {
                // Native design coordinates are 1280x960 (matching 4:3 iPad reference 1:1); scale cleanly for 16:9 too
                float fitScale = Mathf.Min(s, canvasSize.y / 960f);
                float finalScale = fitScale * Mathf.Max(0.5f, cardScaleMultiplier);
                _shutterCardContentRect.localScale = new Vector3(finalScale, finalScale, 1f);
                _shutterCardContentRect.anchoredPosition = new Vector2(0f, (s - fitScale) * 90f);
            }

            _shutterCardRoot.SetActive(showCard);
            if (showCard)
                _shutterCardGroup.alpha = cardAlpha;
        }

        public void SetClearBannerState(bool active, float alpha, JudgmentStats stats, float elapsedSec = 0f, float totalDurationSec = 3.35f)
        {
            _clearBannerRoot.SetActive(active);
            if (!active) return;

            SetPracticeControlsVisible(false);

            Texture2D textTex = stats.IsPureMemory ? _clearPureTex
                : (stats.IsFullRecall ? _clearFullTex : _clearNormalTex);
            Texture2D midTex = stats.IsPureMemory ? _clearMidPureTex
                : (stats.IsFullRecall ? _clearMidFullTex : _clearMidNormalTex);

            _clearBannerImage.texture = textTex ?? _clearNormalTex;
            _clearEndDiamondImage.texture = midTex ?? _clearMidNormalTex;
            _clearEndDiamondImage.gameObject.SetActive(_clearEndDiamondImage.texture != null);

            // Exact vulcanus.mp4 entry (0..0.45s inward zoom), majestic hold (0.45..2.85s), smooth exit (2.85..3.35s outward zoom)
            float enterT = Mathf.Clamp01(elapsedSec / 0.45f);
            float enterEase = 1f - (1f - enterT) * (1f - enterT) * (1f - enterT);
            float exitStart = Mathf.Max(0.6f, totalDurationSec - 0.50f);
            float exitT = elapsedSec > exitStart ? Mathf.Clamp01((elapsedSec - exitStart) / 0.50f) : 0f;
            float exitEase = exitT * exitT;

            float computedAlpha = elapsedSec <= 0.45f
                ? enterEase
                : (exitT > 0f ? 1f - exitEase : 1f);
            _clearBannerGroup.alpha = Mathf.Clamp01(Mathf.Min(alpha, computedAlpha));

            float diamondScale = elapsedSec <= 0.45f
                ? Mathf.Lerp(1.32f, 1.0f, enterEase)
                : Mathf.Lerp(1.0f, 1.18f, exitEase);
            _clearEndDiamondImage.rectTransform.localScale = new Vector3(diamondScale, diamondScale, 1f);

            float textScale = elapsedSec <= 0.45f
                ? Mathf.Lerp(1.55f, 1.0f, enterEase)
                : Mathf.Lerp(1.0f, 1.24f, exitEase);
            _clearBannerImage.rectTransform.localScale = new Vector3(textScale, textScale, 1f);

            // Smooth horizontal scroll of top & bottom diagonal chevron stripes (exact 45-deg native aspect!)
            float uScroll = elapsedSec * 0.14f;
            if (_clearStripeTopImage != null && _clearStripeTopImage.gameObject.activeSelf)
                _clearStripeTopImage.uvRect = new Rect(-uScroll, 0f, 0.82f, 1f);
            if (_clearStripeBottomImage != null && _clearStripeBottomImage.gameObject.activeSelf)
                _clearStripeBottomImage.uvRect = new Rect(uScroll, 0f, 0.82f, 1f);
        }

        public void SetResultOverlayState(bool active, JudgmentStats stats, AssetSkinManager skinManager, SkinTextureLoader loader)
        {
            _resultRoot.SetActive(active);
            if (!active)
                return;

            SetPracticeControlsVisible(false);

            // Clear status art banner (authentic clear_pure / clear_full / clear_normal / clear_fail.png)
            Texture2D clearArt = stats.IsPureMemory ? _clearPureTex
                : (stats.IsFullRecall ? _clearFullTex
                : (stats.Score >= 8_600_000 ? _clearNormalTex : _clearFailTex));
            if (_resultClearBannerImage != null && clearArt != null)
            {
                _resultClearBannerImage.texture = clearArt;
                _resultClearBannerImage.gameObject.SetActive(true);
                _resultClearTitleText.gameObject.SetActive(false);
            }
            else
            {
                if (_resultClearBannerImage != null) _resultClearBannerImage.gameObject.SetActive(false);
                _resultClearTitleText.gameObject.SetActive(true);
                _resultClearTitleText.text = stats.IsPureMemory ? "PURE MEMORY"
                    : (stats.IsFullRecall ? "FULL RECALL" : "TRACK COMPLETE");
            }

            _resultScoreText.text = FormatScoreWithApostrophes(stats.Score);
            if (_resultSubBarLeftText != null)
                _resultSubBarLeftText.text = "HIGH SCORE";
            if (_resultSubBarRightText != null)
            {
                int totalJudged = Math.Max(1, stats.TotalObjects);
                double acc = 100.0 * (stats.PureCount + stats.FarCount * 0.5) / totalJudged;
                _resultSubBarRightText.text = $"+{FormatScoreWithApostrophes(stats.Score)}   ·   {acc:F2}%";
            }

            // Recollection gauge beside jacket
            float recallPct = stats.TotalObjects > 0
                ? Mathf.Clamp01((float)(stats.PureCount + stats.FarCount * 0.5) / stats.TotalObjects)
                : 1f;
            if (_resultHpFillImage != null)
            {
                var rt = _resultHpFillImage.rectTransform;
                rt.anchorMax = new Vector2(1f, Mathf.Clamp(recallPct, 0.04f, 1f));
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
            if (_resultHpValueText != null)
                _resultHpValueText.text = Mathf.RoundToInt(recallPct * 100f).ToString();

            _resultMaxRecallText.text = stats.MaxCombo.ToString();
            _resultPureCountText.text = stats.PureCount.ToString();
            _resultPureSubText.text = $"(+{stats.ShinyPureCount})";
            _resultFarCountText.text = stats.FarCount.ToString();
            _resultFarSubText.text = stats.FarCount > 0 ? $"E {stats.FarEarlyCount} / L {stats.FarLateCount}" : "";
            _resultLostCountText.text = stats.LostCount.ToString();

            string gradePath = skinManager?.ResolveGradeImagePath(stats.Score);
            var gradeTex = !string.IsNullOrEmpty(gradePath) ? loader.LoadTexture(gradePath, TextureWrapMode.Clamp, false) : null;
            _resultGradeImage.texture = gradeTex;
            _resultGradeImage.gameObject.SetActive(gradeTex != null);
        }

        private void ApplyResultDifficultyBadge(int ratingClass, string difficultyLabel)
        {
            if (_resultDiffDiamondImage == null) return;

            Color diffColor;
            string defaultClass;
            switch (ratingClass)
            {
                case 0: diffColor = new Color(0.24f, 0.65f, 0.80f, 1f); defaultClass = "PAST"; break;
                case 1: diffColor = new Color(0.29f, 0.64f, 0.42f, 1f); defaultClass = "PRESENT"; break;
                case 3: diffColor = new Color(0.66f, 0.14f, 0.27f, 1f); defaultClass = "BEYOND"; break;
                case 4: diffColor = new Color(0.38f, 0.34f, 0.56f, 1f); defaultClass = "ETERNAL"; break;
                default: diffColor = new Color(0.55f, 0.25f, 0.62f, 1f); defaultClass = "FUTURE"; break;
            }

            _resultDiffDiamondImage.color = diffColor;

            string ratingNum = "";
            string clsName = defaultClass;
            if (!string.IsNullOrWhiteSpace(difficultyLabel))
            {
                string[] parts = difficultyLabel.Trim().Split(' ');
                if (parts.Length >= 2)
                {
                    clsName = parts[0].ToUpperInvariant();
                    ratingNum = parts[1];
                }
                else
                {
                    ratingNum = difficultyLabel.Trim();
                }
            }

            if (_resultDiffRatingText != null) _resultDiffRatingText.text = string.IsNullOrEmpty(ratingNum) ? "?" : ratingNum;
            if (_resultDiffClassText != null)
            {
                _resultDiffClassText.text = clsName;
                _resultDiffClassText.color = _resultIsDarkTheme
                    ? Color.Lerp(diffColor, Color.white, 0.38f)
                    : Color.Lerp(diffColor, new Color(0.18f, 0.14f, 0.26f, 1f), 0.15f);
            }
        }

        public void SetPracticeControlsVisible(bool visible)
        {
            if (!visible && _pauseAndPractice != null)
                _pauseAndPractice.HideAll();
        }

        private void LoadFonts()
        {
            _exoRegularFont = Resources.Load<Font>("Fonts/Exo-Regular");
            _exoSemiBoldFont = Resources.Load<Font>("Fonts/Exo-SemiBold");
            _kazesawaRegularFont = Resources.Load<Font>("Fonts/Kazesawa-Regular");
            _kazesawaSemiBoldFont = Resources.Load<Font>("Fonts/Kazesawa-Semibold");
            _geosansLightFont = Resources.Load<Font>("Fonts/GeosansLight");

            try
            {
                _cjkFallbackFont = Font.CreateDynamicFontFromOSFont(
                    new[]
                    {
                        "PingFangSC-Regular", "PingFangSC-Medium", "PingFang SC",
                        "STHeitiSC-Light", "Heiti SC", "Hiragino Sans",
                        "Microsoft YaHei UI", "Hiragino Sans GB",
                        "HelveticaNeue", "Helvetica Neue", "Segoe UI", "Arial"
                    }, 24);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameplayHudAndOverlayController] OS CJK font fallback unavailable: {ex.Message}");
                _cjkFallbackFont = null;
            }
            if (_cjkFallbackFont == null)
                _cjkFallbackFont = _kazesawaRegularFont ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            if (_exoRegularFont == null) _exoRegularFont = _cjkFallbackFont;
            if (_exoSemiBoldFont == null) _exoSemiBoldFont = _exoRegularFont;
            if (_kazesawaRegularFont == null) _kazesawaRegularFont = _exoRegularFont;
            if (_kazesawaSemiBoldFont == null) _kazesawaSemiBoldFont = _kazesawaRegularFont;
            if (_geosansLightFont == null) _geosansLightFont = _exoRegularFont;
        }

        private void BuildBackgroundCanvas(Camera mainCamera, Transform parent)
        {
            // Exact AffdataEdit ArcSkinManager background canvas: 1280x720 matchWidthOrHeight=0, image sizeDelta=(1280, 960)
            var go = new GameObject("BackgroundCanvas");
            go.transform.SetParent(parent, false);
            _bgCanvas = go.AddComponent<Canvas>();
            _bgCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            _bgCanvas.worldCamera = mainCamera;
            _bgCanvas.planeDistance = 500f;
            _bgCanvas.sortingOrder = -100;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0f;

            Shader bgShader = Shader.Find("ArcPractice/Background")
                ?? Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("UI/Default")
                ?? Shader.Find("Sprites/Default");
            _bgShaderMat = new Material(bgShader) { renderQueue = 1000 };
            _bgOverlayShaderMat = new Material(bgShader) { renderQueue = 1005 };

            _bgMainRect = CreateRect(go.transform, "BgMain",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1280f, 960f));
            _bgMainImage = _bgMainRect.gameObject.AddComponent<RawImage>();
            _bgMainImage.raycastTarget = false;
            _bgMainImage.material = _bgShaderMat;

            // Companion _clear.png sits as child of BgMain so it shares the exact 4:3 framing
            var ovRect = CreateRect(_bgMainRect, "BgClearOverlay",
                new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, Vector2.zero);
            _bgOverlayImage = ovRect.gameObject.AddComponent<RawImage>();
            _bgOverlayImage.raycastTarget = false;
            _bgOverlayImage.material = _bgOverlayShaderMat;
            _bgOverlayImage.gameObject.SetActive(false);

            // Arcahv Distort & Debris overlays (exact 1280x960 space inside BgMain)
            var distortRect = CreateRect(_bgMainRect, "ArcahvDistort",
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _arcahvDistortImage = distortRect.gameObject.AddComponent<RawImage>();
            _arcahvDistortImage.raycastTarget = false;
            _arcahvDistortImage.material = _bgOverlayShaderMat;
            _arcahvDistortImage.gameObject.SetActive(false);

            var debrisRect = CreateRect(_bgMainRect, "ArcahvDebris",
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _arcahvDebrisImage = debrisRect.gameObject.AddComponent<RawImage>();
            _arcahvDebrisImage.raycastTarget = false;
            _arcahvDebrisImage.material = _bgOverlayShaderMat;
            _arcahvDebrisImage.gameObject.SetActive(false);

            // Exact AffdataEdit ArcSceneControlManager BackgroundDarkenLayer (t_bg_darken.png)
            var darkenRect = CreateRect(go.transform, "BgDarkenLayer",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1228.8f, 1228.8f));
            _bgDarkenImage = darkenRect.gameObject.AddComponent<RawImage>();
            _bgDarkenImage.raycastTarget = false;
            _bgDarkenImage.material = _bgOverlayShaderMat;
            _bgDarkenImage.color = new Color(0f, 0f, 0f, 0f);
            _bgDarkenImage.gameObject.SetActive(false);
        }

        private RawImage CreateRedlineImage()
        {
            var rect = CreateRect(_bgMainRect, "ArcahvRedline",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1280f, 24f));
            var img = rect.gameObject.AddComponent<RawImage>();
            img.raycastTarget = false;
            img.material = _bgOverlayShaderMat;
            img.texture = _redlineTex;
            return img;
        }

        private void BuildForegroundHudCanvas(Camera mainCamera, Transform parent)
        {
            // ScreenSpaceCamera at planeDistance = 0.5f: cleanly in front of all 3D notes & track AND visible in screenshots!
            var go = new GameObject("GameplayHudCanvas");
            go.transform.SetParent(parent, false);
            _hudCanvas = go.AddComponent<Canvas>();
            _hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            _hudCanvas.worldCamera = mainCamera;
            _hudCanvas.planeDistance = 0.5f;
            _hudCanvas.sortingOrder = 100;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            go.AddComponent<GraphicRaycaster>();

            var hudGroupRect = CreateRect(go.transform, "GameplayHudGroup", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _gameplayHudGroup = hudGroupRect.gameObject.AddComponent<CanvasGroup>();

            BuildTopLeftPauseAndHp(hudGroupRect);
            BuildTopRightScoreAndSongCard(hudGroupRect);
            BuildCenterCombo(hudGroupRect);
            BuildClearBanner(go.transform);
            _pauseAndPractice = new GameplayPauseAndPracticeOverlay();
            _pauseAndPractice.Initialize(go.transform, _geosansLightFont ?? _exoRegularFont, _cjkFallbackFont, _exoSemiBoldFont ?? _exoRegularFont);
            // ResultOverlay MUST sit underneath ShutterOverlay so closing shutters cover gameplay & open to reveal Result!
            BuildResultOverlay(go.transform);
            BuildInterlockingShutters(go.transform);
        }

        private void BuildTopLeftPauseAndHp(Transform root)
        {
            // Authentic AffdataEdit FullPlaybackHud uileft.png Pause panel (356x140 * 0.667 = 237.45 x 93.38, top = -20)
            var pauseRect = CreateRect(root, "PausePanel",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(158f, -20f), new Vector2(237.45f, 93.38f));
            _pausePanelImage = pauseRect.gameObject.AddComponent<RawImage>();
            _pausePanelImage.color = new Color(0.14f, 0.12f, 0.22f, 0.78f);
            _pauseButton = pauseRect.gameObject.AddComponent<Button>();
            _pauseButton.onClick.AddListener(() => PauseToggleRequested?.Invoke());

            // Slender Vertical Recollection HP Bar at far left edge (exact 39:487 aspect -> 28x350)
            var hpContainer = CreateRect(root, "RecollectionHpBar",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(14f, -12f), new Vector2(28f, 350f));
            var hpBg = hpContainer.gameObject.AddComponent<Image>();
            hpBg.color = new Color(0.06f, 0.06f, 0.12f, 0.65f);

            var fillMaskGo = new GameObject("FillMask");
            fillMaskGo.transform.SetParent(hpContainer, false);
            _hpFillMaskRect = fillMaskGo.AddComponent<RectTransform>();
            _hpFillMaskRect.anchorMin = new Vector2(0f, 0f);
            _hpFillMaskRect.anchorMax = new Vector2(1f, 0.0f);
            _hpFillMaskRect.offsetMin = new Vector2(2f, 2f);
            _hpFillMaskRect.offsetMax = new Vector2(-2f, -2f);

            _hpFillImage = CreateFullStretchRawImage(fillMaskGo.transform, "HpFill");
            _hpGridImage = CreateFullStretchRawImage(hpContainer, "HpGrid");
            _hpGradeImage = CreateFullStretchRawImage(hpContainer, "HpGrade");

            _hpNumberText = CreateText(hpContainer, "HpNumber", "0", _exoSemiBoldFont, 15, TextAnchor.UpperCenter, Color.white);
            AddSoftShadow(_hpNumberText);
            var numRect = _hpNumberText.rectTransform;
            numRect.anchorMin = new Vector2(0f, 1f);
            numRect.anchorMax = new Vector2(1f, 1f);
            numRect.pivot = new Vector2(0.5f, 1f);
            numRect.anchoredPosition = new Vector2(0f, -2f);
            numRect.sizeDelta = new Vector2(14f, 22f);
        }

        private void BuildTopRightScoreAndSongCard(Transform root)
        {
            // Authentic Arcaea / FullPlaybackHud uiright.png (616x314 * 0.6667 = 410.69 x 209.34, overhang = +25, top = -20)
            var rightRect = CreateRect(root, "TopRightPanel",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(25f, -20f), new Vector2(410.69f, 209.34f));
            _scorePanelImage = rightRect.gameObject.AddComponent<RawImage>();
            _scorePanelImage.raycastTarget = false;
            _scorePanelImage.color = Color.white;

            // Authentic FreeType stroked ScoreBitmap.png 8-digit tabular counter (exact #503C5A purple outline, zero jitter!)
            Shader bmpShader = Shader.Find("ArcPractice/BitmapText")
                ?? Shader.Find("UI/Default")
                ?? Shader.Find("Sprites/Default");
            _scoreBitmapMat = new Material(bmpShader);
            _scoreBitmapMat.SetColor("_FaceColor", Color.white);
            _scoreBitmapMat.SetColor("_OutlineColor", new Color32(80, 60, 90, 255));

            var scoreRow = CreateRect(rightRect, "ScoreRow",
                Vector2.one, Vector2.one, new Vector2(0f, 0.5f),
                new Vector2(-330f, -57f), new Vector2(290f, 56f));
            _scoreDigitImages = new RawImage[8];
            const float digitSlotW = 35.6f;
            for (int i = 0; i < 8; i++)
            {
                var dRect = CreateRect(scoreRow, $"ScoreDigit_{i}",
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2((i + 0.5f) * digitSlotW, 0f), new Vector2(36f, 48f));
                var img = dRect.gameObject.AddComponent<RawImage>();
                img.raycastTarget = false;
                img.material = _scoreBitmapMat;
                img.color = Color.white;
                _scoreDigitImages[i] = img;
                _scoreDigitValues[i] = -1;
                ApplyScoreDigitGlyph(img, 0);
                _scoreDigitValues[i] = 0;
            }
            _lastDisplayedScore = 0;

            // Difficulty badge ribbon (cutoff_dia_0..4.png: 226x49 * 0.67 = 151.42 x 32.83 @ -25, -90)
            var cutoffRect = CreateRect(rightRect, "CutoffDia",
                Vector2.one, Vector2.one, Vector2.one,
                new Vector2(-25f, -90f), new Vector2(151.42f, 32.83f));
            _cutoffDiaImage = cutoffRect.gameObject.AddComponent<RawImage>();
            _cutoffDiaImage.raycastTarget = false;

            _diffBadgeText = CreateText(rightRect, "Difficulty", "Future 10+", _kazesawaSemiBoldFont, 18, TextAnchor.MiddleCenter, Color.white);
            AddSoftShadow(_diffBadgeText);
            var diffRect = _diffBadgeText.rectTransform;
            diffRect.anchorMin = diffRect.anchorMax = Vector2.one;
            diffRect.pivot = new Vector2(0.5f, 0.5f);
            diffRect.anchoredPosition = new Vector2(-84f, -107f);
            diffRect.sizeDelta = new Vector2(118f, 30f);

            // Song progress bar & pulsing glow rendered ABOVE CutoffDia seam so it sweeps cleanly all the way to the far right edge!
            var progRect = CreateRect(rightRect, "Progress",
                Vector2.one, Vector2.one, new Vector2(0f, 0.5f),
                new Vector2(-405.05f, -90.08f), new Vector2(0f, 4f));
            var progImg = progRect.gameObject.AddComponent<Image>();
            progImg.color = new Color32(223, 219, 229, 255);
            progImg.raycastTarget = false;
            _songProgressFillRect = progRect;

            var glowRect = CreateRect(rightRect, "ProgressGlow",
                Vector2.one, Vector2.one, new Vector2(0.5f, 0.5f),
                new Vector2(-405.05f, -90.08f), new Vector2(23.1f, 23.1f));
            _songProgressGlowImage = glowRect.gameObject.AddComponent<RawImage>();
            _songProgressGlowImage.raycastTarget = false;

            // Jacket (exact FullPlaybackHud: center at -302, -158, 90x90 + subtle drop shadow)
            var jacketRect = CreateRect(rightRect, "Jacket",
                Vector2.one, Vector2.one, new Vector2(0.5f, 0.5f),
                new Vector2(-302f, -158f), new Vector2(90f, 90f));
            _jacketImage = jacketRect.gameObject.AddComponent<RawImage>();
            _jacketImage.raycastTarget = false;
            var jShadow = jacketRect.gameObject.AddComponent<Shadow>();
            jShadow.effectColor = new Color(0f, 0f, 0f, 0.45f);
            jShadow.effectDistance = new Vector2(2f, -2f);

            // Title & Artist (exact FullPlaybackHud: Kazesawa-Regular 20pt @ -245,-145 & Kazesawa-Semibold 16pt @ -245,-173)
            _songTitleText = CreateText(rightRect, "Title", "Vulcānus", _kazesawaRegularFont, 20, TextAnchor.MiddleLeft, Color.white);
            _songTitleText.horizontalOverflow = HorizontalWrapMode.Overflow;
            AddSoftShadow(_songTitleText);
            var tRect = _songTitleText.rectTransform;
            tRect.anchorMin = tRect.anchorMax = Vector2.one;
            tRect.pivot = new Vector2(0f, 0.5f);
            tRect.anchoredPosition = new Vector2(-245f, -145f);
            tRect.sizeDelta = new Vector2(205f, 30f);

            _songArtistText = CreateText(rightRect, "Artist", "Team Grimoire vs Aoi", _kazesawaSemiBoldFont, 16, TextAnchor.MiddleLeft, Color.white);
            _songArtistText.horizontalOverflow = HorizontalWrapMode.Overflow;
            AddSoftShadow(_songArtistText);
            var aRect = _songArtistText.rectTransform;
            aRect.anchorMin = aRect.anchorMax = Vector2.one;
            aRect.pivot = new Vector2(0f, 0.5f);
            aRect.anchoredPosition = new Vector2(-245f, -173f);
            aRect.sizeDelta = new Vector2(205f, 24f);
        }

        private void BuildCenterCombo(Transform root)
        {
            // Exact ArcEditor Combo position: centered slightly below Sky Input line
            var comboRect = CreateRect(root, "ComboContainer",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -44f), new Vector2(340f, 120f));
            _comboText = CreateText(comboRect, "ComboText", "0", _geosansLightFont, 88, TextAnchor.MiddleCenter, new Color(0.45f, 0.36f, 0.58f, 0.82f));
            StretchFull(_comboText.rectTransform);
            _comboText.gameObject.SetActive(false);

            // Dual PM (purple) + FR (cyan) dots side-by-side right underneath combo (matching vulcanus.mp4!)
            var pmRect = CreateRect(comboRect, "PmDot",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(-7f, 6f), new Vector2(9f, 9f));
            _pmDotImage = pmRect.gameObject.AddComponent<RawImage>();
            _pmDotImage.raycastTarget = false;
            _pmDotImage.gameObject.SetActive(false);

            var frRect = CreateRect(comboRect, "FrDot",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(7f, 6f), new Vector2(9f, 9f));
            _frDotImage = frRect.gameObject.AddComponent<RawImage>();
            _frDotImage.raycastTarget = false;
            _frDotImage.gameObject.SetActive(false);
        }

        private void BuildClearBanner(Transform root)
        {
            // Full-screen container for the 4-layer Arcaea Clear Banner (end_mid diamond + end_back ribbon + stripes + clear text)
            var container = CreateRect(root, "ClearBanner", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _clearBannerRoot = container.gameObject;
            _clearBannerGroup = _clearBannerRoot.AddComponent<CanvasGroup>();
            _clearBannerGroup.blocksRaycasts = false;

            // Layer 1: Full-width horizontal translucent frosted ribbon (end_back_p) behind the diamond
            var backRect = CreateRect(container, "ClearEndBack",
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(0f, 126f));
            _clearEndBackImage = backRect.gameObject.AddComponent<RawImage>();
            _clearEndBackImage.raycastTarget = false;

            // Layer 2: Top & bottom scrolling dark-indigo diagonal chevron stripes (end_stripe_top_p / bottom_p)
            var topStripeRect = CreateRect(container, "ClearStripeTop",
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 75f), new Vector2(0f, 24f));
            _clearStripeTopImage = topStripeRect.gameObject.AddComponent<RawImage>();
            _clearStripeTopImage.raycastTarget = false;

            var botStripeRect = CreateRect(container, "ClearStripeBottom",
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -75f), new Vector2(0f, 24f));
            _clearStripeBottomImage = botStripeRect.gameObject.AddComponent<RawImage>();
            _clearStripeBottomImage.raycastTarget = false;

            // Layer 3: Center translucent glass diamond (end_mid_p / f / c / ff) sitting cleanly OVER the ribbon & stripes!
            var diamondRect = CreateRect(container, "ClearEndDiamond",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(560f, 560f));
            _clearEndDiamondImage = diamondRect.gameObject.AddComponent<RawImage>();
            _clearEndDiamondImage.raycastTarget = false;

            // Layer 4: Center glowing clear title text (clear_pure / clear_full / clear_normal, native 837:103 aspect)
            var textRect = CreateRect(container, "ClearBannerText",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(560f, 69f));
            _clearBannerImage = textRect.gameObject.AddComponent<RawImage>();
            _clearBannerImage.raycastTarget = false;

            _clearBannerRoot.SetActive(false);
        }

        private void BuildInterlockingShutters(Transform root)
        {
            var shRoot = CreateRect(root, "ShutterOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _shutterRoot = shRoot.gameObject;
            _shutterRootRect = shRoot;

            // Exact Arcaea draw order:
            // 1. ShutterLeft (white left door)
            // 2. SongLoadShadow (gray chevron band locked to ShutterLeft)
            // 3. ShutterRight (purple right door OVER both so its clean lavender-purple bevel seals the seam with 0px white gap!)
            // 4. ShutterSongCard (jacket, translucent jacket echo, title, credits above everything)
            _shutterLeftRect = CreateRect(shRoot, "ShutterLeft", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(1216f, 965f));
            _shutterLeftImage = _shutterLeftRect.gameObject.AddComponent<RawImage>();
            _shutterLeftImage.raycastTarget = false;

            _shutterShadowRect = CreateRect(shRoot, "SongLoadShadow", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 96f), new Vector2(1199f, 612f));
            _shutterShadowGroup = _shutterShadowRect.gameObject.AddComponent<CanvasGroup>();
            _shutterShadowGroup.blocksRaycasts = false;
            _shutterShadowImage = _shutterShadowRect.gameObject.AddComponent<RawImage>();
            _shutterShadowImage.raycastTarget = false;
            _shutterShadowImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            _shutterShadowImage.color = new Color(1f, 1f, 1f, 0.94f);

            _shutterRightRect = CreateRect(shRoot, "ShutterRight", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(874f, 0f), new Vector2(425f, 965f));
            _shutterRightImage = _shutterRightRect.gameObject.AddComponent<RawImage>();
            _shutterRightImage.raycastTarget = false;

            var cardRect = CreateRect(shRoot, "ShutterSongCard", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _shutterCardRoot = cardRect.gameObject;
            _shutterCardGroup = _shutterCardRoot.AddComponent<CanvasGroup>();
            _shutterCardGroup.blocksRaycasts = false;

            // Scalable inner container authored in exact 1280x960 reference coordinates
            _shutterCardContentRect = CreateRect(cardRect, "ShutterCardContent",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1280f, 960f));

            // Signature Arcaea translucent offset jacket echo (+22px right, -22px down, same 428x428 jacket artwork!)
            var jBackRect = CreateRect(_shutterCardContentRect, "ShutterJacketEchoBack", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(22f, 108f), new Vector2(428f, 428f));
            _shutterJacketBackImage = jBackRect.gameObject.AddComponent<RawImage>();
            _shutterJacketBackImage.color = new Color(0.66f, 0.60f, 0.72f, 0.36f);
            _shutterJacketBackImage.raycastTarget = false;

            // Subtle hairline drop shadow tightly around jacket (no thick top/left frame)
            var jShadowRect = CreateRect(_shutterCardContentRect, "ShutterJacketShadow", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 130f), new Vector2(436f, 436f));
            _shutterJacketShadowImage = jShadowRect.gameObject.AddComponent<RawImage>();
            _shutterJacketShadowImage.raycastTarget = false;
            _shutterJacketShadowImage.color = new Color(1f, 1f, 1f, 0.24f);

            // Jacket (exact 428x428 centered at y=+130 in 1280x960 matching 4:3 reference!)
            var jRect = CreateRect(_shutterCardContentRect, "ShutterJacket", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 130f), new Vector2(428f, 428f));
            _shutterJacketImage = jRect.gameObject.AddComponent<RawImage>();
            _shutterJacketImage.raycastTarget = false;

            // Song title centered directly below jacket inside the gray band (70pt @ y=-148 -> visual center -154.3!)
            _shutterTitleText = CreateText(_shutterCardContentRect, "ShutterTitle", "Testify", _kazesawaRegularFont, 70, TextAnchor.MiddleCenter, Color.white);
            AddSoftShadow(_shutterTitleText);
            _shutterTitleText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            _shutterTitleText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _shutterTitleText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _shutterTitleText.rectTransform.anchoredPosition = new Vector2(0f, -148f);
            _shutterTitleText.rectTransform.sizeDelta = new Vector2(920f, 96f);

            // 3 dedicated right-aligned credit blocks matching exact 1280x960 reference vertical positions (-239px right edge)
            Color labelColor = new Color(0.92f, 0.93f, 0.96f, 0.88f);
            _shutterMusicLabelText = CreateRightAlignedShutterText(_shutterCardContentRect, "ShutterMusicLabel", "音乐", _cjkFallbackFont, 16, labelColor, new Vector2(-239f, 241f));
            _shutterMusicValueText = CreateRightAlignedShutterText(_shutterCardContentRect, "ShutterMusicValue", "", _kazesawaRegularFont, 24, Color.white, new Vector2(-239f, 216f));

            _shutterIllustLabelText = CreateRightAlignedShutterText(_shutterCardContentRect, "ShutterIllustLabel", "插画", _cjkFallbackFont, 16, labelColor, new Vector2(-239f, 164f));
            _shutterIllustValueText = CreateRightAlignedShutterText(_shutterCardContentRect, "ShutterIllustValue", "", _kazesawaRegularFont, 24, Color.white, new Vector2(-239f, 139f));

            _shutterChartLabelText = CreateRightAlignedShutterText(_shutterCardContentRect, "ShutterChartLabel", "谱面设计", _cjkFallbackFont, 15, labelColor, new Vector2(-239f, 2f));
            _shutterChartValueText = CreateRightAlignedShutterText(_shutterCardContentRect, "ShutterChartValue", "", _kazesawaRegularFont, 22, Color.white, new Vector2(-239f, -22f));

            _shutterRoot.SetActive(false);
        }

        private static Text CreateRightAlignedShutterText(Transform parent, string name, string content, Font font, int fontSize, Color color, Vector2 pos)
        {
            var txt = CreateText(parent, name, content, font, fontSize, TextAnchor.MiddleRight, color);
            AddSoftShadow(txt);
            txt.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            txt.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            txt.rectTransform.pivot = new Vector2(1f, 0.5f);
            txt.rectTransform.anchoredPosition = pos;
            txt.rectTransform.sizeDelta = new Vector2(460f, fontSize + 14f);
            return txt;
        }

        private static Font SelectFontForText(Font primary, string text, Font fallback)
        {
            if (primary == null) return fallback;
            if (string.IsNullOrEmpty(text)) return primary;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch > 0x007F && !primary.HasCharacter(ch))
                    return fallback ?? primary;
            }
            return primary;
        }

        private void BuildResultOverlay(Transform root)
        {
            var resRect = CreateRect(root, "ResultOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _resultRoot = resRect.gameObject;

            // 1. Authentic Arcaea crystal background (bg_select_light / bg_select_dark with aspect-fill)
            var bgHost = CreateRect(resRect, "ResultBgMask", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            bgHost.gameObject.AddComponent<RectMask2D>();
            var bgRect = CreateRect(bgHost, "ResultBg", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _resultBgImage = bgRect.gameObject.AddComponent<RawImage>();
            _resultBgImage.color = new Color(0.93f, 0.92f, 0.97f, 1f);
            _resultBgImage.raycastTarget = true;
            _resultBgFitter = bgRect.gameObject.AddComponent<AspectRatioFitter>();
            _resultBgFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            _resultBgFitter.aspectRatio = 16f / 9f;

            // 2. Top chrome bar ("Result" + subtle hairline border, matching vulcanus.mp4 03:03)
            var topBar = CreateRect(resRect, "ResultTopBar",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(0f, 48f));
            _resultTopBarImage = topBar.gameObject.AddComponent<Image>();
            _resultTopBarImage.color = new Color(0.96f, 0.96f, 0.99f, 0.86f);
            var topLine = CreateRect(topBar, "BottomLine", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 1.5f));
            topLine.gameObject.AddComponent<Image>().color = new Color(0.52f, 0.45f, 0.66f, 0.42f);

            _resultTopBarLabel = CreateText(topBar, "ResultWord", "Result", _kazesawaRegularFont, 22, TextAnchor.MiddleLeft, new Color(0.24f, 0.20f, 0.34f, 0.95f));
            _resultTopBarLabel.rectTransform.anchorMin = new Vector2(0f, 0f);
            _resultTopBarLabel.rectTransform.anchorMax = new Vector2(0.3f, 1f);
            _resultTopBarLabel.rectTransform.offsetMin = new Vector2(26f, 0f);
            _resultTopBarLabel.rectTransform.offsetMax = Vector2.zero;

            // 3. Upper-Center Dark-Plum Title Banner (full-width translucent band with luminous hairlines)
            var header = CreateRect(resRect, "ResultHeader",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -66f), new Vector2(0f, 94f));
            _resultHeaderBandImage = header.gameObject.AddComponent<Image>();
            _resultHeaderBandImage.color = new Color(0.20f, 0.17f, 0.29f, 0.86f);
            var hTopLine = CreateRect(header, "TopRule", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 1.5f));
            hTopLine.gameObject.AddComponent<Image>().color = new Color(0.88f, 0.84f, 0.98f, 0.42f);
            var hBotLine = CreateRect(header, "BotRule", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 1.5f));
            hBotLine.gameObject.AddComponent<Image>().color = new Color(0.88f, 0.84f, 0.98f, 0.42f);

            _resultTitleText = CreateText(header, "Title", "Vulcānus", _kazesawaRegularFont, 40, TextAnchor.MiddleCenter, Color.white);
            AddSoftShadow(_resultTitleText);
            _resultTitleText.rectTransform.anchorMin = _resultTitleText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _resultTitleText.rectTransform.anchoredPosition = new Vector2(0f, 15f);
            _resultTitleText.rectTransform.sizeDelta = new Vector2(960f, 52f);

            _resultArtistText = CreateText(header, "Artist", "Team Grimoire vs Aoi", _exoSemiBoldFont, 19, TextAnchor.MiddleCenter, new Color(0.86f, 0.88f, 0.96f, 0.94f));
            AddSoftShadow(_resultArtistText);
            _resultArtistText.rectTransform.anchorMin = _resultArtistText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _resultArtistText.rectTransform.anchoredPosition = new Vector2(0f, -24f);
            _resultArtistText.rectTransform.sizeDelta = new Vector2(960f, 32f);

            // 4. Centered Two-Column Result Body (responsive across 4:3 iPad and 16:9 / 19.5:9 displays)
            var body = CreateRect(resRect, "ResultBody",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -26f), new Vector2(1060f, 470f));

            // --- Left Column: Difficulty Diamond + MAX RECALL + Jacket + Vertical Recall Gauge ---
            var leftCol = CreateRect(body, "LeftColumn",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-296f, 0f), new Vector2(390f, 456f));

            // Difficulty Diamond Badge (top-left of jacket column, matching vulcanus.mp4)
            var diffDiaRect = CreateRect(leftCol, "DifficultyDiamond",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(44f, -38f), new Vector2(74f, 74f));
            _resultDiffDiamondImage = diffDiaRect.gameObject.AddComponent<Image>();
            _resultDiffDiamondImage.sprite = HexagonUiFactory.GetDifficultyDiamondSprite();
            _resultDiffDiamondImage.color = new Color(0.55f, 0.25f, 0.62f, 1f);
            _resultDiffRatingText = CreateText(diffDiaRect, "Rating", "10+", _exoSemiBoldFont, 24, TextAnchor.MiddleCenter, Color.white);
            AddSoftShadow(_resultDiffRatingText);
            StretchFull(_resultDiffRatingText.rectTransform);

            _resultDiffClassText = CreateText(leftCol, "DiffClass", "FUTURE", _exoSemiBoldFont, 16, TextAnchor.MiddleLeft, new Color(0.48f, 0.22f, 0.56f, 1f));
            _resultDiffClassText.rectTransform.anchorMin = _resultDiffClassText.rectTransform.anchorMax = new Vector2(0f, 1f);
            _resultDiffClassText.rectTransform.pivot = new Vector2(0f, 0.5f);
            _resultDiffClassText.rectTransform.anchoredPosition = new Vector2(90f, -24f);
            _resultDiffClassText.rectTransform.sizeDelta = new Vector2(200f, 24f);

            _resultMaxRecallLabel = CreateText(leftCol, "MaxRecallLabel", "MAX RECALL", _exoSemiBoldFont, 15, TextAnchor.MiddleLeft, new Color(0.36f, 0.32f, 0.46f, 0.92f));
            _resultMaxRecallLabel.rectTransform.anchorMin = _resultMaxRecallLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            _resultMaxRecallLabel.rectTransform.pivot = new Vector2(0f, 0.5f);
            _resultMaxRecallLabel.rectTransform.anchoredPosition = new Vector2(90f, -50f);
            _resultMaxRecallLabel.rectTransform.sizeDelta = new Vector2(126f, 26f);

            _resultMaxRecallText = CreateText(leftCol, "MaxRecallValue", "0", _exoSemiBoldFont, 22, TextAnchor.MiddleLeft, new Color(0.18f, 0.15f, 0.28f, 1f));
            _resultMaxRecallText.rectTransform.anchorMin = _resultMaxRecallText.rectTransform.anchorMax = new Vector2(0f, 1f);
            _resultMaxRecallText.rectTransform.pivot = new Vector2(0f, 0.5f);
            _resultMaxRecallText.rectTransform.anchoredPosition = new Vector2(208f, -50f);
            _resultMaxRecallText.rectTransform.sizeDelta = new Vector2(150f, 28f);

            // Soft Jacket Shadow + 324x324 Jacket + Subtle Inner Border
            var jShadow = CreateRect(leftCol, "ResultJacketShadow",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(2f, 24f), new Vector2(360f, 360f));
            _resultJacketShadowImage = jShadow.gameObject.AddComponent<RawImage>();
            _resultJacketShadowImage.color = new Color(1f, 1f, 1f, 0.52f);

            var jRect = CreateRect(leftCol, "ResultJacket",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(18f, 40f), new Vector2(328f, 328f));
            _resultJacketImage = jRect.gameObject.AddComponent<RawImage>();
            var jBorder = jRect.gameObject.AddComponent<Outline>();
            jBorder.effectColor = new Color(1f, 1f, 1f, 0.55f);
            jBorder.effectDistance = new Vector2(1.5f, -1.5f);

            // Vertical Recollection Gauge docked cleanly to the right edge of the jacket (matching vulcanus.mp4!)
            var hpDock = CreateRect(leftCol, "ResultHpGauge",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(348f, 40f), new Vector2(26f, 328f));
            hpDock.gameObject.AddComponent<Image>().color = new Color(0.12f, 0.10f, 0.20f, 0.78f);
            var hpFillRect = CreateRect(hpDock, "Fill", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0f), Vector2.zero, Vector2.zero);
            _resultHpFillImage = hpFillRect.gameObject.AddComponent<RawImage>();
            var hpGridRect = CreateRect(hpDock, "Grid", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _resultHpGridImage = hpGridRect.gameObject.AddComponent<RawImage>();
            var hpGradeRect = CreateRect(hpDock, "GradeOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _resultHpGradeImage = hpGradeRect.gameObject.AddComponent<RawImage>();

            var hpBadge = CreateRect(hpDock, "HpNumBadge", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0f), new Vector2(0f, 2f), new Vector2(34f, 20f));
            hpBadge.gameObject.AddComponent<Image>().color = new Color(0.22f, 0.18f, 0.34f, 0.90f);
            _resultHpValueText = CreateText(hpBadge, "Val", "100", _exoSemiBoldFont, 13, TextAnchor.MiddleCenter, Color.white);
            StretchFull(_resultHpValueText.rectTransform);

            // --- Right Column: Clear Art + Pointed-Right Frosted Score Card + Stacked Judgment Ribbons ---
            var rightCol = CreateRect(body, "RightColumn",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(204f, 0f), new Vector2(580f, 456f));

            // Clear status art banner (PURE MEMORY / FULL RECALL / TRACK COMPLETE)
            var clearArtRect = CreateRect(rightCol, "ResultClearArt",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(-24f, -4f), new Vector2(452f, 56f));
            _resultClearBannerImage = clearArtRect.gameObject.AddComponent<RawImage>();
            var clearArtFitter = clearArtRect.gameObject.AddComponent<AspectRatioFitter>();
            clearArtFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            clearArtFitter.aspectRatio = 837f / 103f;

            _resultClearTitleText = CreateText(rightCol, "ClearTitleFallback", "PURE MEMORY", _geosansLightFont, 44, TextAnchor.MiddleCenter, new Color(0.20f, 0.56f, 0.74f, 1f));
            _resultClearTitleText.rectTransform.anchorMin = _resultClearTitleText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _resultClearTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _resultClearTitleText.rectTransform.anchoredPosition = new Vector2(-24f, -4f);
            _resultClearTitleText.rectTransform.sizeDelta = new Vector2(500f, 56f);

            // Pointed-Right Frosted Glass Score Card (exact chevron geometry from vulcanus.mp4!)
            var cardRect = CreateRect(rightCol, "ScoreChevronCard",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -66f), new Vector2(548f, 248f));
            _resultScoreCardImage = cardRect.gameObject.AddComponent<Image>();
            _resultScoreCardImage.sprite = HexagonUiFactory.GetResultScoreCardSprite(false);
            _resultScoreCardImage.type = Image.Type.Simple;

            // Deep dark-plum score strip inside top of chevron card
            var scoreBar = CreateRect(cardRect, "ScoreBar",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(14f, -14f), new Vector2(468f, 62f));
            var scoreBarImg = scoreBar.gameObject.AddComponent<Image>();
            scoreBarImg.sprite = HexagonUiFactory.GetResultSubBarSprite();
            scoreBarImg.color = new Color(0.20f, 0.17f, 0.30f, 0.94f);
            _resultScoreText = CreateText(scoreBar, "Score", "10'000'000", _exoRegularFont, 46, TextAnchor.MiddleCenter, Color.white);
            AddSoftShadow(_resultScoreText);
            _resultScoreText.rectTransform.anchorMin = Vector2.zero;
            _resultScoreText.rectTransform.anchorMax = Vector2.one;
            _resultScoreText.rectTransform.offsetMin = new Vector2(0f, 0f);
            _resultScoreText.rectTransform.offsetMax = new Vector2(-24f, 0f);

            // Plum-magenta HIGH SCORE / accuracy sub-bar
            var subBar = CreateRect(cardRect, "HighScoreSubBar",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(14f, -82f), new Vector2(492f, 32f));
            var subBarImg = subBar.gameObject.AddComponent<Image>();
            subBarImg.sprite = HexagonUiFactory.GetResultSubBarSprite();
            subBarImg.color = new Color(0.36f, 0.24f, 0.44f, 0.90f);

            _resultSubBarLeftText = CreateText(subBar, "LeftLabel", "HIGH SCORE", _exoSemiBoldFont, 14, TextAnchor.MiddleLeft, new Color(0.95f, 0.92f, 1f, 0.95f));
            _resultSubBarLeftText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _resultSubBarLeftText.rectTransform.anchorMax = new Vector2(0.40f, 1f);
            _resultSubBarLeftText.rectTransform.offsetMin = new Vector2(18f, 0f);
            _resultSubBarLeftText.rectTransform.offsetMax = Vector2.zero;

            _resultSubBarRightText = CreateText(subBar, "RightLabel", "+10'000'000   ·   100.00%", _exoSemiBoldFont, 15, TextAnchor.MiddleRight, Color.white);
            _resultSubBarRightText.rectTransform.anchorMin = new Vector2(0.35f, 0f);
            _resultSubBarRightText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _resultSubBarRightText.rectTransform.offsetMin = Vector2.zero;
            _resultSubBarRightText.rectTransform.offsetMax = new Vector2(-36f, 0f);

            // Winged Grade Backing (img/grade/back.png) + Crisp Aspect-Locked Grade Graphic (EX+, EX, AA...)
            var diamondRect = CreateRect(cardRect, "GradeDiamond",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(-28f, 14f), new Vector2(236f, 118f));
            _resultGradeDiamondBg = diamondRect.gameObject.AddComponent<RawImage>();
            var gradeRect = CreateRect(diamondRect, "GradeImg",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(182f, 88f));
            _resultGradeImage = gradeRect.gameObject.AddComponent<RawImage>();
            var gradeFitter = gradeRect.gameObject.AddComponent<AspectRatioFitter>();
            gradeFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            gradeFitter.aspectRatio = 229f / 111f;

            // Stacked Chamfered Judgment Ribbons (PURE / FAR / LOST — exact vulcanus.mp4 palette & layout)
            CreateResultJudgmentRibbon(rightCol, "PureRibbon", new Vector2(-26f, -326f),
                new Color(0.59f, 0.44f, 0.74f, 0.90f), new Color(0.84f, 0.68f, 1f, 1f),
                "PURE", out _resultPureCountText, out _resultPureSubText);

            CreateResultJudgmentRibbon(rightCol, "FarRibbon", new Vector2(-26f, -364f),
                new Color(0.82f, 0.60f, 0.42f, 0.88f), new Color(1f, 0.86f, 0.64f, 1f),
                "FAR", out _resultFarCountText, out _resultFarSubText);

            CreateResultJudgmentRibbon(rightCol, "LostRibbon", new Vector2(-26f, -402f),
                new Color(0.76f, 0.45f, 0.53f, 0.88f), new Color(1f, 0.74f, 0.80f, 1f),
                "LOST", out _resultLostCountText, out _);

            // 5. Bottom Action Bar — Authentic Arcaea Chamfered Hexagonal Glass Buttons
            var bottomRule = CreateRect(resRect, "ResultBottomRule",
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 52f), new Vector2(0f, 1.5f));
            bottomRule.gameObject.AddComponent<Image>().color = new Color(0.55f, 0.48f, 0.70f, 0.34f);

            var backRect = CreateRect(resRect, "BackToLibraryBtn",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(32f, 22f), new Vector2(228f, 54f));
            var backImg = backRect.gameObject.AddComponent<Image>();
            backImg.sprite = HexagonUiFactory.GetSecondaryHexSprite();
            backImg.type = Image.Type.Simple;
            var backBtn = backRect.gameObject.AddComponent<Button>();
            backBtn.onClick.AddListener(() => ExitToLibraryRequested?.Invoke());
            var backTxt = CreateText(backRect, "Label", "返回选曲", _cjkFallbackFont, 20, TextAnchor.MiddleCenter, Color.white);
            AddSoftShadow(backTxt);
            StretchFull(backTxt.rectTransform);

            var retryRect = CreateRect(resRect, "RetryBtn",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-32f, 22f), new Vector2(228f, 54f));
            var retryImg = retryRect.gameObject.AddComponent<Image>();
            retryImg.sprite = HexagonUiFactory.GetPrimaryHexSprite();
            retryImg.type = Image.Type.Simple;
            var retryBtn = retryRect.gameObject.AddComponent<Button>();
            retryBtn.onClick.AddListener(() => ReplayRequested?.Invoke());
            var retryTxt = CreateText(retryRect, "Label", "重试", _cjkFallbackFont, 20, TextAnchor.MiddleCenter, Color.white);
            AddSoftShadow(retryTxt);
            StretchFull(retryTxt.rectTransform);

            _resultRoot.SetActive(false);
        }

        private void CreateResultJudgmentRibbon(
            Transform parent,
            string name,
            Vector2 anchoredTopCenterPos,
            Color ribbonTint,
            Color pipColor,
            string label,
            out Text countText,
            out Text subText)
        {
            var rect = CreateRect(parent, name,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                anchoredTopCenterPos, new Vector2(390f, 32f));
            var img = rect.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetResultRibbonSprite();
            img.color = ribbonTint;

            // Left diamond pip (matches PURE ♦ 1542 accent in vulcanus.mp4!)
            var pip = CreateRect(rect, "Pip",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(36f, 0f), new Vector2(11f, 11f));
            var pipImg = pip.gameObject.AddComponent<Image>();
            pipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            pipImg.color = pipColor;

            var lbl = CreateText(rect, "Label", label, _exoSemiBoldFont, 16, TextAnchor.MiddleLeft, Color.white);
            AddSoftShadow(lbl);
            lbl.rectTransform.anchorMin = new Vector2(0f, 0f);
            lbl.rectTransform.anchorMax = new Vector2(0.38f, 1f);
            lbl.rectTransform.offsetMin = new Vector2(52f, 0f);
            lbl.rectTransform.offsetMax = Vector2.zero;

            // Center-left separator pip
            var midPip = CreateRect(rect, "MidPip",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(138f, 0f), new Vector2(7f, 7f));
            var midPipImg = midPip.gameObject.AddComponent<Image>();
            midPipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            midPipImg.color = new Color(1f, 1f, 1f, 0.72f);

            countText = CreateText(rect, "Count", "0", _exoSemiBoldFont, 19, TextAnchor.MiddleLeft, Color.white);
            AddSoftShadow(countText);
            countText.rectTransform.anchorMin = new Vector2(0f, 0f);
            countText.rectTransform.anchorMax = new Vector2(0.66f, 1f);
            countText.rectTransform.offsetMin = new Vector2(156f, 0f);
            countText.rectTransform.offsetMax = Vector2.zero;

            subText = CreateText(rect, "Sub", "", _exoRegularFont, 14, TextAnchor.MiddleRight, new Color(0.96f, 0.94f, 1f, 0.92f));
            AddSoftShadow(subText);
            subText.rectTransform.anchorMin = new Vector2(0.55f, 0f);
            subText.rectTransform.anchorMax = new Vector2(1f, 1f);
            subText.rectTransform.offsetMin = Vector2.zero;
            subText.rectTransform.offsetMax = new Vector2(-34f, 0f);
        }

        private static void AddSoftShadow(Text text)
        {
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0.08f, 0.07f, 0.16f, 0.65f);
            shadow.effectDistance = new Vector2(1.2f, -1.2f);
        }

        private static RawImage CreateFullStretchRawImage(Transform parent, string name)
        {
            var rect = CreateRect(parent, name, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var img = rect.gameObject.AddComponent<RawImage>();
            img.raycastTarget = false;
            return img;
        }

        private static RectTransform CreateRect(
            Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = sizeDelta;
            return rect;
        }

        private static Text CreateText(
            Transform parent, string name, string content, Font font, int fontSize, TextAnchor alignment, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var txt = go.AddComponent<Text>();
            txt.text = content;
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = alignment;
            txt.color = color;
            txt.raycastTarget = false;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }

        private static void StretchFull(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static string FormatMs(double ms)
        {
            int clamped = Mathf.Max(0, Mathf.FloorToInt((float)(ms / 1000.0)));
            int mins = clamped / 60;
            int secs = clamped % 60;
            return $"{mins:D2}:{secs:D2}";
        }

        private static string FormatScoreWithApostrophes(int score)
        {
            string s = score.ToString("D8");
            return $"{s.Substring(0, 2)}'{s.Substring(2, 3)}'{s.Substring(5, 3)}";
        }
    }
}
