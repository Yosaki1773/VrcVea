using System;
using ArcPractice.Audio;
using ArcPractice.Chart;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ArcPractice.UI
{
    /// <summary>
    /// Interactive 1,536-bucket waveform + note-density/6K A-B timeline widget matching Arcaea-practice-main
    /// PracticeTimeline.java:
    /// - Top 28% drag band grabs golden A handle or magenta-pink B handle (min span 1,000ms).
    /// - Lower 72% band drags the white preview scrubber across the entire chart.
    /// - Renders live into an efficient procedural Texture2D with zero per-frame allocations when static.
    /// </summary>
    public sealed class PracticeTimelineWidget : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private const int TexWidth = 1024;
        private const int TexHeight = 112;
        private const int PadX = 16;
        private const int TopBandY = 26;   // top 28% from top edge (in texture y-up: TexHeight - 26 .. TexHeight)
        private const int BottomBarY = 18; // bottom strip for note density & 6K markers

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
        private bool _dirty = true;

        public event Action<double> PreviewSeekRequested;
        public event Action<bool, double> MarkerChanged;

        public bool IsDragging => _dragMode >= 0;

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
            float hitRadius = 0.045f; // generous touch hit zone for A/B handles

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

            Color32 bg = new Color32(21, 16, 33, 215);
            Color32 topBandBg = new Color32(32, 24, 48, 225);
            Color32 abFill = new Color32(42, 134, 164, 90);
            Color32 wavePlayed = new Color32(115, 213, 236, 255);
            Color32 waveFuture = new Color32(138, 124, 162, 220);
            Color32 sixKeyTint = new Color32(198, 92, 196, 150);
            Color32 goldA = new Color32(246, 211, 124, 255);
            Color32 pinkB = new Color32(218, 141, 250, 255);
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 border = new Color32(175, 160, 210, 120);

            int usableW = TexWidth - PadX * 2;
            int ax = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(_startMs / _durationMs) * usableW), 0, usableW);
            int bx = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(_endMs / _durationMs) * usableW), 0, usableW);
            int cx = PadX + Mathf.Clamp(Mathf.RoundToInt((float)(_cursorMs / _durationMs) * usableW), 0, usableW);

            int topDividerY = TexHeight - TopBandY;
            int waveBottomY = BottomBarY;
            int waveTopY = topDividerY - 4;
            int waveMidY = (waveBottomY + waveTopY) / 2;
            int waveHalfH = Mathf.Max(8, (waveTopY - waveBottomY) / 2 - 2);

            // 1. Background + top A/B handle lane + A-B translucent cyan band
            for (int y = 0; y < TexHeight; y++)
            {
                bool inTopBand = y >= topDividerY;
                bool inAbY = y >= waveBottomY && y < topDividerY;
                int row = y * TexWidth;
                for (int x = 0; x < TexWidth; x++)
                {
                    Color32 col = inTopBand ? topBandBg : bg;
                    if (inAbY && x >= ax && x <= bx)
                        col = AlphaBlend(col, abFill);
                    if (y == 0 || y == TexHeight - 1 || x == 0 || x == TexWidth - 1)
                        col = border;
                    _pixels[row + x] = col;
                }
            }

            // 2. 6K intervals & note density strip along bottom bar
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
                        int h = Mathf.RoundToInt(d * (BottomBarY - 6));
                        if (h > 0)
                        {
                            byte r = (byte)Mathf.Lerp(95f, 238f, d);
                            byte g = (byte)Mathf.Lerp(170f, 118f, d);
                            byte b = (byte)Mathf.Lerp(235f, 185f, d);
                            FillRect(x, 6, x, 6 + h, new Color32(r, g, b, 210));
                        }
                    }
                }
            }

            // 3. 1,536-bucket real peak waveform (downsampled cleanly to usableW columns by max peak)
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
                    int x = PadX + px;
                    Color32 col = x <= cx ? wavePlayed : waveFuture;
                    FillRect(x, waveMidY - amp, x, waveMidY + amp, col);
                }
            }
            else
            {
                // Subtle center baseline while waveform is loading
                FillRect(PadX, waveMidY, PadX + usableW, waveMidY, waveFuture);
            }

            // 4. Golden A handle & vertical guide
            FillRect(ax - 1, BottomBarY, ax + 1, TexHeight - 2, goldA);
            FillRect(ax - 9, topDividerY + 3, ax + 9, TexHeight - 3, goldA);
            DrawMiniLetterA(ax - 3, topDividerY + 7, new Color32(24, 18, 36, 255));

            // 5. Magenta-pink B handle & vertical guide
            FillRect(bx - 1, BottomBarY, bx + 1, TexHeight - 2, pinkB);
            FillRect(bx - 9, topDividerY + 3, bx + 9, TexHeight - 3, pinkB);
            DrawMiniLetterB(bx - 3, topDividerY + 7, new Color32(24, 18, 36, 255));

            // 6. White scrubber cursor + center diamond
            FillRect(cx - 1, 2, cx + 1, TexHeight - 2, white);
            for (int dy = -6; dy <= 6; dy++)
            {
                int hw = 6 - Mathf.Abs(dy);
                FillRect(cx - hw, waveMidY + dy, cx + hw, waveMidY + dy, white);
            }

            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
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

        private void DrawMiniLetterA(int ox, int oy, Color32 col)
        {
            // 7x11 crisp pixel glyph 'A' (y-up)
            string[] rows =
            {
                "0011100",
                "0110110",
                "1100011",
                "1100011",
                "1111111",
                "1100011",
                "1100011",
                "1100011",
                "1100011"
            };
            DrawGlyph(ox, oy, rows, col);
        }

        private void DrawMiniLetterB(int ox, int oy, Color32 col)
        {
            string[] rows =
            {
                "1111100",
                "1100110",
                "1100011",
                "1111110",
                "1111110",
                "1100011",
                "1100011",
                "1100110",
                "1111100"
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
