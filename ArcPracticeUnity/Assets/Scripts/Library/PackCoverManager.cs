using System;
using System.IO;
using UnityEngine;

namespace ArcPractice.Library
{
    /// <summary>
    /// Manages 403x717 vertical pack cover PNGs:
    /// - Generates clean Arcaea-style gradient + diamond-filigree default covers on demand.
    /// - Imports custom PNG/JPG covers with JPEG EXIF orientation correction (tags 1..8)
    ///   and exact Aspect-Fill center cropping to 403x717 via PackCoverMath.
    /// </summary>
    public sealed class PackCoverManager
    {
        public const int CoverWidth = AspectFillCropRect.DefaultPackCoverWidth;   // 403
        public const int CoverHeight = AspectFillCropRect.DefaultPackCoverHeight; // 717

        public readonly string PackCoverDirectory;

        public PackCoverManager(string packCoversDirectory)
        {
            PackCoverDirectory = packCoversDirectory;
            Directory.CreateDirectory(PackCoverDirectory);
        }

        public string ResolveCoverPath(PackEntry pack)
        {
            if (pack == null || string.IsNullOrEmpty(pack.Id)) return null;
            string safeId = SanitizeId(pack.Id);

            if (!string.IsNullOrEmpty(pack.CustomCoverFileName)
                && !pack.CustomCoverFileName.Contains("..")
                && !pack.CustomCoverFileName.Contains("/")
                && !pack.CustomCoverFileName.Contains("\\"))
            {
                string pCustom = Path.Combine(PackCoverDirectory, pack.CustomCoverFileName);
                if (File.Exists(pCustom)) return pCustom;
                string p1080 = Path.Combine(PackCoverDirectory, "1080_" + pack.CustomCoverFileName);
                if (File.Exists(p1080)) return p1080;
            }

            string def1080 = Path.Combine(PackCoverDirectory, $"1080_select_{safeId}.png");
            if (File.Exists(def1080)) return def1080;
            string defStd = Path.Combine(PackCoverDirectory, $"select_{safeId}.png");
            if (File.Exists(defStd)) return defStd;

            return EnsureDefaultCover(pack.Id, pack.DisplayName);
        }

        public string EnsureDefaultCover(string packId, string displayName)
        {
            string safeId = SanitizeId(packId);
            string p1080 = Path.Combine(PackCoverDirectory, $"1080_select_{safeId}.png");
            string pStd = Path.Combine(PackCoverDirectory, $"select_{safeId}.png");
            if (File.Exists(p1080)) return p1080;

            var tex = GenerateDefaultVerticalCoverTexture(safeId);
            try
            {
                byte[] png = tex.EncodeToPNG();
                WriteBytesAtomic(p1080, png);
                WriteBytesAtomic(pStd, png);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
            return p1080;
        }

        /// <summary>
        /// Reads custom cover image bytes, corrects JPEG EXIF orientation (1..8), performs Aspect-Fill
        /// center crop to 403x717, writes 1080_select_&lt;id&gt;_&lt;ts&gt;.png + aliases, and returns the filename.
        /// </summary>
        public string ImportCustomCover(string packId, byte[] rawImageBytes)
        {
            if (rawImageBytes == null || rawImageBytes.Length < 16)
                throw new ArgumentException("Invalid image bytes.", nameof(rawImageBytes));

            int exifOrientation = ReadJpegExifOrientation(rawImageBytes);

            var srcTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!srcTex.LoadImage(rawImageBytes, markNonReadable: false))
                    throw new InvalidDataException("Failed to decode cover image.");

                Texture2D oriented = ApplyExifOrientation(srcTex, exifOrientation);
                try
                {
                    Texture2D cropped = CropAspectFillToCover(oriented, CoverWidth, CoverHeight);
                    try
                    {
                        byte[] png = cropped.EncodeToPNG();
                        string safeId = SanitizeId(packId);
                        string fileName = $"select_{safeId}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():x}.png";
                        WriteBytesAtomic(Path.Combine(PackCoverDirectory, "1080_" + fileName), png);
                        WriteBytesAtomic(Path.Combine(PackCoverDirectory, fileName), png);
                        WriteBytesAtomic(Path.Combine(PackCoverDirectory, $"1080_select_{safeId}.png"), png);
                        WriteBytesAtomic(Path.Combine(PackCoverDirectory, $"select_{safeId}.png"), png);
                        return fileName;
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(cropped);
                    }
                }
                finally
                {
                    if (oriented != srcTex) UnityEngine.Object.DestroyImmediate(oriented);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(srcTex);
            }
        }

        public static Texture2D GenerateDefaultVerticalCoverTexture(string seedKey)
        {
            int hash = 17;
            if (!string.IsNullOrEmpty(seedKey))
            {
                for (int i = 0; i < seedKey.Length; i++)
                    hash = hash * 31 + seedKey[i];
            }
            float hue = Mathf.Abs(hash % 360) / 360f;
            Color topCol = Color.HSVToRGB(hue, 0.42f, 0.34f);
            Color midCol = Color.HSVToRGB((hue + 0.08f) % 1f, 0.36f, 0.56f);
            Color botCol = Color.HSVToRGB((hue + 0.16f) % 1f, 0.48f, 0.22f);
            Color accent = Color.HSVToRGB((hue + 0.04f) % 1f, 0.22f, 0.94f);

            var tex = new Texture2D(CoverWidth, CoverHeight, TextureFormat.RGBA32, false);
            var pixels = new Color32[CoverWidth * CoverHeight];
            float cx = CoverWidth * 0.5f;
            float cy = CoverHeight * 0.54f;

            for (int y = 0; y < CoverHeight; y++)
            {
                float ny = (float)y / (CoverHeight - 1);
                Color grad = ny < 0.5f
                    ? Color.Lerp(botCol, midCol, ny * 2f)
                    : Color.Lerp(midCol, topCol, (ny - 0.5f) * 2f);

                for (int x = 0; x < CoverWidth; x++)
                {
                    Color c = grad;
                    // Layered Arcaea-style diamond filigree
                    float d1 = Mathf.Abs(x - cx) + Mathf.Abs(y - cy);
                    if (Mathf.Abs(d1 - 120f) < 2.2f || Mathf.Abs(d1 - 148f) < 1.4f)
                        c = Color.Lerp(c, accent, 0.65f);
                    else if (d1 < 118f)
                        c = Color.Lerp(c, accent, 0.10f * (1f - d1 / 118f));

                    // Crisp outer bevel border
                    if (x < 4 || x >= CoverWidth - 4 || y < 4 || y >= CoverHeight - 4)
                        c = Color.Lerp(c, Color.white, 0.45f);

                    c.a = 1f;
                    pixels[y * CoverWidth + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        public static Texture2D CropAspectFillToCover(Texture2D source, int targetW, int targetH)
        {
            var crop = AspectFillCropRect.Compute(source.width, source.height, targetW, targetH);
            Color[] srcPixels = source.GetPixels();
            int sw = source.width;
            int sh = source.height;
            double invScale = crop.ScaleFactor > 1e-6 ? 1.0 / crop.ScaleFactor : 1.0;

            var dst = new Texture2D(targetW, targetH, TextureFormat.RGBA32, false);
            var dstPixels = new Color[targetW * targetH];

            for (int dy = 0; dy < targetH; dy++)
            {
                // Texture2D.GetPixels is bottom-up; map dy (bottom-up) to top-down target Y
                double targetYTopDown = (targetH - 1 - dy) + 0.5;
                double srcYTopDown = (targetYTopDown - crop.DrawOriginY) * invScale;
                float sy = Mathf.Clamp((float)((sh - 1.0) - srcYTopDown), 0f, sh - 1f);
                int y0 = Mathf.FloorToInt(sy);
                int y1 = Mathf.Min(sh - 1, y0 + 1);
                float fy = sy - y0;

                for (int dx = 0; dx < targetW; dx++)
                {
                    double srcX = ((dx + 0.5) - crop.DrawOriginX) * invScale;
                    float sx = Mathf.Clamp((float)srcX, 0f, sw - 1f);
                    int x0 = Mathf.FloorToInt(sx);
                    int x1 = Mathf.Min(sw - 1, x0 + 1);
                    float fx = sx - x0;

                    Color c00 = srcPixels[y0 * sw + x0];
                    Color c10 = srcPixels[y0 * sw + x1];
                    Color c01 = srcPixels[y1 * sw + x0];
                    Color c11 = srcPixels[y1 * sw + x1];
                    Color top = Color.Lerp(c00, c10, fx);
                    Color bot = Color.Lerp(c01, c11, fx);
                    dstPixels[dy * targetW + dx] = Color.Lerp(top, bot, fy);
                }
            }

            dst.SetPixels(dstPixels);
            dst.Apply(false, false);
            return dst;
        }

        /// <summary>
        /// Parses JPEG APP1 EXIF Orientation tag (0x0112). Returns 1 (normal) for PNG or absent EXIF.
        /// </summary>
        public static int ReadJpegExifOrientation(byte[] data)
        {
            if (data == null || data.Length < 12 || data[0] != 0xFF || data[1] != 0xD8)
                return 1;

            int pos = 2;
            while (pos + 4 < data.Length)
            {
                if (data[pos] != 0xFF) break;
                byte marker = data[pos + 1];
                if (marker == 0xD9 || marker == 0xDA) break;
                int segLen = (data[pos + 2] << 8) | data[pos + 3];
                if (segLen < 2 || pos + 2 + segLen > data.Length) break;

                if (marker == 0xE1 && segLen >= 16)
                {
                    int exifStart = pos + 4;
                    if (data[exifStart] == 'E' && data[exifStart + 1] == 'x'
                        && data[exifStart + 2] == 'i' && data[exifStart + 3] == 'f'
                        && data[exifStart + 4] == 0 && data[exifStart + 5] == 0)
                    {
                        int tiff = exifStart + 6;
                        if (tiff + 8 > data.Length) return 1;
                        bool littleEndian = data[tiff] == 'I' && data[tiff + 1] == 'I';
                        uint ifdOffset = ReadU32(data, tiff + 4, littleEndian);
                        int ifd = tiff + (int)ifdOffset;
                        if (ifd < tiff || ifd + 2 > data.Length) return 1;
                        int entries = ReadU16(data, ifd, littleEndian);
                        for (int i = 0; i < entries; i++)
                        {
                            int entry = ifd + 2 + i * 12;
                            if (entry + 12 > data.Length) break;
                            int tag = ReadU16(data, entry, littleEndian);
                            if (tag == 0x0112)
                            {
                                int orient = ReadU16(data, entry + 8, littleEndian);
                                return orient >= 1 && orient <= 8 ? orient : 1;
                            }
                        }
                    }
                }
                pos += 2 + segLen;
            }
            return 1;
        }

        private static Texture2D ApplyExifOrientation(Texture2D src, int orientation)
        {
            if (orientation <= 1 || orientation > 8) return src;
            int w = src.width;
            int h = src.height;
            Color32[] srcPx = src.GetPixels32();

            bool swapDims = orientation >= 5;
            int dw = swapDims ? h : w;
            int dh = swapDims ? w : h;
            var dstPx = new Color32[dw * dh];

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int tx, ty;
                    switch (orientation)
                    {
                        case 2: tx = w - 1 - x; ty = y; break;
                        case 3: tx = w - 1 - x; ty = h - 1 - y; break;
                        case 4: tx = x; ty = h - 1 - y; break;
                        case 5: tx = h - 1 - y; ty = w - 1 - x; break;
                        case 6: tx = y; ty = w - 1 - x; break; // 90 CW in top-down = 90 CW in y-up
                        case 7: tx = y; ty = x; break;
                        case 8: tx = h - 1 - y; ty = x; break; // 90 CCW
                        default: tx = x; ty = y; break;
                    }
                    dstPx[ty * dw + tx] = srcPx[y * w + x];
                }
            }

            var dst = new Texture2D(dw, dh, TextureFormat.RGBA32, false);
            dst.SetPixels32(dstPx);
            dst.Apply(false, false);
            return dst;
        }

        private static int ReadU16(byte[] b, int o, bool le)
            => le ? (b[o] | (b[o + 1] << 8)) : ((b[o] << 8) | b[o + 1]);

        private static uint ReadU32(byte[] b, int o, bool le)
            => le
                ? (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24))
                : (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);

        private static string SanitizeId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return "custom";
            var chars = id.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '-') chars[i] = '_';
            }
            return new string(chars);
        }

        private static void WriteBytesAtomic(string path, byte[] bytes)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
    }
}
