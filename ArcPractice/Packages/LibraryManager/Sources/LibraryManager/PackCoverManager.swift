import Foundation

/// Pure-math geometry for Aspect-Fill proportional scaling (upscaling small images or downscaling large ones)
/// followed by exact center cropping to match the standard `403 × 717` portrait pack card dimensions.
public struct AspectFillCropRect: Equatable, Sendable {
    public static let standardPackCoverWidth: Double = 403.0
    public static let standardPackCoverHeight: Double = 717.0

    public let scaledWidth: Double
    public let scaledHeight: Double
    public let drawOriginX: Double
    public let drawOriginY: Double
    public let scaleFactor: Double

    public static func compute(
        sourceWidth: Double,
        sourceHeight: Double,
        targetWidth: Double = standardPackCoverWidth,
        targetHeight: Double = standardPackCoverHeight
    ) -> AspectFillCropRect {
        guard sourceWidth > 0, sourceHeight > 0, targetWidth > 0, targetHeight > 0 else {
            return AspectFillCropRect(
                scaledWidth: targetWidth,
                scaledHeight: targetHeight,
                drawOriginX: 0,
                drawOriginY: 0,
                scaleFactor: 1.0
            )
        }
        let scale = max(targetWidth / sourceWidth, targetHeight / sourceHeight)
        let scaledW = sourceWidth * scale
        let scaledH = sourceHeight * scale
        let originX = (targetWidth - scaledW) * 0.5
        let originY = (targetHeight - scaledH) * 0.5
        return AspectFillCropRect(
            scaledWidth: scaledW,
            scaledHeight: scaledH,
            drawOriginX: originX,
            drawOriginY: originY,
            scaleFactor: scale
        )
    }
}

#if canImport(UIKit)
import Combine
import UIKit

/// Native `403 × 717` portrait pack cover generator, Aspect-Fill center-crop uploader, and live-invalidating `NSCache` store.
public final class PackCoverManager: ObservableObject {
    public static let standardCoverSize = CGSize(width: 403, height: 717)

    public let coversDirectory: URL
    private let cache = NSCache<NSString, UIImage>()
    private let fileManager = FileManager.default

    /// Incremented whenever any cover is saved, regenerated, or cleared so SwiftUI views refresh immediately.
    @Published public private(set) var cacheRevision: Int = 0

    public init(coversDirectory: URL) {
        self.coversDirectory = coversDirectory
        try? fileManager.createDirectory(at: coversDirectory, withIntermediateDirectories: true)
    }

    public func coverURL(for packID: String) -> URL {
        coversDirectory.appendingPathComponent("pack_\(packID).png")
    }

    public func image(for pack: PackEntry, targetSize: CGSize = PackCoverManager.standardCoverSize) -> UIImage {
        let key = cacheKey(packID: pack.id)
        if let hit = cache.object(forKey: key) {
            return hit
        }
        let fileURL = coverURL(for: pack.id)
        if fileManager.fileExists(atPath: fileURL.path),
           let data = try? Data(contentsOf: fileURL),
           let diskImg = UIImage(data: data) {
            cache.setObject(diskImg, forKey: key)
            return diskImg
        }
        let generated = generateDefaultCover(packID: pack.id, title: pack.displayName, size: targetSize)
        cache.setObject(generated, forKey: key)
        return generated
    }

    /// Processes an uploaded image with EXIF normalization, proportional Aspect-Fill scaling (upscaling small images),
    /// and centered cropping into `403 × 717`, then persists to disk and atomically updates the native image cache.
    @discardableResult
    public func saveUploadedCover(
        imageData: Data,
        forPackID packID: String,
        targetSize: CGSize = PackCoverManager.standardCoverSize
    ) throws -> UIImage {
        guard let rawImage = UIImage(data: imageData) else {
            throw LibraryError.invalidOperation("Uploaded data is not a valid image.")
        }
        let normalized = normalizeOrientation(rawImage)
        let crop = AspectFillCropRect.compute(
            sourceWidth: Double(normalized.size.width),
            sourceHeight: Double(normalized.size.height),
            targetWidth: Double(targetSize.width),
            targetHeight: Double(targetSize.height)
        )

        let format = UIGraphicsImageRendererFormat.default()
        format.scale = 1.0
        format.opaque = true
        let renderer = UIGraphicsImageRenderer(size: targetSize, format: format)
        let processed = renderer.image { ctx in
            ctx.cgContext.interpolationQuality = .high
            let drawRect = CGRect(
                x: crop.drawOriginX,
                y: crop.drawOriginY,
                width: crop.scaledWidth,
                height: crop.scaledHeight
            )
            normalized.draw(in: drawRect)
        }

        try fileManager.createDirectory(at: coversDirectory, withIntermediateDirectories: true)
        guard let pngData = processed.pngData() else {
            throw LibraryError.invalidOperation("Failed to encode cropped 403x717 cover as PNG.")
        }
        let dest = coverURL(for: packID)
        try pngData.write(to: dest, options: .atomic)

        cache.setObject(processed, forKey: cacheKey(packID: packID))
        DispatchQueue.main.async { [weak self] in
            self?.cacheRevision += 1
        }
        return processed
    }

    @discardableResult
    public func resetToDefaultCover(for pack: PackEntry, targetSize: CGSize = PackCoverManager.standardCoverSize) -> UIImage {
        let dest = coverURL(for: pack.id)
        try? fileManager.removeItem(at: dest)
        let generated = generateDefaultCover(packID: pack.id, title: pack.displayName, size: targetSize)
        cache.setObject(generated, forKey: cacheKey(packID: pack.id))
        DispatchQueue.main.async { [weak self] in
            self?.cacheRevision += 1
        }
        return generated
    }

    public func invalidateCache(forPackID packID: String) {
        cache.removeObject(forKey: cacheKey(packID: packID))
        DispatchQueue.main.async { [weak self] in
            self?.cacheRevision += 1
        }
    }

    /// Standard `403 × 717` portrait pack card placeholder:
    /// deep-violet diagonal gradient + inset frame border + 45° rotated diamond emblem + lower translucent title banner.
    public func generateDefaultCover(
        packID: String,
        title: String,
        size: CGSize = PackCoverManager.standardCoverSize
    ) -> UIImage {
        let hash = packID.unicodeScalars.reduce(UInt64(1469598103934665603)) { ($0 ^ UInt64($1.value)) &* 1099511628211 }
        let hueOffset = CGFloat((hash % 40)) / 360.0 - 0.05
        let baseHue: CGFloat = min(max(0.73 + hueOffset, 0.0), 1.0)

        let colorTop = UIColor(hue: baseHue, saturation: 0.48, brightness: 0.22, alpha: 1.0)
        let colorBottom = UIColor(hue: baseHue, saturation: 0.28, brightness: 0.58, alpha: 1.0)

        let format = UIGraphicsImageRendererFormat.default()
        format.scale = 1.0
        format.opaque = true
        let renderer = UIGraphicsImageRenderer(size: size, format: format)

        return renderer.image { ctx in
            let cg = ctx.cgContext
            let sx = size.width / 403.0
            let sy = size.height / 717.0

            if let gradient = CGGradient(
                colorsSpace: CGColorSpaceCreateDeviceRGB(),
                colors: [colorTop.cgColor, colorBottom.cgColor] as CFArray,
                locations: [0.0, 1.0]
            ) {
                cg.drawLinearGradient(
                    gradient,
                    start: .zero,
                    end: CGPoint(x: size.width, y: size.height),
                    options: []
                )
            }

            // Inset outer frame border (18pt margin)
            let borderColor = UIColor(red: 0.72, green: 0.65, blue: 0.80, alpha: 0.90)
            borderColor.setStroke()
            let framePath = UIBezierPath(rect: CGRect(x: 18 * sx, y: 18 * sy, width: 367 * sx, height: 681 * sy))
            framePath.lineWidth = 2.0 * min(sx, sy)
            framePath.stroke()

            // Upper 45° rotated diamond emblem centered at (201.5, 245)
            cg.saveGState()
            cg.translateBy(x: 201.5 * sx, y: 245.0 * sy)
            cg.rotate(by: .pi / 4.0)
            let halfSide = 83.5 * min(sx, sy)
            let diamondRect = CGRect(x: -halfSide, y: -halfSide, width: halfSide * 2, height: halfSide * 2)
            let diamondPath = UIBezierPath(rect: diamondRect)
            diamondPath.lineWidth = 2.0 * min(sx, sy)
            diamondPath.stroke()
            cg.restoreGState()

            // Translucent lower title banner (y = 432...698)
            UIColor(red: 0.44, green: 0.39, blue: 0.55, alpha: 0.36).setFill()
            UIBezierPath(rect: CGRect(x: 19 * sx, y: 432 * sy, width: 365 * sx, height: 266 * sy)).fill()

            let paragraph = NSMutableParagraphStyle()
            paragraph.alignment = .center
            paragraph.lineBreakMode = .byTruncatingTail
            let attrs: [NSAttributedString.Key: Any] = [
                .font: UIFont.systemFont(ofSize: 30.0 * min(sx, sy), weight: .semibold),
                .foregroundColor: UIColor.white,
                .paragraphStyle: paragraph
            ]
            let titleRect = CGRect(x: 30 * sx, y: 525 * sy, width: 343 * sx, height: 130 * sy)
            (title as NSString).draw(in: titleRect, withAttributes: attrs)
        }
    }

    private func normalizeOrientation(_ image: UIImage) -> UIImage {
        if image.imageOrientation == .up { return image }
        let format = UIGraphicsImageRendererFormat.default()
        format.scale = 1.0
        let renderer = UIGraphicsImageRenderer(size: image.size, format: format)
        return renderer.image { _ in
            image.draw(in: CGRect(origin: .zero, size: image.size))
        }
    }

    private func cacheKey(packID: String) -> NSString {
        "pack_cover_403x717_\(packID)" as NSString
    }
}
#endif
