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
        private static Sprite _resultScoreCardSprite;
        private static Sprite _resultScoreCardDarkSprite;
        private static Sprite _resultRibbonSprite;
        private static Sprite _resultSubBarSprite;

        public static Sprite GetPrimaryHexSprite()
            => _primaryHexSprite ?? (_primaryHexSprite = CreateChamferedHexSprite(
                width: 520, height: 128, bevel: 46f, strokeWidth: 5.2f, innerHighlight: 0.24f,
                fillTop: new Color(0.24f, 0.20f, 0.37f, 0.92f),
                fillBottom: new Color(0.36f, 0.29f, 0.52f, 0.94f),
                borderColor: new Color(1.00f, 1.00f, 1.00f, 0.98f)));

        public static Sprite GetSecondaryHexSprite()
            => _secondaryHexSprite ?? (_secondaryHexSprite = CreateChamferedHexSprite(
                width: 520, height: 128, bevel: 46f, strokeWidth: 3.4f, innerHighlight: 0.16f,
                fillTop: new Color(0.24f, 0.20f, 0.36f, 0.78f),
                fillBottom: new Color(0.37f, 0.30f, 0.50f, 0.84f),
                borderColor: new Color(0.86f, 0.82f, 0.96f, 0.78f)));

        public static Sprite GetPracticeHexSprite()
            => _accentHexSprite ?? (_accentHexSprite = CreateChamferedHexSprite(
                width: 392, height: 112, bevel: 40f, strokeWidth: 3.8f, innerHighlight: 0.22f,
                fillTop: new Color(0.27f, 0.22f, 0.43f, 0.86f),
                fillBottom: new Color(0.46f, 0.36f, 0.64f, 0.90f),
                borderColor: new Color(0.92f, 0.88f, 1.00f, 0.90f)));

        public static Sprite GetToggleOnSprite()
            => _toggleOnSprite ?? (_toggleOnSprite = CreateChamferedHexSprite(
                width: 480, height: 88, bevel: 24f, strokeWidth: 3.2f, innerHighlight: 0.22f,
                fillTop: new Color(0.34f, 0.28f, 0.56f, 0.90f),
                fillBottom: new Color(0.50f, 0.40f, 0.72f, 0.92f),
                borderColor: new Color(0.84f, 0.88f, 1.00f, 0.94f)));

        public static Sprite GetToggleOffSprite()
            => _toggleOffSprite ?? (_toggleOffSprite = CreateChamferedHexSprite(
                width: 480, height: 88, bevel: 24f, strokeWidth: 2.4f, innerHighlight: 0.08f,
                fillTop: new Color(0.14f, 0.12f, 0.23f, 0.78f),
                fillBottom: new Color(0.20f, 0.17f, 0.31f, 0.82f),
                borderColor: new Color(0.68f, 0.64f, 0.82f, 0.46f)));

        /// <summary>9-sliced 45-degree chamfered dark crystal glass panel for Practice Settings.</summary>
        public static Sprite GetGlassPanelSprite()
            => _glassPanelSprite ?? (_glassPanelSprite = CreateChamferedRect9SliceSprite(
                size: 160, chamfer: 26f, strokeWidth: 2.6f, innerGlow: 0.14f,
                fillTop: new Color(0.13f, 0.11f, 0.23f, 0.92f),
                fillBottom: new Color(0.18f, 0.14f, 0.30f, 0.94f),
                borderColor: new Color(0.86f, 0.82f, 0.98f, 0.72f)));

        /// <summary>9-sliced chamfered top header strip (chamfered top-left &amp; top-right corners).</summary>
        public static Sprite GetHeaderBarSprite()
            => _headerBarSprite ?? (_headerBarSprite = CreateTopChamferedBarSprite(
                width: 256, height: 84, chamfer: 22f,
                fillTop: new Color(0.21f, 0.16f, 0.34f, 0.96f),
                fillBottom: new Color(0.15f, 0.12f, 0.26f, 0.96f),
                borderColor: new Color(0.86f, 0.80f, 0.98f, 0.58f)));

        /// <summary>9-sliced small chamfered glass button chip (default state).</summary>
        public static Sprite GetMiniChipSprite()
            => _miniChipSprite ?? (_miniChipSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 10f, strokeWidth: 2.0f, innerGlow: 0.12f,
                fillTop: new Color(0.23f, 0.19f, 0.37f, 0.88f),
                fillBottom: new Color(0.31f, 0.25f, 0.47f, 0.90f),
                borderColor: new Color(0.80f, 0.74f, 0.96f, 0.58f)));

        /// <summary>9-sliced highlighted small chamfered chip (active preset state).</summary>
        public static Sprite GetMiniChipActiveSprite()
            => _miniChipActiveSprite ?? (_miniChipActiveSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 10f, strokeWidth: 2.6f, innerGlow: 0.24f,
                fillTop: new Color(0.42f, 0.33f, 0.68f, 0.96f),
                fillBottom: new Color(0.58f, 0.45f, 0.82f, 0.96f),
                borderColor: new Color(0.96f, 0.94f, 1.00f, 0.98f)));

        /// <summary>9-sliced recessed chamfered dark crystal input field.</summary>
        public static Sprite GetInputFieldSprite()
            => _inputFieldSprite ?? (_inputFieldSprite = CreateChamferedRect9SliceSprite(
                size: 72, chamfer: 9f, strokeWidth: 2.0f, innerGlow: 0.05f,
                fillTop: new Color(0.07f, 0.06f, 0.14f, 0.94f),
                fillBottom: new Color(0.11f, 0.09f, 0.19f, 0.94f),
                borderColor: new Color(0.76f, 0.70f, 0.94f, 0.62f)));

        /// <summary>Crisp 2x supersampled glowing Arcaea diamond knob for sliders.</summary>
        public static Sprite GetDiamondKnobSprite()
            => _diamondKnobSprite ?? (_diamondKnobSprite = CreateDiamondSprite(
                size: 64, strokeWidth: 4.0f, centerDotRadius: 6.5f,
                fillColor: new Color(0.30f, 0.24f, 0.48f, 0.98f),
                borderColor: new Color(0.98f, 0.97f, 1.00f, 1.00f),
                dotColor: new Color(0.68f, 0.93f, 1.00f, 1.00f)));

        /// <summary>Crisp solid white diamond pip (tintable via Image.color) for dividers &amp; status indicators.</summary>
        public static Sprite GetDiamondPipSprite()
            => _diamondPipSprite ?? (_diamondPipSprite = CreateDiamondSprite(
                size: 32, strokeWidth: 0f, centerDotRadius: 0f,
                fillColor: Color.white,
                borderColor: Color.white,
                dotColor: Color.white));

        /// <summary>Crisp white-bordered tintable diamond badge for Result difficulty level (e.g. 10+, 12).</summary>
        public static Sprite GetDifficultyDiamondSprite()
            => _diffDiamondSprite ?? (_diffDiamondSprite = CreateDiamondSprite(
                size: 128, strokeWidth: 5.5f, centerDotRadius: 0f,
                fillColor: new Color(0.92f, 0.92f, 0.96f, 0.96f),
                borderColor: new Color(1.00f, 1.00f, 1.00f, 0.98f),
                dotColor: Color.clear));

        /// <summary>Pointed-right translucent frosted glass score card matching vulcanus.mp4 Result screen (Light side).</summary>
        public static Sprite GetResultScoreCardSprite(bool darkTheme = false)
        {
            if (darkTheme)
            {
                return _resultScoreCardDarkSprite ?? (_resultScoreCardDarkSprite = CreatePointedRightCardSprite(
                    width: 680, height: 340, tipDepth: 96f, strokeWidth: 4.5f,
                    fillTop: new Color(0.16f, 0.14f, 0.24f, 0.84f),
                    fillBottom: new Color(0.24f, 0.20f, 0.34f, 0.88f),
                    borderColor: new Color(0.76f, 0.68f, 0.90f, 0.88f),
                    innerRimColor: new Color(1f, 1f, 1f, 0.26f)));
            }

            return _resultScoreCardSprite ?? (_resultScoreCardSprite = CreatePointedRightCardSprite(
                width: 680, height: 340, tipDepth: 96f, strokeWidth: 4.5f,
                fillTop: new Color(0.78f, 0.77f, 0.85f, 0.72f),
                fillBottom: new Color(0.91f, 0.90f, 0.96f, 0.80f),
                borderColor: new Color(0.42f, 0.36f, 0.54f, 0.88f),
                innerRimColor: new Color(1f, 1f, 1f, 0.65f)));
        }

        /// <summary>Tintable pointed-both-ends slanted pill ribbon for PURE / FAR / LOST rows on Result screen.</summary>
        public static Sprite GetResultRibbonSprite()
            => _resultRibbonSprite ?? (_resultRibbonSprite = CreateChamferedHexSprite(
                width: 480, height: 64, bevel: 26f, strokeWidth: 2.2f, innerHighlight: 0.20f,
                fillTop: new Color(1f, 1f, 1f, 0.88f),
                fillBottom: new Color(0.90f, 0.89f, 0.95f, 0.82f),
                borderColor: new Color(1f, 1f, 1f, 0.72f)));

        /// <summary>Pointed-right bar for HIGH SCORE / SCORE header inside Result card.</summary>
        public static Sprite GetResultSubBarSprite()
            => _resultSubBarSprite ?? (_resultSubBarSprite = CreatePointedRightCardSprite(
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
    }
}
