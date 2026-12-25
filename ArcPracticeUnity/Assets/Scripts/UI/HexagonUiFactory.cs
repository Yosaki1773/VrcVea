using UnityEngine;

namespace ArcPractice.UI
{
    /// <summary>
    /// Generates 2x-supersampled, retina-crisp anti-aliased Arcaea crystal geometry UI sprites:
    /// - Chamfered hexagonal glass buttons (Primary, Secondary, Practice Entry, Small Action)
    /// - 9-sliced chamfered glass panels, recessed input boxes, mini chips (default &amp; active),
    ///   and toggle chips (ON / OFF with luminous bevel)
    /// - Rotated diamond knobs (for sliders &amp; difficulty badges) and diamond divider pips
    /// - Pointed-right frosted Result score card &amp; slanted judgment ribbons (matching vulcanus.mp4)
    /// </summary>
    public static class HexagonUiFactory
    {
        private static Sprite _primaryHexSprite;
        private static Sprite _secondaryHexSprite;
        private static Sprite _accentHexSprite;
        private static Sprite _toggleOnSprite;
        private static Sprite _toggleOffSprite;
        private static Sprite _glassPanelSprite;
        private static Sprite _headerBarSprite;
        private static Sprite _miniChipSprite;
        private static Sprite _miniChipActiveSprite;
        private static Sprite _inputFieldSprite;
        private static Sprite _diamondKnobSprite;
        private static Sprite _diamondPipSprite;
        private static Sprite _diffDiamondSprite;
        private static Sprite _songSelectDiamondSprite;
        private static Sprite _translucentPanelBorderSprite;
        private static Sprite _translucentPanelFillSprite;
        private static Sprite _translucentHeaderBarSprite;
        private static Sprite _translucentPrimaryHexSprite;
        private static Sprite _translucentSecondaryHexSprite;
        private static Sprite _translucentChipSprite;
        private static Sprite _translucentChipActiveSprite;
        private static Sprite _translucentInputSprite;
        private static Sprite _translucentToggleOnSprite;
        private static Sprite _translucentToggleOffSprite;
        private static Sprite _checkboxOnSprite;
        private static Sprite _checkboxOffSprite;
        private static Sprite _resultScoreCardSprite;
        private static Sprite _resultScoreCardDarkSprite;
        private static Sprite _resultRibbonSprite;
        private static Sprite _resultSubBarSprite;

        // UnityEngine.Object uses overloaded == for destroyed native objects; C# ?? bypasses it
        // and can return destroyed Sprite handles after exiting Play Mode with Domain Reload disabled.
        private static bool IsValid(Sprite s) => s != null && s.texture != null;

        public static Sprite GetPrimaryHexSprite()
            => IsValid(_primaryHexSprite) ? _primaryHexSprite : (_primaryHexSprite = CreateChamferedHexSprite(
                width: 520, height: 128, bevel: 46f, strokeWidth: 5.2f, innerHighlight: 0.24f,
                fillTop: new Color(0.24f, 0.20f, 0.37f, 0.92f),
                fillBottom: new Color(0.36f, 0.29f, 0.52f, 0.94f),
                borderColor: new Color(1.00f, 1.00f, 1.00f, 0.98f)));

        public static Sprite GetSecondaryHexSprite()
            => IsValid(_secondaryHexSprite) ? _secondaryHexSprite : (_secondaryHexSprite = CreateChamferedHexSprite(
                width: 520, height: 128, bevel: 46f, strokeWidth: 3.4f, innerHighlight: 0.16f,
                fillTop: new Color(0.24f, 0.20f, 0.36f, 0.78f),
                fillBottom: new Color(0.37f, 0.30f, 0.50f, 0.84f),
                borderColor: new Color(0.86f, 0.82f, 0.96f, 0.78f)));

        public static Sprite GetPracticeHexSprite()
            => IsValid(_accentHexSprite) ? _accentHexSprite : (_accentHexSprite = CreateChamferedHexSprite(
                width: 392, height: 112, bevel: 40f, strokeWidth: 3.8f, innerHighlight: 0.22f,
                fillTop: new Color(0.27f, 0.22f, 0.43f, 0.86f),
                fillBottom: new Color(0.46f, 0.36f, 0.64f, 0.90f),
                borderColor: new Color(0.92f, 0.88f, 1.00f, 0.90f)));

        public static Sprite GetToggleOnSprite()
            => IsValid(_toggleOnSprite) ? _toggleOnSprite : (_toggleOnSprite = CreateChamferedHexSprite(
                width: 480, height: 88, bevel: 24f, strokeWidth: 3.2f, innerHighlight: 0.22f,
                fillTop: new Color(0.34f, 0.28f, 0.56f, 0.90f),
                fillBottom: new Color(0.50f, 0.40f, 0.72f, 0.92f),
                borderColor: new Color(0.84f, 0.88f, 1.00f, 0.94f)));

        public static Sprite GetToggleOffSprite()
            => IsValid(_toggleOffSprite) ? _toggleOffSprite : (_toggleOffSprite = CreateChamferedHexSprite(
                width: 480, height: 88, bevel: 24f, strokeWidth: 2.4f, innerHighlight: 0.08f,
                fillTop: new Color(0.14f, 0.12f, 0.23f, 0.78f),
                fillBottom: new Color(0.20f, 0.17f, 0.31f, 0.82f),
                borderColor: new Color(0.68f, 0.64f, 0.82f, 0.46f)));

        /// <summary>9-sliced 45-degree chamfered dark crystal glass panel for Practice Settings.</summary>
        public static Sprite GetGlassPanelSprite()
            => IsValid(_glassPanelSprite) ? _glassPanelSprite : (_glassPanelSprite = CreateChamferedRect9SliceSprite(
                size: 160, chamfer: 26f, strokeWidth: 2.6f, innerGlow: 0.14f,
                fillTop: new Color(0.13f, 0.11f, 0.23f, 0.92f),
                fillBottom: new Color(0.18f, 0.14f, 0.30f, 0.94f),
                borderColor: new Color(0.86f, 0.82f, 0.98f, 0.72f)));

        /// <summary>9-sliced chamfered top header strip (chamfered top-left &amp; top-right corners).</summary>
        public static Sprite GetHeaderBarSprite()
            => IsValid(_headerBarSprite) ? _headerBarSprite : (_headerBarSprite = CreateTopChamferedBarSprite(
                width: 256, height: 84, chamfer: 22f,
                fillTop: new Color(0.21f, 0.16f, 0.34f, 0.96f),
                fillBottom: new Color(0.15f, 0.12f, 0.26f, 0.96f),
                borderColor: new Color(0.86f, 0.80f, 0.98f, 0.58f)));

        /// <summary>9-sliced small chamfered glass button chip (default state).</summary>
        public static Sprite GetMiniChipSprite()
            => IsValid(_miniChipSprite) ? _miniChipSprite : (_miniChipSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 10f, strokeWidth: 2.0f, innerGlow: 0.12f,
                fillTop: new Color(0.23f, 0.19f, 0.37f, 0.88f),
                fillBottom: new Color(0.31f, 0.25f, 0.47f, 0.90f),
                borderColor: new Color(0.80f, 0.74f, 0.96f, 0.58f)));

        /// <summary>9-sliced highlighted small chamfered chip (active preset state).</summary>
        public static Sprite GetMiniChipActiveSprite()
            => IsValid(_miniChipActiveSprite) ? _miniChipActiveSprite : (_miniChipActiveSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 10f, strokeWidth: 2.6f, innerGlow: 0.24f,
                fillTop: new Color(0.42f, 0.33f, 0.68f, 0.96f),
                fillBottom: new Color(0.58f, 0.45f, 0.82f, 0.96f),
                borderColor: new Color(0.96f, 0.94f, 1.00f, 0.98f)));

        /// <summary>9-sliced recessed chamfered dark crystal input field.</summary>
        public static Sprite GetInputFieldSprite()
            => IsValid(_inputFieldSprite) ? _inputFieldSprite : (_inputFieldSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 9f, strokeWidth: 2.0f, innerGlow: 0.05f,
                fillTop: new Color(0.07f, 0.06f, 0.14f, 0.94f),
                fillBottom: new Color(0.11f, 0.09f, 0.19f, 0.94f),
                borderColor: new Color(0.76f, 0.70f, 0.94f, 0.62f)));

        /// <summary>Crisp 2x supersampled glowing Arcaea diamond knob for sliders.</summary>
        public static Sprite GetDiamondKnobSprite()
            => IsValid(_diamondKnobSprite) ? _diamondKnobSprite : (_diamondKnobSprite = CreateDiamondSprite(
                size: 64, strokeWidth: 4.0f, centerDotRadius: 6.5f,
                fillColor: new Color(0.30f, 0.24f, 0.48f, 0.98f),
                borderColor: new Color(0.98f, 0.97f, 1.00f, 1.00f),
                dotColor: new Color(0.68f, 0.93f, 1.00f, 1.00f)));

        /// <summary>Crisp solid white diamond pip (tintable via Image.color) for dividers &amp; status indicators.</summary>
        public static Sprite GetDiamondPipSprite()
            => IsValid(_diamondPipSprite) ? _diamondPipSprite : (_diamondPipSprite = CreateDiamondSprite(
                size: 32, strokeWidth: 0f, centerDotRadius: 0f,
                fillColor: Color.white,
                borderColor: Color.white,
                dotColor: Color.white));

        /// <summary>Crisp white-bordered tintable diamond badge for Result difficulty level (e.g. 10+, 12).</summary>
        public static Sprite GetDifficultyDiamondSprite()
            => IsValid(_diffDiamondSprite) ? _diffDiamondSprite : (_diffDiamondSprite = CreateDiamondSprite(
                size: 128, strokeWidth: 5.5f, centerDotRadius: 0f,
                fillColor: new Color(0.92f, 0.92f, 0.96f, 0.96f),
                borderColor: new Color(1.00f, 1.00f, 1.00f, 0.98f),
                dotColor: Color.clear));

        /// <summary>
        /// Faceted 2x-supersampled Arcaea Song-Select difficulty diamond (matches Image #14 top-left
        /// PAST / PRESENT / FUTURE / BEYOND / ETERNAL jewel badges; tintable via Image.color).
        /// </summary>
        public static Sprite GetSongSelectDiamondSprite()
            => IsValid(_songSelectDiamondSprite) ? _songSelectDiamondSprite : (_songSelectDiamondSprite = CreateFacetedDifficultyDiamondSprite(size: 160));

        /// <summary>Ultra-transparent 9-sliced 3D beveled crystal frame for Practice Panel &amp; Waveform Dock.</summary>
        public static Sprite GetTranslucentPanelBorderSprite()
            => IsValid(_translucentPanelBorderSprite) ? _translucentPanelBorderSprite : (_translucentPanelBorderSprite = Create3DBeveledGlassPanelBorderSprite(
                size: 192, chamfer: 24f, outerMargin: 7f, bevelWidth: 10f));

        /// <summary>Tintable 9-sliced chamfered glass backing fill (opacity driven independently of text/borders).</summary>
        public static Sprite GetTranslucentPanelFillSprite()
            => IsValid(_translucentPanelFillSprite) ? _translucentPanelFillSprite : (_translucentPanelFillSprite = CreateChamferedRect9SliceSprite(
                size: 160, chamfer: 24f, strokeWidth: 0f, innerGlow: 0f,
                fillTop: new Color(1f, 1f, 1f, 1f),
                fillBottom: new Color(0.94f, 0.92f, 1f, 1f),
                borderColor: new Color(1f, 1f, 1f, 0f)));

        /// <summary>Airy translucent top-chamfered header strip for Practice Panel.</summary>
        public static Sprite GetTranslucentHeaderBarSprite()
            => IsValid(_translucentHeaderBarSprite) ? _translucentHeaderBarSprite : (_translucentHeaderBarSprite = CreateTopChamferedBarSprite(
                width: 256, height: 84, chamfer: 22f,
                fillTop: new Color(0.22f, 0.16f, 0.38f, 0.34f),
                fillBottom: new Color(0.14f, 0.10f, 0.26f, 0.24f),
                borderColor: new Color(0.92f, 0.88f, 1.00f, 0.68f)));

        /// <summary>Airy translucent hexagonal primary action button (Image #15 bottom hex style).</summary>
        public static Sprite GetTranslucentPrimaryHexSprite()
            => IsValid(_translucentPrimaryHexSprite) ? _translucentPrimaryHexSprite : (_translucentPrimaryHexSprite = CreateChamferedHexSprite(
                width: 520, height: 128, bevel: 46f, strokeWidth: 4.4f, innerHighlight: 0.22f,
                fillTop: new Color(0.32f, 0.25f, 0.54f, 0.44f),
                fillBottom: new Color(0.46f, 0.36f, 0.68f, 0.52f),
                borderColor: new Color(1.00f, 1.00f, 1.00f, 0.96f)));

        /// <summary>Airy translucent hexagonal secondary button (Image #15 bottom hex style).</summary>
        public static Sprite GetTranslucentSecondaryHexSprite()
            => IsValid(_translucentSecondaryHexSprite) ? _translucentSecondaryHexSprite : (_translucentSecondaryHexSprite = CreateChamferedHexSprite(
                width: 520, height: 128, bevel: 46f, strokeWidth: 3.4f, innerHighlight: 0.14f,
                fillTop: new Color(0.20f, 0.16f, 0.34f, 0.28f),
                fillBottom: new Color(0.30f, 0.24f, 0.46f, 0.36f),
                borderColor: new Color(0.92f, 0.88f, 1.00f, 0.86f)));

        /// <summary>Airy translucent chamfered mini chip (default).</summary>
        public static Sprite GetTranslucentChipSprite()
            => IsValid(_translucentChipSprite) ? _translucentChipSprite : (_translucentChipSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 10f, strokeWidth: 2.0f, innerGlow: 0.10f,
                fillTop: new Color(0.20f, 0.16f, 0.36f, 0.28f),
                fillBottom: new Color(0.28f, 0.22f, 0.44f, 0.36f),
                borderColor: new Color(0.88f, 0.84f, 1.00f, 0.72f)));

        /// <summary>Airy translucent chamfered mini chip (active highlighted).</summary>
        public static Sprite GetTranslucentChipActiveSprite()
            => IsValid(_translucentChipActiveSprite) ? _translucentChipActiveSprite : (_translucentChipActiveSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 10f, strokeWidth: 2.6f, innerGlow: 0.22f,
                fillTop: new Color(0.44f, 0.34f, 0.72f, 0.58f),
                fillBottom: new Color(0.60f, 0.46f, 0.86f, 0.66f),
                borderColor: new Color(0.98f, 0.96f, 1.00f, 0.98f)));

        /// <summary>Airy translucent recessed input box for A/B timestamps.</summary>
        public static Sprite GetTranslucentInputSprite()
            => IsValid(_translucentInputSprite) ? _translucentInputSprite : (_translucentInputSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 9f, strokeWidth: 2.0f, innerGlow: 0.05f,
                fillTop: new Color(0.08f, 0.06f, 0.16f, 0.42f),
                fillBottom: new Color(0.12f, 0.10f, 0.22f, 0.46f),
                borderColor: new Color(0.86f, 0.82f, 1.00f, 0.76f)));

        /// <summary>Airy translucent toggle chip (ON state).</summary>
        public static Sprite GetTranslucentToggleOnSprite()
            => IsValid(_translucentToggleOnSprite) ? _translucentToggleOnSprite : (_translucentToggleOnSprite = CreateChamferedHexSprite(
                width: 480, height: 88, bevel: 24f, strokeWidth: 3.2f, innerHighlight: 0.18f,
                fillTop: new Color(0.36f, 0.28f, 0.62f, 0.44f),
                fillBottom: new Color(0.50f, 0.38f, 0.76f, 0.50f),
                borderColor: new Color(0.88f, 0.92f, 1.00f, 0.94f)));

        /// <summary>Airy translucent toggle chip (OFF state).</summary>
        public static Sprite GetTranslucentToggleOffSprite()
            => IsValid(_translucentToggleOffSprite) ? _translucentToggleOffSprite : (_translucentToggleOffSprite = CreateChamferedHexSprite(
                width: 480, height: 88, bevel: 24f, strokeWidth: 2.4f, innerHighlight: 0.08f,
                fillTop: new Color(0.14f, 0.11f, 0.26f, 0.24f),
                fillBottom: new Color(0.20f, 0.16f, 0.34f, 0.30f),
                borderColor: new Color(0.84f, 0.80f, 0.96f, 0.64f)));

        /// <summary>Crisp 2x-supersampled chamfered crystal checkbox (checked with SDF checkmark).</summary>
        public static Sprite GetCheckboxOnSprite()
            => IsValid(_checkboxOnSprite) ? _checkboxOnSprite : (_checkboxOnSprite = CreateCheckboxSprite(
                size: 64, chamfer: 10f, strokeWidth: 3.4f, isChecked: true,
                fillTop: new Color(0.32f, 0.46f, 0.82f, 0.84f),
                fillBottom: new Color(0.46f, 0.34f, 0.82f, 0.88f),
                borderColor: new Color(0.86f, 0.96f, 1.00f, 0.98f),
                checkColor: new Color(1.00f, 1.00f, 1.00f, 1.00f)));

        /// <summary>Crisp 2x-supersampled chamfered crystal checkbox (unchecked).</summary>
        public static Sprite GetCheckboxOffSprite()
            => IsValid(_checkboxOffSprite) ? _checkboxOffSprite : (_checkboxOffSprite = CreateCheckboxSprite(
                size: 64, chamfer: 10f, strokeWidth: 3.0f, isChecked: false,
                fillTop: new Color(0.10f, 0.08f, 0.20f, 0.48f),
                fillBottom: new Color(0.16f, 0.13f, 0.28f, 0.54f),
                borderColor: new Color(0.86f, 0.82f, 0.98f, 0.78f),
                checkColor: Color.clear));

        /// <summary>Pointed-right translucent frosted glass score card matching vulcanus.mp4 Result screen (Light side).</summary>
        public static Sprite GetResultScoreCardSprite(bool darkTheme = false)
        {
            if (darkTheme)
            {
                return IsValid(_resultScoreCardDarkSprite) ? _resultScoreCardDarkSprite : (_resultScoreCardDarkSprite = CreatePointedRightCardSprite(
                    width: 680, height: 340, tipDepth: 96f, strokeWidth: 4.5f,
                    fillTop: new Color(0.16f, 0.14f, 0.24f, 0.84f),
                    fillBottom: new Color(0.24f, 0.20f, 0.34f, 0.88f),
                    borderColor: new Color(0.76f, 0.68f, 0.90f, 0.88f),
                    innerRimColor: new Color(1f, 1f, 1f, 0.26f)));
            }

            return IsValid(_resultScoreCardSprite) ? _resultScoreCardSprite : (_resultScoreCardSprite = CreatePointedRightCardSprite(
                width: 680, height: 340, tipDepth: 96f, strokeWidth: 4.5f,
                fillTop: new Color(0.78f, 0.77f, 0.85f, 0.72f),
                fillBottom: new Color(0.91f, 0.90f, 0.96f, 0.80f),
                borderColor: new Color(0.42f, 0.36f, 0.54f, 0.88f),
                innerRimColor: new Color(1f, 1f, 1f, 0.65f)));
        }

        /// <summary>Tintable pointed-both-ends slanted pill ribbon for PURE / FAR / LOST rows on Result screen.</summary>
        public static Sprite GetResultRibbonSprite()
            => IsValid(_resultRibbonSprite) ? _resultRibbonSprite : (_resultRibbonSprite = CreateChamferedHexSprite(
                width: 480, height: 64, bevel: 26f, strokeWidth: 2.2f, innerHighlight: 0.20f,
                fillTop: new Color(1f, 1f, 1f, 0.88f),
                fillBottom: new Color(0.90f, 0.89f, 0.95f, 0.82f),
                borderColor: new Color(1f, 1f, 1f, 0.72f)));

        /// <summary>Pointed-right bar for HIGH SCORE / SCORE header inside Result card.</summary>
        public static Sprite GetResultSubBarSprite()
            => IsValid(_resultSubBarSprite) ? _resultSubBarSprite : (_resultSubBarSprite = CreatePointedRightCardSprite(
                width: 560, height: 76, tipDepth: 32f, strokeWidth: 2.0f,
                fillTop: new Color(1f, 1f, 1f, 0.94f),
                fillBottom: new Color(0.88f, 0.86f, 0.95f, 0.92f),
                borderColor: new Color(1f, 1f, 1f, 0.45f),
                innerRimColor: new Color(1f, 1f, 1f, 0.20f)));

        private static Sprite CreateChamferedHexSprite(
            int width,
            int height,
            float bevel,
            float strokeWidth,
            float innerHighlight,
            Color fillTop,
            Color fillBottom,
            Color borderColor)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[width * height];

            float halfW = width * 0.5f;
            float halfH = height * 0.5f;
            float inset = 2.0f;
            float outerHalfW = halfW - inset;
            float outerHalfH = halfH - inset;
            float clampedBevel = Mathf.Min(bevel, outerHalfW * 0.35f);
            float invLen = 1f / Mathf.Sqrt(clampedBevel * clampedBevel + outerHalfH * outerHalfH);

            for (int y = 0; y < height; y++)
            {
                float ny = (y + 0.5f) / height; // 0 bottom .. 1 top
                float py = Mathf.Abs((y + 0.5f) - halfH);
                Color fill = Color.Lerp(fillBottom, fillTop, ny);

                // Subtle crystal sheen across upper 45%
                float sheen = ny > 0.54f ? innerHighlight * Mathf.Clamp01((ny - 0.54f) / 0.46f) : 0f;
                fill.r = Mathf.Clamp01(fill.r + sheen);
                fill.g = Mathf.Clamp01(fill.g + sheen);
                fill.b = Mathf.Clamp01(fill.b + sheen);

                for (int x = 0; x < width; x++)
                {
                    float px = Mathf.Abs((x + 0.5f) - halfW);
                    float distTop = py - outerHalfH;
                    float distDiag = (outerHalfH * px + clampedBevel * py - outerHalfH * outerHalfW) * invLen;
                    float sd = Mathf.Max(distTop, distDiag);

                    float outerAlpha = Mathf.Clamp01(0.5f - sd);
                    if (outerAlpha <= 0.001f)
                    {
                        pixels[y * width + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float innerAlpha = Mathf.Clamp01(0.5f - (sd + strokeWidth));
                    Color finalCol;
                    if (innerAlpha <= 0.001f)
                    {
                        finalCol = new Color(borderColor.r, borderColor.g, borderColor.b, borderColor.a * outerAlpha);
                    }
                    else
                    {
                        // Subtle inner specular hairline just inside the border
                        float innerRim = Mathf.Clamp01(1f - Mathf.Abs(sd + strokeWidth + 2.2f) / 1.8f) * innerHighlight * 0.65f;
                        Color body = new Color(
                            Mathf.Clamp01(fill.r + innerRim),
                            Mathf.Clamp01(fill.g + innerRim),
                            Mathf.Clamp01(fill.b + innerRim),
                            fill.a);
                        float borderMix = 1f - innerAlpha;
                        finalCol = Color.Lerp(body, borderColor, borderMix * borderColor.a);
                        finalCol.a = Mathf.Lerp(body.a, Mathf.Max(body.a, borderColor.a), borderMix) * outerAlpha;
                    }

                    pixels[y * width + x] = finalCol;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite Create3DBeveledGlassPanelBorderSprite(
            int size,
            float chamfer,
            float outerMargin,
            float bevelWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];

            float half = size * 0.5f;
            float outer = half - outerMargin;
            float invSqrt2 = 0.70710678f;

            // Studio overhead top-left directional light for realistic 3D glass bevel facets
            Vector3 lightDir = new Vector3(-0.56f, 0.74f, 0.37f).normalized;
            // Slight down-right offset for the 3D cast drop shadow underneath the floating glass frame
            Vector2 shadowShift = new Vector2(2.4f, -3.2f);

            float EvalChamferSd(float fx, float fy)
            {
                float px = Mathf.Abs(fx - half);
                float py = Mathf.Abs(fy - half);
                float dBox = Mathf.Max(px - outer, py - outer);
                float dChamfer = (px + py - (2f * outer - chamfer)) * invSqrt2;
                return Mathf.Max(dBox, dChamfer);
            }

            for (int y = 0; y < size; y++)
            {
                float fy = y + 0.5f;
                for (int x = 0; x < size; x++)
                {
                    float fx = x + 0.5f;
                    float sd = EvalChamferSd(fx, fy);

                    // 1. Exterior region: soft 3D dark-violet cast drop shadow + outer rim AA
                    if (sd > 0.6f)
                    {
                        float sdShadow = EvalChamferSd(fx - shadowShift.x, fy - shadowShift.y);
                        float shadowFalloff = Mathf.Clamp01(1f - Mathf.Max(0f, sdShadow) / (outerMargin + 0.5f));
                        float shadowA = shadowFalloff * shadowFalloff * 0.44f;
                        pixels[y * size + x] = shadowA > 0.002f
                            ? (Color32)new Color(0.03f, 0.02f, 0.09f, shadowA)
                            : new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float outerAlpha = Mathf.Clamp01(0.5f - sd);
                    float d = -sd; // distance inward from outer silhouette

                    // Analytical central-difference outward normal for smooth 3D edge & chamfer lighting
                    float gx = EvalChamferSd(fx + 0.75f, fy) - EvalChamferSd(fx - 0.75f, fy);
                    float gy = EvalChamferSd(fx, fy + 0.75f) - EvalChamferSd(fx, fy - 0.75f);
                    Vector2 n2 = new Vector2(gx, gy);
                    float nLen = n2.magnitude;
                    if (nLen > 1e-4f) n2 /= nLen;
                    else n2 = Vector2.up;

                    Color col = new Color(0f, 0f, 0f, 0f);

                    if (d <= bevelWidth + 1.0f)
                    {
                        float tBevel = Mathf.Clamp01(d / bevelWidth);
                        // Double-bevel profile:
                        // [0.00..0.46] outer raised slope (+n2), [0.46..0.62] flat specular crest,
                        // [0.62..1.00] inner recessed glass lip (-n2)
                        Vector3 normal3D;
                        if (tBevel < 0.46f)
                        {
                            normal3D = new Vector3(n2.x * 0.84f, n2.y * 0.84f, 0.54f).normalized;
                        }
                        else if (tBevel < 0.62f)
                        {
                            normal3D = new Vector3(n2.x * 0.22f, n2.y * 0.22f, 0.975f).normalized;
                        }
                        else
                        {
                            normal3D = new Vector3(-n2.x * 0.78f, -n2.y * 0.78f, 0.62f).normalized;
                        }

                        float ndl = Mathf.Clamp01(Vector3.Dot(normal3D, lightDir) * 0.5f + 0.5f);
                        float spec = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(normal3D, lightDir)), 5.0f);

                        // Crystal violet-indigo shadow face -> luminous ice-lavender highlight face
                        Color shadowFace = new Color(0.16f, 0.13f, 0.30f, 0.82f);
                        Color midFace = new Color(0.48f, 0.44f, 0.72f, 0.74f);
                        Color brightFace = new Color(0.92f, 0.94f, 1.00f, 0.94f);

                        Color bevelCol = ndl < 0.5f
                            ? Color.Lerp(shadowFace, midFace, ndl * 2f)
                            : Color.Lerp(midFace, brightFace, (ndl - 0.5f) * 2f);

                        // Crisp outer rim hairline & bright center ridge crest highlight
                        float outerRimBoost = Mathf.Clamp01(1f - d / 1.8f) * (0.25f + 0.55f * ndl);
                        float ridgeBoost = Mathf.Clamp01(1f - Mathf.Abs(tBevel - 0.52f) / 0.14f) * (0.28f + 0.40f * ndl);
                        float innerLipLine = Mathf.Clamp01(1f - Mathf.Abs(tBevel - 0.90f) / 0.12f) * (0.18f + 0.36f * ndl);

                        float add = spec * 0.42f + outerRimBoost * 0.32f + ridgeBoost * 0.34f + innerLipLine * 0.24f;
                        bevelCol.r = Mathf.Clamp01(bevelCol.r + add * 0.92f);
                        bevelCol.g = Mathf.Clamp01(bevelCol.g + add * 0.96f);
                        bevelCol.b = Mathf.Clamp01(bevelCol.b + add);
                        bevelCol.a = Mathf.Clamp01(bevelCol.a + outerRimBoost * 0.14f + ridgeBoost * 0.16f);

                        // Smoothly fade the inner edge of the bevel into the clear glass interior
                        float innerEdgeMask = Mathf.Clamp01((bevelWidth + 0.6f - d) / 1.4f);
                        bevelCol.a *= innerEdgeMask;
                        col = bevelCol;
                    }

                    // Subtle inner depth ambient shadow (top-left inner wall) & soft glass bounce (bottom-right)
                    if (d > bevelWidth - 0.5f && d < bevelWidth + 10.0f)
                    {
                        float innerDist = Mathf.Max(0f, d - bevelWidth);
                        float fade = Mathf.Clamp01(1f - innerDist / 10.0f);
                        fade *= fade;
                        float innerNdl = Mathf.Clamp01(Vector3.Dot(new Vector3(-n2.x, -n2.y, 0.4f).normalized, lightDir) * 0.5f + 0.5f);
                        Color innerShade = innerNdl > 0.5f
                            ? new Color(0.84f, 0.90f, 1.00f, fade * 0.14f * (innerNdl - 0.5f) * 2f)
                            : new Color(0.05f, 0.03f, 0.14f, fade * 0.22f * (0.5f - innerNdl) * 2f);
                        if (col.a < 0.001f)
                        {
                            col = innerShade;
                        }
                        else if (innerShade.a > 0.001f)
                        {
                            float outA = col.a + innerShade.a * (1f - col.a);
                            col = new Color(
                                (col.r * col.a + innerShade.r * innerShade.a * (1f - col.a)) / Mathf.Max(0.001f, outA),
                                (col.g * col.a + innerShade.g * innerShade.a * (1f - col.a)) / Mathf.Max(0.001f, outA),
                                (col.b * col.a + innerShade.b * innerShade.a * (1f - col.a)) / Mathf.Max(0.001f, outA),
                                outA);
                        }
                    }

                    // Blend outer cast shadow behind semi-transparent outer AA edge
                    if (outerAlpha < 0.999f)
                    {
                        float sdShadow = EvalChamferSd(fx - shadowShift.x, fy - shadowShift.y);
                        float shadowFalloff = Mathf.Clamp01(1f - Mathf.Max(0f, sdShadow) / (outerMargin + 0.5f));
                        float shadowA = shadowFalloff * shadowFalloff * 0.44f * (1f - outerAlpha);
                        col.a *= outerAlpha;
                        float outA = col.a + shadowA * (1f - col.a);
                        if (outA > 0.001f)
                        {
                            col = new Color(
                                (col.r * col.a + 0.03f * shadowA * (1f - col.a)) / outA,
                                (col.g * col.a + 0.02f * shadowA * (1f - col.a)) / outA,
                                (col.b * col.a + 0.09f * shadowA * (1f - col.a)) / outA,
                                outA);
                        }
                    }

                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            float pad = Mathf.Ceil(outerMargin + chamfer + bevelWidth + 3f);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(pad, pad, pad, pad));
        }

        private static Sprite CreateChamferedRect9SliceSprite(
            int size,
            float chamfer,
            float strokeWidth,
            float innerGlow,
            Color fillTop,
            Color fillBottom,
            Color borderColor)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];

            float half = size * 0.5f;
            float outer = half - 1.5f;
            float invSqrt2 = 0.70710678f;

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                float py = Mathf.Abs((y + 0.5f) - half);
                Color fill = Color.Lerp(fillBottom, fillTop, ny);

                for (int x = 0; x < size; x++)
                {
                    float px = Mathf.Abs((x + 0.5f) - half);
                    float dBox = Mathf.Max(px - outer, py - outer);
                    float dChamfer = (px + py - (2f * outer - chamfer)) * invSqrt2;
                    float sd = Mathf.Max(dBox, dChamfer);

                    float outerAlpha = Mathf.Clamp01(0.5f - sd);
                    if (outerAlpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float innerAlpha = Mathf.Clamp01(0.5f - (sd + strokeWidth));
                    Color finalCol;
                    if (innerAlpha <= 0.001f)
                    {
                        finalCol = new Color(borderColor.r, borderColor.g, borderColor.b, borderColor.a * outerAlpha);
                    }
                    else
                    {
                        float rim = Mathf.Clamp01(1f - Mathf.Abs(sd + strokeWidth + 1.5f) / 1.6f) * innerGlow;
                        Color body = new Color(
                            Mathf.Clamp01(fill.r + rim),
                            Mathf.Clamp01(fill.g + rim),
                            Mathf.Clamp01(fill.b + rim),
                            fill.a);
                        float bMix = 1f - innerAlpha;
                        finalCol = Color.Lerp(body, borderColor, bMix * borderColor.a);
                        finalCol.a = Mathf.Lerp(body.a, Mathf.Max(body.a, borderColor.a), bMix) * outerAlpha;
                    }

                    pixels[y * size + x] = finalCol;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            float pad = Mathf.Ceil(chamfer + strokeWidth + 3f);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(pad, pad, pad, pad));
        }

        private static Sprite CreateTopChamferedBarSprite(
            int width,
            int height,
            float chamfer,
            Color fillTop,
            Color fillBottom,
            Color borderColor)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[width * height];
            float halfW = width * 0.5f;
            float outerW = halfW - 1.5f;
            float invSqrt2 = 0.70710678f;

            for (int y = 0; y < height; y++)
            {
                float ny = (y + 0.5f) / height;
                float distFromTop = (height - 1.5f) - (y + 0.5f);
                Color fill = Color.Lerp(fillBottom, fillTop, ny);

                // Subtle diagonal lattice sheen reminiscent of Arcaea dialog_v2/top.png
                for (int x = 0; x < width; x++)
                {
                    float px = Mathf.Abs((x + 0.5f) - halfW);
                    float dLeftRight = px - outerW;
                    float dTop = -distFromTop;
                    float dBot = -(y + 0.5f);
                    float dTopChamfer = (px - distFromTop - (outerW - chamfer)) * invSqrt2;
                    float sd = Mathf.Max(Mathf.Max(dLeftRight, dTop), Mathf.Max(dBot, dTopChamfer));

                    float alpha = Mathf.Clamp01(0.5f - sd);
                    if (alpha <= 0.001f)
                    {
                        pixels[y * width + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    bool isBottomAccent = y <= 2;
                    float grid = (((x + y) % 14 == 0) || ((x - y + 1024) % 14 == 0)) ? 0.025f : 0f;
                    Color body = new Color(
                        Mathf.Clamp01(fill.r + grid),
                        Mathf.Clamp01(fill.g + grid),
                        Mathf.Clamp01(fill.b + grid),
                        fill.a);

                    float borderMask = Mathf.Clamp01(1f - Mathf.Max(0f, -sd - 2.0f));
                    Color col = isBottomAccent
                        ? new Color(borderColor.r, borderColor.g, borderColor.b, 0.72f)
                        : Color.Lerp(body, borderColor, borderMask * 0.55f);
                    col.a *= alpha;
                    pixels[y * width + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            float pad = Mathf.Ceil(chamfer + 4f);
            return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(pad, 8f, pad, pad));
        }

        private static Sprite CreateDiamondSprite(
            int size,
            float strokeWidth,
            float centerDotRadius,
            Color fillColor,
            Color borderColor,
            Color dotColor)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            float half = size * 0.5f;
            float radius = half - 2.5f;
            float invSqrt2 = 0.70710678f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - half;
                float ny = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - half;
                    float sd = (Mathf.Abs(dx) + Mathf.Abs(dy) - radius) * invSqrt2;
                    float outerAlpha = Mathf.Clamp01(0.5f - sd);
                    if (outerAlpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    Color col;
                    if (strokeWidth > 0.01f)
                    {
                        float innerAlpha = Mathf.Clamp01(0.5f - (sd + strokeWidth));
                        float sheen = Mathf.Clamp01((ny - 0.45f) * 0.25f);
                        Color body = new Color(
                            Mathf.Clamp01(fillColor.r + sheen),
                            Mathf.Clamp01(fillColor.g + sheen),
                            Mathf.Clamp01(fillColor.b + sheen),
                            fillColor.a);
                        col = Color.Lerp(borderColor, body, innerAlpha);
                        col.a = Mathf.Lerp(borderColor.a, body.a, innerAlpha) * outerAlpha;
                    }
                    else
                    {
                        col = new Color(fillColor.r, fillColor.g, fillColor.b, fillColor.a * outerAlpha);
                    }

                    if (centerDotRadius > 0.01f && dotColor.a > 0.01f)
                    {
                        float dDot = (Mathf.Abs(dx) + Mathf.Abs(dy) - centerDotRadius) * invSqrt2;
                        float dotAlpha = Mathf.Clamp01(0.5f - dDot);
                        if (dotAlpha > 0.001f)
                            col = Color.Lerp(col, dotColor, dotAlpha);
                    }

                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreatePointedRightCardSprite(
            int width,
            int height,
            float tipDepth,
            float strokeWidth,
            Color fillTop,
            Color fillBottom,
            Color borderColor,
            Color innerRimColor)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[width * height];

            float halfH = height * 0.5f;
            float inset = 2.5f;
            float maxX = width - inset;
            float maxY = halfH - inset;
            float diagLen = Mathf.Sqrt(tipDepth * tipDepth + maxY * maxY);
            float invLen = 1f / Mathf.Max(1f, diagLen);

            for (int y = 0; y < height; y++)
            {
                float ny = (y + 0.5f) / height;
                float py = Mathf.Abs((y + 0.5f) - halfH);
                Color fill = Color.Lerp(fillBottom, fillTop, ny);

                for (int x = 0; x < width; x++)
                {
                    float fx = x + 0.5f;
                    float dLeft = inset - fx;
                    float dTopBot = py - maxY;
                    // Right pointed chevron: line from (maxX - tipDepth, maxY) to (maxX, 0)
                    // maxY * fx + tipDepth * py = maxY * maxX
                    float dRight = (maxY * fx + tipDepth * py - maxY * maxX) * invLen;
                    float sd = Mathf.Max(Mathf.Max(dLeft, dTopBot), dRight);

                    float outerAlpha = Mathf.Clamp01(0.5f - sd);
                    if (outerAlpha <= 0.001f)
                    {
                        pixels[y * width + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Diagonal crystalline micro-grid on card body
                    float lattice = (((x + y) % 18 == 0) || ((x - y + 2048) % 18 == 0)) ? 0.02f : 0f;
                    Color body = new Color(
                        Mathf.Clamp01(fill.r + lattice),
                        Mathf.Clamp01(fill.g + lattice),
                        Mathf.Clamp01(fill.b + lattice),
                        fill.a);

                    float innerAlpha = Mathf.Clamp01(0.5f - (sd + strokeWidth));
                    float rimBand = Mathf.Clamp01(1f - Mathf.Abs(sd + strokeWidth + 3.0f) / 2.2f);
                    body = Color.Lerp(body, innerRimColor, rimBand * innerRimColor.a);

                    Color col = Color.Lerp(borderColor, body, innerAlpha);
                    col.a = Mathf.Lerp(borderColor.a, body.a, innerAlpha) * outerAlpha;
                    pixels[y * width + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreateFacetedDifficultyDiamondSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            float half = size * 0.5f;
            float outerRadius = half - 4.0f;
            float invSqrt2 = 0.70710678f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - half;
                float ny = (y + 0.5f) / size; // 0 bottom .. 1 top
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - half;
                    float manhattan = Mathf.Abs(dx) + Mathf.Abs(dy);
                    float sd = (manhattan - outerRadius) * invSqrt2;

                    float outerAlpha = Mathf.Clamp01(0.5f - sd);
                    if (outerAlpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Outer crisp white diamond border (4.5px)
                    float innerAlpha = Mathf.Clamp01(0.5f - (sd + 4.5f));
                    // Subtle inner faceted diamond hairline at 11px inset
                    float innerLine = Mathf.Clamp01(1f - Mathf.Abs(sd + 11.5f) / 1.4f) * 0.42f;

                    // Faceted gem shading: brighter upper-left crystal plane + soft specular diagonal
                    float topFacet = ny > 0.5f ? Mathf.Lerp(0.94f, 1.00f, (ny - 0.5f) * 2f) : Mathf.Lerp(0.76f, 0.92f, ny * 2f);
                    float diagGloss = Mathf.Clamp01(1f - Mathf.Abs((dx - dy) / (size * 0.36f))) * 0.12f;
                    float shade = Mathf.Clamp01(topFacet + diagGloss + innerLine);

                    Color body = new Color(shade, shade, shade, 0.96f);
                    Color border = new Color(1f, 1f, 1f, 0.98f);
                    Color col = Color.Lerp(border, body, innerAlpha);
                    col.a = Mathf.Lerp(border.a, body.a, innerAlpha) * outerAlpha;
                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreateCheckboxSprite(
            int size,
            float chamfer,
            float strokeWidth,
            bool isChecked,
            Color fillTop,
            Color fillBottom,
            Color borderColor,
            Color checkColor)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];

            float half = size * 0.5f;
            float outer = half - 2.0f;
            float invSqrt2 = 0.70710678f;

            // Normalized checkmark segments (y=0 bottom .. y=1 top)
            Vector2 p0 = new Vector2(size * 0.25f, size * 0.48f);
            Vector2 p1 = new Vector2(size * 0.43f, size * 0.30f);
            Vector2 p2 = new Vector2(size * 0.76f, size * 0.68f);
            float checkHalfWidth = size * 0.068f;

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                float py = Mathf.Abs((y + 0.5f) - half);
                Color fill = Color.Lerp(fillBottom, fillTop, ny);

                for (int x = 0; x < size; x++)
                {
                    float fx = x + 0.5f;
                    float fy = y + 0.5f;
                    float px = Mathf.Abs(fx - half);
                    float dBox = Mathf.Max(px - outer, py - outer);
                    float dChamfer = (px + py - (2f * outer - chamfer)) * invSqrt2;
                    float sd = Mathf.Max(dBox, dChamfer);

                    float outerAlpha = Mathf.Clamp01(0.5f - sd);
                    if (outerAlpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float innerAlpha = Mathf.Clamp01(0.5f - (sd + strokeWidth));
                    Color col = Color.Lerp(borderColor, fill, innerAlpha);
                    col.a = Mathf.Lerp(borderColor.a, fill.a, innerAlpha) * outerAlpha;

                    if (isChecked && checkColor.a > 0.01f)
                    {
                        float d1 = DistToSegment(new Vector2(fx, fy), p0, p1);
                        float d2 = DistToSegment(new Vector2(fx, fy), p1, p2);
                        float dCheck = Mathf.Min(d1, d2) - checkHalfWidth;
                        float checkAlpha = Mathf.Clamp01(0.65f - dCheck) * checkColor.a;
                        if (checkAlpha > 0.001f)
                        {
                            col = Color.Lerp(col, checkColor, checkAlpha);
                            col.a = Mathf.Max(col.a, checkAlpha) * outerAlpha;
                        }
                    }

                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float denom = Vector2.Dot(ba, ba);
            float h = denom > 1e-6f ? Mathf.Clamp01(Vector2.Dot(pa, ba) / denom) : 0f;
            return (pa - ba * h).magnitude;
        }
    }
}
