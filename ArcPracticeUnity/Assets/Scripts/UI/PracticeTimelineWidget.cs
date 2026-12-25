using System;
using ArcPractice.Audio;
using ArcPractice.Chart;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ArcPractice.UI
{
    /// <summary>
    /// High-precision 1,536-bucket interactive waveform + note-density/6K A-B timeline widget
    /// styled in Arcaea's crystal-violet visual language:
    /// - True 1536x152 resolution (1:1 horizontal fidelity for all 1,536 waveform buckets)
    /// - Top 28% drag band grabs chamfered golden A or magenta-pink B handles (min span 1,000ms)
    /// - Lower 72% band scrubs the luminous white diamond playhead deterministically
    /// - Zero per-frame allocations when static
    /// </summary>
    public sealed class PracticeTimelineWidget : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private const int TexWidth = 1536;
        private const int TexHeight = 152;
        private const int PadX = 22;
        private const int TopBandY = 36;   // top ~24% A/B handle rail
        private const int BottomBarY = 24; // bottom strip for note density & 6K markers

        private RawImage _image;
        private Texture2D _texture;
        private Color32[] _pixels;

        private float[] _waveformPeaks;
        private ChartTimelineModel _chartTimeline;
        private double _durationMs = 60000.0;
        private double _cursorMs;
        private double _startMs;
        private double _endMs = 60000.0;
        private int _dragMode = -1; // -1 none, 0 cursor, 1 A handle, 2 B handle
        private float _glassOpacity = 0.22f;
        private bool _dirty = true;

        public event Action<double> PreviewSeekRequested;
        public event Action<double> PlayheadScrubbed;
        public event Action<bool, double> MarkerChanged;

        public bool IsDragging => _dragMode >= 0;

        public void SetGlassOpacity(float opacity01)
        {
            float clamped = Mathf.Clamp01(opacity01);
            if (Mathf.Abs(clamped - _glassOpacity) > 0.005f)
            {
                _glassOpacity = clamped;
                _dirty = true;
                RedrawIfNeeded();
            }
        }

        public void Initialize(RawImage targetImage)
        {
            _image = targetImage;
            _texture = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            _pixels = new Color32[TexWidth * TexHeight];
            _image.texture = _texture;
            _dirty = true;
            RedrawIfNeeded();
        }

        public void SetChartAndWaveform(double durationMs, ChartTimelineModel timelineData, float[] waveformPeaks)
        {
            _durationMs = Math.Max(PracticeTransport.MinSegmentSpanMs, durationMs);
            _chartTimeline = timelineData;
            _waveformPeaks = waveformPeaks;
            _startMs = Math.Max(0.0, Math.Min(_startMs, _durationMs - PracticeTransport.MinSegmentSpanMs));
            _endMs = Math.Max(_startMs + PracticeTransport.MinSegmentSpanMs, Math.Min(_endMs, _durationMs));
            _dirty = true;
            RedrawIfNeeded();
        }

        public void SetState(double cursorMs, double startMs, double endMs)
        {
            double c = Math.Max(0.0, Math.Min(_durationMs, cursorMs));
            double a = Math.Max(0.0, Math.Min(_durationMs - PracticeTransport.MinSegmentSpanMs, startMs));
            double b = Math.Max(a + PracticeTransport.MinSegmentSpanMs, Math.Min(_durationMs, endMs));
            if (Math.Abs(c - _cursorMs) > 5.0 || Math.Abs(a - _startMs) > 5.0 || Math.Abs(b - _endMs) > 5.0)
            {
                _cursorMs = c;
                _startMs = a;
                _endMs = b;
                _dirty = true;
                RedrawIfNeeded();
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!TryGetNormalizedPoint(eventData, out float normX, out float normYFromTop)) return;
            double clickedMs = normX * _durationMs;

            float ax = (float)(_startMs / _durationMs);
            float bx = (float)(_endMs / _durationMs);
            float hitRadius = 0.045f;

            if (normYFromTop <= 0.32f)
            {
                float dA = Mathf.Abs(normX - ax);
                float dB = Mathf.Abs(normX - bx);
                if (dA <= hitRadius && dA <= dB) _dragMode = 1;
                else if (dB <= hitRadius) _dragMode = 2;
                else _dragMode = 0;
            }
            else
            {
                _dragMode = 0;
            }

            ApplyDragAt(clickedMs);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_dragMode < 0) return;
            if (!TryGetNormalizedPoint(eventData, out float normX, out _)) return;
            ApplyDragAt(normX * _durationMs);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _dragMode = -1;
        }

        private void ApplyDragAt(double timeMs)
        {
            double clamped = Math.Max(0.0, Math.Min(_durationMs, timeMs));
            if (_dragMode == 1)
            {
                _startMs = Math.Max(0.0, Math.Min(clamped, _endMs - PracticeTransport.MinSegmentSpanMs));
                _cursorMs = _startMs;
                MarkerChanged?.Invoke(true, _startMs);
                PreviewSeekRequested?.Invoke(_cursorMs);
            }
            else if (_dragMode == 2)
            {
                _endMs = Math.Min(_durationMs, Math.Max(clamped, _startMs + PracticeTransport.MinSegmentSpanMs));
                _cursorMs = _endMs;
                MarkerChanged?.Invoke(false, _endMs);
                PreviewSeekRequested?.Invoke(_cursorMs);
            }
            else
            {
                _cursorMs = clamped;
                PlayheadScrubbed?.Invoke(_cursorMs);
                PreviewSeekRequested?.Invoke(_cursorMs);
            }

            _dirty = true;
            RedrawIfNeeded();
        }

        private bool TryGetNormalizedPoint(PointerEventData eventData, out float normX, out float normYFromTop)
        {
            normX = 0f;
            normYFromTop = 0.5f;
            var rect = _image != null ? _image.rectTransform : GetComponent<RectTransform>();
            if (rect == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return false;

            Rect r = rect.rect;
            float u = (local.x - r.xMin) / Mathf.Max(1f, r.width);
            float v = (local.y - r.yMin) / Mathf.Max(1f, r.height);

            float padFrac = (float)PadX / TexWidth;
            normX = Mathf.Clamp01((u - padFrac) / Mathf.Max(0.01f, 1f - 2f * padFrac));
            normYFromTop = Mathf.Clamp01(1f - v);
            return true;
        }

        private void RedrawIfNeeded()
        {
            if (!_dirty || _texture == null || _pixels == null) return;
            _dirty = false;

            byte bodyA = (byte)Mathf.RoundToInt(Mathf.Lerp(56f, 215f, _glassOpacity));
            byte topA = (byte)Mathf.RoundToInt(Mathf.Lerp(74f, 224f, _glassOpacity));
            byte botA = (byte)Mathf.RoundToInt(Mathf.Lerp(68f, 224f, _glassOpacity));

            Color32 bgDark = new Color32(15, 12, 27, bodyA);
            Color32 bgMid = new Color32(23, 18, 39, bodyA);
            Color32 topBandBot = new Color32(28, 22, 46, topA);
            Color32 topBandTop = new Color32(39, 30, 62, topA);
            Color32 bottomBg = new Color32(12, 10, 22, botA);
            Color32 abFill = new Color32(72, 168, 216, (byte)Mathf.RoundToInt(Mathf.Lerp(54f, 84f, _glassOpacity)));
            Color32 abEdgeGlow = new Color32(154, 224, 252, 200);
            Color32 gridLine = new Color32(180, 168, 224, 52);
            Color32 centerAxis = new Color32(198, 184, 240, 82);
            Color32 wavePlayedAura = new Color32(84, 202, 244, 215);
            Color32 wavePlayedCore = new Color32(174, 244, 255, 255);
            Color32 waveFutureAura = new Color32(168, 152, 214, 175);
            Color32 waveFutureCore = new Color32(216, 206, 248, 230);
            Color32 sixKeyTint = new Color32(226, 114, 228, 200);
            Color32 goldA = new Color32(248, 214, 122, 255);
            Color32 goldADark = new Color32(180, 140, 52, 255);
            Color32 pinkB = new Color32(226, 142, 252, 255);
            Color32 pinkBDark = new Color32(154, 76, 194, 255);
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 whiteGlow = new Color32(180, 232, 255, 118);
            Color32 outerBorder = new Color32(224, 212, 252, 198);
            Color32 railRule = new Color32(204, 190, 240, 105);

            int usableW = TexWidth - PadX * 2;
            int ax = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(_startMs / _durationMs) * usableW), 0, usableW);
            int bx = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(_endMs / _durationMs) * usableW), 0, usableW);
            int cx = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(_cursorMs / _durationMs) * usableW), 0, usableW);

            int topDividerY = TexHeight - TopBandY;
            int waveBottomY = BottomBarY;
            int waveTopY = topDividerY - 4;
            int waveMidY = (waveBottomY + waveTopY) / 2;
            int waveHalfH = Mathf.Max(12, (waveTopY - waveBottomY) / 2 - 4);

            // 1. Background gradient + top A/B rail + bottom density strip + A-B translucent glass band
            for (int y = 0; y < TexHeight; y++)
            {
                bool inTopBand = y >= topDividerY;
                bool inBottomBar = y < waveBottomY;
                bool inAbY = y >= waveBottomY && y < topDividerY;

                Color32 baseRow;
                if (inTopBand)
                {
                    float t = (float)(y - topDividerY) / Mathf.Max(1, TopBandY - 1);
                    baseRow = LerpColor32(topBandBot, topBandTop, t);
                }
                else if (inBottomBar)
                {
                    baseRow = bottomBg;
                }
                else
                {
                    float distMid = Mathf.Abs(y - waveMidY) / Mathf.Max(1f, (float)waveHalfH);
                    baseRow = LerpColor32(bgMid, bgDark, Mathf.Clamp01(distMid));
                }

                int row = y * TexWidth;
                for (int x = 0; x < TexWidth; x++)
                {
                    Color32 col = baseRow;
                    if (inAbY && x >= ax && x <= bx)
                    {
                        col = AlphaBlend(col, abFill);
                        if (y == topDividerY - 1 || y == waveBottomY)
                            col = AlphaBlend(col, abEdgeGlow);
                    }
                    if (y == topDividerY || y == waveBottomY - 1)
                        col = AlphaBlend(col, railRule);
                    if (y == 0 || y == 1 || y == TexHeight - 1 || y == TexHeight - 2 || x == 0 || x == 1 || x == TexWidth - 1 || x == TexWidth - 2)
                        col = outerBorder;
                    _pixels[row + x] = col;
                }
            }

            // 2. Subtle time gridlines every 15s (or 30s for charts > 3m) + horizontal center axis
            double gridStepMs = _durationMs > 180000.0 ? 30000.0 : 15000.0;
            for (double tMs = gridStepMs; tMs < _durationMs - 2000.0; tMs += gridStepMs)
            {
                int gx = PadX + Mathf.RoundToInt((float)(tMs / _durationMs) * usableW);
                BlendRect(gx, waveBottomY + 1, gx, topDividerY - 2, gridLine);
            }
            BlendRect(PadX, waveMidY, PadX + usableW, waveMidY, centerAxis);

            // 3. 6K intervals & smooth note-density heatmap strip along bottom bar
            if (_chartTimeline != null)
            {
                if (_chartTimeline.SixKeyIntervals != null)
                {
                    for (int i = 0; i < _chartTimeline.SixKeyIntervals.Count; i++)
                    {
                        var iv = _chartTimeline.SixKeyIntervals[i];
                        int x0 = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(iv.StartTimeMs / _durationMs) * usableW), 0, usableW);
                        int x1 = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(iv.EndTimeMs / _durationMs) * usableW), 0, usableW);
                        FillRect(x0, 2, x1, 6, sixKeyTint);
                    }
                }

                if (_chartTimeline.Buckets != null && _chartTimeline.Buckets.Count > 0)
                {
                    int nb = _chartTimeline.Buckets.Count;
                    float invMax = 1f / Mathf.Max(1, _chartTimeline.MaxBucketWeight);
                    for (int x = PadX; x <= PadX + usableW; x++)
                    {
                        float t = (float)(x - PadX) / Mathf.Max(1, usableW);
                        int bi = Mathf.Clamp(Mathf.FloorToInt(t * nb), 0, nb - 1);
                        float d = Mathf.Clamp01(_chartTimeline.Buckets[bi].TotalWeight * invMax);
                        int h = Mathf.RoundToInt(d * (BottomBarY - 8));
                        if (h > 0)
                        {
                            byte r = (byte)Mathf.Lerp(96f, 242f, d);
                            byte g = (byte)Mathf.Lerp(178f, 126f, d);
                            byte b = (byte)Mathf.Lerp(242f, 204f, d);
                            FillRect(x, 7, x, 7 + h, new Color32(r, g, b, 220));
                        }
                    }
                }
            }

            // 4. Dual-layer 1,536-bucket waveform (outer aura + luminous inner core)
            if (_waveformPeaks != null && _waveformPeaks.Length > 0)
            {
                int peaksLen = _waveformPeaks.Length;
                for (int px = 0; px <= usableW; px++)
                {
                    int b0 = Mathf.Clamp(Mathf.FloorToInt((float)px / (usableW + 1) * peaksLen), 0, peaksLen - 1);
                    int b1 = Mathf.Clamp(Mathf.FloorToInt((float)(px + 1) / (usableW + 1) * peaksLen), b0, peaksLen - 1);
                    float peak = 0f;
                    for (int b = b0; b <= b1; b++)
                        if (_waveformPeaks[b] > peak) peak = _waveformPeaks[b];

                    int amp = Mathf.Max(1, Mathf.RoundToInt(peak * waveHalfH));
                    int coreAmp = Mathf.Max(1, Mathf.RoundToInt(amp * 0.56f));
                    int x = PadX + px;
                    bool played = x <= cx;
                    FillRect(x, waveMidY - amp, x, waveMidY + amp, played ? wavePlayedAura : waveFutureAura);
                    FillRect(x, waveMidY - coreAmp, x, waveMidY + coreAmp, played ? wavePlayedCore : waveFutureCore);
                }
            }

            // 5. Golden chamfered A handle + vertical guide
            FillRect(ax - 1, BottomBarY, ax + 1, TexHeight - 3, goldA);
            DrawChamferedTag(ax, topDividerY + 3, 14, TopBandY - 7, goldA, goldADark);
            DrawMiniLetterA(ax - 4, topDividerY + 10, new Color32(22, 16, 36, 255));

            // 6. Magenta-violet chamfered B handle + vertical guide
            FillRect(bx - 1, BottomBarY, bx + 1, TexHeight - 3, pinkB);
            DrawChamferedTag(bx, topDividerY + 3, 14, TopBandY - 7, pinkB, pinkBDark);
            DrawMiniLetterB(bx - 4, topDividerY + 10, new Color32(22, 16, 36, 255));

            // 7. Luminous white diamond playhead + vertical aura
            BlendRect(cx - 4, 3, cx + 4, TexHeight - 4, whiteGlow);
            FillRect(cx - 1, 3, cx + 1, TexHeight - 4, white);
            for (int dy = -9; dy <= 9; dy++)
            {
                int hw = 9 - Mathf.Abs(dy);
                FillRect(cx - hw, waveMidY + dy, cx + hw, waveMidY + dy, white);
            }
            for (int dy = -4; dy <= 4; dy++)
            {
                int hw = 4 - Mathf.Abs(dy);
                FillRect(cx - hw, waveMidY + dy, cx + hw, waveMidY + dy, wavePlayedCore);
            }

            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }

        private void DrawChamferedTag(int cx, int y0, int halfW, int height, Color32 fill, Color32 border)
        {
            int y1 = y0 + height;
            int bevel = 5;
            for (int y = y0; y <= y1; y++)
            {
                if (y < 0 || y >= TexHeight) continue;
                int distEdge = Mathf.Min(y - y0, y1 - y);
                int shrink = distEdge < bevel ? (bevel - distEdge) : 0;
                int x0 = cx - (halfW - shrink);
                int x1 = cx + (halfW - shrink);
                for (int x = x0; x <= x1; x++)
                {
                    if (x < 0 || x >= TexWidth) continue;
                    bool isBorder = y == y0 || y == y1 || x == x0 || x == x1;
                    _pixels[y * TexWidth + x] = isBorder ? border : fill;
                }
            }
        }

        private void FillRect(int x0, int y0, int x1, int y1, Color32 col)
        {
            int cx0 = Mathf.Clamp(x0, 0, TexWidth - 1);
            int cx1 = Mathf.Clamp(x1, 0, TexWidth - 1);
            int cy0 = Mathf.Clamp(y0, 0, TexHeight - 1);
            int cy1 = Mathf.Clamp(y1, 0, TexHeight - 1);
            for (int y = cy0; y <= cy1; y++)
            {
                int row = y * TexWidth;
                for (int x = cx0; x <= cx1; x++)
                    _pixels[row + x] = col;
            }
        }

        private void BlendRect(int x0, int y0, int x1, int y1, Color32 col)
        {
            int cx0 = Mathf.Clamp(x0, 0, TexWidth - 1);
            int cx1 = Mathf.Clamp(x1, 0, TexWidth - 1);
            int cy0 = Mathf.Clamp(y0, 0, TexHeight - 1);
            int cy1 = Mathf.Clamp(y1, 0, TexHeight - 1);
            for (int y = cy0; y <= cy1; y++)
            {
                int row = y * TexWidth;
                for (int x = cx0; x <= cx1; x++)
                    _pixels[row + x] = AlphaBlend(_pixels[row + x], col);
            }
        }

        private void DrawMiniLetterA(int ox, int oy, Color32 col)
        {
            string[] rows =
            {
                "00011000",
                "00111100",
                "01100110",
                "11000011",
                "11000011",
                "11111111",
                "11111111",
                "11000011",
                "11000011",
                "11000011",
                "11000011"
            };
            DrawGlyph(ox, oy, rows, col);
        }

        private void DrawMiniLetterB(int ox, int oy, Color32 col)
        {
            string[] rows =
            {
                "11111100",
                "11111110",
                "11000011",
                "11000011",
                "11111110",
                "11111110",
                "11000011",
                "11000011",
                "11000011",
                "11111110",
                "11111100"
            };
            DrawGlyph(ox, oy, rows, col);
        }

        private void DrawGlyph(int ox, int oy, string[] topDownRows, Color32 col)
        {
            int h = topDownRows.Length;
            for (int r = 0; r < h; r++)
            {
                string line = topDownRows[r];
                int y = oy + (h - 1 - r);
                if (y < 0 || y >= TexHeight) continue;
                for (int c = 0; c < line.Length; c++)
                {
                    if (line[c] != '1') continue;
                    int x = ox + c;
                    if (x >= 0 && x < TexWidth) _pixels[y * TexWidth + x] = col;
                }
            }
        }

        private static Color32 LerpColor32(Color32 a, Color32 b, float t)
        {
            return new Color32(
                (byte)Mathf.Lerp(a.r, b.r, t),
                (byte)Mathf.Lerp(a.g, b.g, t),
                (byte)Mathf.Lerp(a.b, b.b, t),
                (byte)Mathf.Lerp(a.a, b.a, t));
        }

        private static Color32 AlphaBlend(Color32 dst, Color32 src)
        {
            float a = src.a / 255f;
            float inv = 1f - a;
            return new Color32(
                (byte)Mathf.Clamp(dst.r * inv + src.r * a, 0f, 255f),
                (byte)Mathf.Clamp(dst.g * inv + src.g * a, 0f, 255f),
                (byte)Mathf.Clamp(dst.b * inv + src.b * a, 0f, 255f),
                dst.a);
        }

        private void OnDestroy()
        {
            if (_texture != null)
            {
                Destroy(_texture);
                _texture = null;
            }
        }
    }
}
