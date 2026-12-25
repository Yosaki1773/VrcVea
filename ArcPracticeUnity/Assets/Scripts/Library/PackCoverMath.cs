using System;

namespace ArcPractice.Library
{
    /// <summary>
    /// Computes Aspect-Fill (scale-to-fill + center crop) draw rectangle for vertical pack covers (default 403x717).
    /// </summary>
    public readonly struct AspectFillCropRect
    {
        public const int DefaultPackCoverWidth = 403;
        public const int DefaultPackCoverHeight = 717;

        public double ScaleFactor { get; }
        public double ScaledWidth { get; }
        public double ScaledHeight { get; }
        public double DrawOriginX { get; }
        public double DrawOriginY { get; }

        public AspectFillCropRect(
            double scaleFactor,
            double scaledWidth,
            double scaledHeight,
            double drawOriginX,
            double drawOriginY)
        {
            ScaleFactor = scaleFactor;
            ScaledWidth = scaledWidth;
            ScaledHeight = scaledHeight;
            DrawOriginX = drawOriginX;
            DrawOriginY = drawOriginY;
        }

        public static AspectFillCropRect Compute(
            double sourceWidth,
            double sourceHeight,
            double targetWidth = DefaultPackCoverWidth,
            double targetHeight = DefaultPackCoverHeight)
        {
            if (sourceWidth <= 0.0 || sourceHeight <= 0.0 || targetWidth <= 0.0 || targetHeight <= 0.0)
                return new AspectFillCropRect(1.0, targetWidth, targetHeight, 0.0, 0.0);

            double scale = Math.Max(targetWidth / sourceWidth, targetHeight / sourceHeight);
            double scaledW = sourceWidth * scale;
            double scaledH = sourceHeight * scale;
            double originX = (targetWidth - scaledW) * 0.5;
            double originY = (targetHeight - scaledH) * 0.5;
            return new AspectFillCropRect(scale, scaledW, scaledH, originX, originY);
        }
    }
}
