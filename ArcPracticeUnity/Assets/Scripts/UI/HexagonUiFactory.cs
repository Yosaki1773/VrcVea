using UnityEngine;

namespace ArcPractice.UI
{
    /// <summary>
    /// Generates crisp anti-aliased Arcaea / ArcPrac chamfered hexagonal glass button sprites
    /// (matching the PAUSED overlay Return/Retry/Exit &amp; bottom-right Practice buttons).
    /// </summary>
    public static class HexagonUiFactory
    {
        private static Sprite _primaryHexSprite;
        private static Sprite _secondaryHexSprite;
        private static Sprite _accentHexSprite;
        private static Sprite _toggleOnSprite;
        private static Sprite _toggleOffSprite;

        public static Sprite GetPrimaryHexSprite()
            => _primaryHexSprite ?? (_primaryHexSprite = CreateChamferedHexSprite(
                width: 260, height: 64, bevel: 24f, strokeWidth: 3.4f,
                fillTop: new Color(0.24f, 0.21f, 0.36f, 0.88f),
                fillBottom: new Color(0.35f, 0.28f, 0.48f, 0.90f),
                borderColor: new Color(1.00f, 1.00f, 1.00f, 0.98f)));

        public static Sprite GetSecondaryHexSprite()
            => _secondaryHexSprite ?? (_secondaryHexSprite = CreateChamferedHexSprite(
                width: 260, height: 64, bevel: 24f, strokeWidth: 2.2f,
                fillTop: new Color(0.26f, 0.22f, 0.38f, 0.72f),
                fillBottom: new Color(0.39f, 0.32f, 0.52f, 0.78f),
                borderColor: new Color(0.84f, 0.80f, 0.94f, 0.72f)));

        public static Sprite GetPracticeHexSprite()
            => _accentHexSprite ?? (_accentHexSprite = CreateChamferedHexSprite(
                width: 196, height: 56, bevel: 20f, strokeWidth: 2.2f,
                fillTop: new Color(0.28f, 0.23f, 0.42f, 0.78f),
                fillBottom: new Color(0.45f, 0.36f, 0.60f, 0.84f),
                borderColor: new Color(0.88f, 0.84f, 0.98f, 0.82f)));

        public static Sprite GetToggleOnSprite()
            => _toggleOnSprite ?? (_toggleOnSprite = CreateChamferedHexSprite(
                width: 220, height: 44, bevel: 14f, strokeWidth: 2.0f,
                fillTop: new Color(0.38f, 0.31f, 0.60f, 0.88f),
                fillBottom: new Color(0.54f, 0.44f, 0.76f, 0.92f),
                borderColor: new Color(0.86f, 0.80f, 1.00f, 0.95f)));

        public static Sprite GetToggleOffSprite()
            => _toggleOffSprite ?? (_toggleOffSprite = CreateChamferedHexSprite(
                width: 220, height: 44, bevel: 14f, strokeWidth: 1.6f,
                fillTop: new Color(0.16f, 0.14f, 0.25f, 0.72f),
                fillBottom: new Color(0.22f, 0.18f, 0.32f, 0.76f),
                borderColor: new Color(0.68f, 0.64f, 0.80f, 0.50f)));

        private static Sprite CreateChamferedHexSprite(
            int width,
            int height,
            float bevel,
            float strokeWidth,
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
            float inset = 1.5f;
            float outerHalfW = halfW - inset;
            float outerHalfH = halfH - inset;
            float clampedBevel = Mathf.Min(bevel, outerHalfW * 0.35f);

            for (int y = 0; y < height; y++)
            {
                float py = Mathf.Abs((y + 0.5f) - halfH);
                float tGrad = 1f - (float)y / Mathf.Max(1, height - 1);
                Color fill = Color.Lerp(fillTop, fillBottom, tGrad);

                for (int x = 0; x < width; x++)
                {
                    float px = Mathf.Abs((x + 0.5f) - halfW);

                    // Signed distance to symmetric pointed hexagon:
                    // horizontal edges at |y| = outerHalfH, chamfered diagonal from (outerHalfW - bevel, outerHalfH) to (outerHalfW, 0)
                    float distTop = py - outerHalfH;
                    float dx = clampedBevel;
                    float dy = outerHalfH;
                    float invLen = 1f / Mathf.Sqrt(dx * dx + dy * dy);
                    float distDiag = ((px - (outerHalfW - clampedBevel)) * dy + py * dx) * invLen - (dy * dx * invLen);
                    // Exact line passing through (outerHalfW, 0) and (outerHalfW - bevel, outerHalfH):
                    // dy * px + dx * py = dy * outerHalfW
                    distDiag = (dy * px + dx * py - dy * outerHalfW) * invLen;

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
                        float borderMix = 1f - innerAlpha;
                        finalCol = Color.Lerp(fill, borderColor, borderMix * borderColor.a);
                        finalCol.a = Mathf.Lerp(fill.a, Mathf.Max(fill.a, borderColor.a), borderMix) * outerAlpha;
                    }

                    pixels[y * width + x] = finalCol;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
