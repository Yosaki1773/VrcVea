import Foundation
import LibraryManager

#if canImport(MetalKit) && canImport(UIKit)
import MetalKit
import UIKit

/// Generates crisp, side-aware (Light / Conflict / Colorless) procedural fallback `MTLTexture` assets
/// matching the exact pixel aspect ratios and UV conventions of `assets/Documents/img` & `particle`
/// whenever external skin assets have not yet been imported.
enum ProceduralSkinTextureGenerator {
    static func makeBackgroundTexture(device: MTLDevice, side: ChartVisualSide) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 512, height: 512)) { ctx, sz in
            let colors: [UIColor]
            switch side {
            case .light:
                colors = [UIColor(red: 0.78, green: 0.88, blue: 0.96, alpha: 1), UIColor(red: 0.56, green: 0.70, blue: 0.86, alpha: 1)]
            case .colorless:
                colors = [UIColor(red: 0.86, green: 0.87, blue: 0.90, alpha: 1), UIColor(red: 0.64, green: 0.66, blue: 0.72, alpha: 1)]
            case .conflict, .lephon:
                colors = [UIColor(red: 0.13, green: 0.09, blue: 0.22, alpha: 1), UIColor(red: 0.05, green: 0.04, blue: 0.11, alpha: 1)]
            }
            if let grad = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: colors.map(\.cgColor) as CFArray, locations: [0, 1]) {
                ctx.drawLinearGradient(grad, start: .zero, end: CGPoint(x: sz.width, y: sz.height), options: [])
            }
            // Subtle diamond motif in center
            ctx.saveGState()
            ctx.translateBy(x: sz.width * 0.5, y: sz.height * 0.42)
            ctx.rotate(by: .pi / 4)
            let stroke = side.isDarkTrackStyle ? UIColor.white.withAlphaComponent(0.10) : UIColor.white.withAlphaComponent(0.32)
            stroke.setStroke()
            let p = UIBezierPath(rect: CGRect(x: -110, y: -110, width: 220, height: 220))
            p.lineWidth = 3
            p.stroke()
            ctx.restoreGState()
        }
    }

    /// `1024 × 256` 4-lane tileable track texture (`U` spans 4 lanes, `V` repeats seamlessly along depth).
    static func makeFourLaneTrackTexture(device: MTLDevice, isDark: Bool) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 512, height: 128)) { ctx, sz in
            let bodyColor = isDark
                ? UIColor(red: 0.10, green: 0.08, blue: 0.16, alpha: 0.90)
                : UIColor(red: 0.90, green: 0.93, blue: 0.97, alpha: 0.88)
            bodyColor.setFill()
            ctx.fill(CGRect(origin: .zero, size: sz))

            // Side rails
            let rail = isDark
                ? UIColor(red: 0.58, green: 0.44, blue: 0.78, alpha: 0.95)
                : UIColor(red: 0.36, green: 0.54, blue: 0.74, alpha: 0.92)
            rail.setFill()
            ctx.fill(CGRect(x: 0, y: 0, width: 8, height: sz.height))
            ctx.fill(CGRect(x: sz.width - 8, y: 0, width: 8, height: sz.height))

            // 3 interior lane dividers (`x = 1/4, 2/4, 3/4`)
            let div = isDark
                ? UIColor(red: 0.42, green: 0.34, blue: 0.58, alpha: 0.55)
                : UIColor(red: 0.48, green: 0.58, blue: 0.72, alpha: 0.45)
            div.setFill()
            for i in 1...3 {
                let x = sz.width * CGFloat(i) / 4.0
                ctx.fill(CGRect(x: x - 1.5, y: 0, width: 3.0, height: sz.height))
            }

            // Subtle horizontal beat-grid tick so V-scrolling is visually perceptible
            let tick = isDark ? UIColor.white.withAlphaComponent(0.06) : UIColor.black.withAlphaComponent(0.05)
            tick.setFill()
            ctx.fill(CGRect(x: 8, y: 0, width: sz.width - 16, height: 2))
        }
    }

    static func makeTapNoteTexture(device: MTLDevice, isDark: Bool) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 247, height: 64)) { ctx, sz in
            let outer = isDark
                ? UIColor(red: 0.24, green: 0.14, blue: 0.36, alpha: 0.98)
                : UIColor(red: 0.74, green: 0.90, blue: 0.98, alpha: 0.98)
            let core = isDark
                ? UIColor(red: 0.78, green: 0.54, blue: 0.96, alpha: 1.0)
                : UIColor.white
            outer.setFill()
            UIBezierPath(roundedRect: CGRect(x: 4, y: 4, width: sz.width - 8, height: sz.height - 8), cornerRadius: 8).fill()
            core.setFill()
            UIBezierPath(roundedRect: CGRect(x: 14, y: 14, width: sz.width - 28, height: sz.height - 28), cornerRadius: 5).fill()
        }
    }

    static func makeHoldNoteTexture(device: MTLDevice, isDark: Bool, highlighted: Bool) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 128, height: 256)) { ctx, sz in
            let edge: UIColor
            let center: UIColor
            if isDark {
                edge = highlighted ? UIColor(red: 0.68, green: 0.42, blue: 0.95, alpha: 0.95) : UIColor(red: 0.28, green: 0.20, blue: 0.42, alpha: 0.80)
                center = highlighted ? UIColor(red: 0.94, green: 0.84, blue: 1.0, alpha: 0.96) : UIColor(red: 0.48, green: 0.36, blue: 0.66, alpha: 0.78)
            } else {
                edge = highlighted ? UIColor(red: 0.36, green: 0.84, blue: 1.0, alpha: 0.95) : UIColor(red: 0.52, green: 0.72, blue: 0.88, alpha: 0.78)
                center = highlighted ? UIColor.white : UIColor(red: 0.86, green: 0.95, blue: 1.0, alpha: 0.86)
            }
            edge.setFill()
            ctx.fill(CGRect(x: 6, y: 0, width: sz.width - 12, height: sz.height))
            center.setFill()
            ctx.fill(CGRect(x: 24, y: 0, width: sz.width - 48, height: sz.height))
        }
    }

    static func makeArcCapTexture(device: MTLDevice) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 128, height: 128)) { ctx, sz in
            UIColor.clear.setFill()
            ctx.fill(CGRect(origin: .zero, size: sz))
            let ring = UIBezierPath(ovalIn: CGRect(x: 16, y: 16, width: 96, height: 96))
            UIColor.white.withAlphaComponent(0.92).setStroke()
            ring.lineWidth = 8
            ring.stroke()
            UIColor.white.withAlphaComponent(0.45).setFill()
            UIBezierPath(ovalIn: CGRect(x: 42, y: 42, width: 44, height: 44)).fill()
        }
    }

    static func makeArcTapBoxTexture(device: MTLDevice, isDark: Bool) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 128, height: 128)) { ctx, sz in
            let fill = isDark
                ? UIColor(red: 0.22, green: 0.17, blue: 0.34, alpha: 0.95)
                : UIColor(red: 0.84, green: 0.93, blue: 0.99, alpha: 0.95)
            let border = isDark
                ? UIColor(red: 0.78, green: 0.64, blue: 0.96, alpha: 1.0)
                : UIColor(red: 0.44, green: 0.78, blue: 0.98, alpha: 1.0)
            fill.setFill()
            ctx.fill(CGRect(origin: .zero, size: sz))
            border.setStroke()
            let rect = UIBezierPath(rect: CGRect(x: 6, y: 6, width: sz.width - 12, height: sz.height - 12))
            rect.lineWidth = 8
            rect.stroke()
        }
    }

    /// `4 × 4` (16-frame) radial diamond explosion sprite sheet (`512 × 512`, `128 × 128` per cell).
    static func makeHitParticleSheet4x4(device: MTLDevice, isDark: Bool) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 512, height: 512)) { ctx, sz in
            UIColor.clear.setFill()
            ctx.fill(CGRect(origin: .zero, size: sz))
            let cell: CGFloat = 128.0
            for idx in 0..<16 {
                let col = CGFloat(idx % 4)
                let row = CGFloat(idx / 4)
                let p = CGFloat(idx) / 15.0
                let cx = col * cell + cell * 0.5
                let cy = row * cell + cell * 0.5
                let radius = 12.0 + p * 44.0
                let alpha = max(0.0, 1.0 - p * 0.92)
                let ringColor = isDark
                    ? UIColor(red: 0.82, green: 0.56, blue: 1.0, alpha: alpha)
                    : UIColor(red: 0.52, green: 0.92, blue: 1.0, alpha: alpha)

                ctx.saveGState()
                ctx.translateBy(x: cx, y: cy)
                ctx.rotate(by: .pi / 4.0)
                ringColor.setStroke()
                let diamond = UIBezierPath(rect: CGRect(x: -radius * 0.7, y: -radius * 0.7, width: radius * 1.4, height: radius * 1.4))
                diamond.lineWidth = max(1.5, (1.0 - p) * 7.0)
                diamond.stroke()
                ctx.restoreGState()
            }
        }
    }

    static func makeJudgmentBadgeTexture(device: MTLDevice, text: String, tint: UIColor) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 128, height: 64)) { ctx, sz in
            UIColor.clear.setFill()
            ctx.fill(CGRect(origin: .zero, size: sz))
            let para = NSMutableParagraphStyle()
            para.alignment = .center
            let attrs: [NSAttributedString.Key: Any] = [
                .font: UIFont.systemFont(ofSize: 26, weight: .heavy),
                .foregroundColor: tint,
                .strokeColor: UIColor.black.withAlphaComponent(0.75),
                .strokeWidth: -3.0,
                .paragraphStyle: para
            ]
            (text as NSString).draw(in: CGRect(x: 0, y: 14, width: sz.width, height: 38), withAttributes: attrs)
        }
    }

    /// Generates crisp `EARLY` (sky-cyan) / `LATE` (coral-red) timing bias sprites using `Exo-SemiBold` when registered.
    static func makeTimingBiasTagTexture(device: MTLDevice, text: String, tint: UIColor) -> MTLTexture? {
        renderTexture(device: device, size: CGSize(width: 128, height: 40)) { ctx, sz in
            UIColor.clear.setFill()
            ctx.fill(CGRect(origin: .zero, size: sz))
            let font = UIFont(name: "Exo-SemiBold", size: 22) ?? UIFont.systemFont(ofSize: 22, weight: .black)
            let para = NSMutableParagraphStyle()
            para.alignment = .center
            let attrs: [NSAttributedString.Key: Any] = [
                .font: font,
                .foregroundColor: tint,
                .strokeColor: UIColor(white: 0.08, alpha: 0.88),
                .strokeWidth: -3.5,
                .paragraphStyle: para
            ]
            (text as NSString).draw(in: CGRect(x: 0, y: 6, width: sz.width, height: 30), withAttributes: attrs)
        }
    }

    private static func renderTexture(
        device: MTLDevice,
        size: CGSize,
        draw: (CGContext, CGSize) -> Void
    ) -> MTLTexture? {
        let width = Int(size.width)
        let height = Int(size.height)
        var rawBytes = [UInt8](repeating: 0, count: width * height * 4)
        let colorSpace = CGColorSpaceCreateDeviceRGB()
        let bitmapInfo = CGImageAlphaInfo.premultipliedLast.rawValue
        guard let cg = CGContext(
            data: &rawBytes,
            width: width,
            height: height,
            bitsPerComponent: 8,
            bytesPerRow: width * 4,
            space: colorSpace,
            bitmapInfo: bitmapInfo
        ) else {
            return nil
        }

        UIGraphicsPushContext(cg)
        // Flip Y for UIKit coordinate drawing
        cg.translateBy(x: 0, y: size.height)
        cg.scaleBy(x: 1.0, y: -1.0)
        draw(cg, size)
        UIGraphicsPopContext()

        let desc = MTLTextureDescriptor.texture2DDescriptor(
            pixelFormat: .rgba8Unorm,
            width: width,
            height: height,
            mipmapped: false
        )
        guard let tex = device.makeTexture(descriptor: desc) else { return nil }
        tex.replace(region: MTLRegionMake2D(0, 0, width, height), mipmapLevel: 0, withBytes: rawBytes, bytesPerRow: width * 4)
        return tex
    }
}
#endif
