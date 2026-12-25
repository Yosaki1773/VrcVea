import SwiftUI
#if canImport(UIKit)
import UIKit
#endif

/// Prefers dynamically registered `assets/Fonts/` typefaces (`Exo`, `GeosansLight`, `NotoSansCJK`)
/// when a skin pack is installed, gracefully falling back to crisp system fonts otherwise.
public enum AppTypography {
    public static func scoreFont(size: CGFloat) -> Font {
        if hasFont("Exo-SemiBold") {
            return .custom("Exo-SemiBold", size: size)
        }
        return .system(size: size, weight: .bold, design: .monospaced)
    }

    public static func comboFont(size: CGFloat) -> Font {
        if hasFont("GeosansLight") {
            return .custom("GeosansLight", size: size)
        }
        return .system(size: size, weight: .semibold, design: .rounded)
    }

    public static func titleFont(size: CGFloat) -> Font {
        if hasFont("Exo-Medium") {
            return .custom("Exo-Medium", size: size)
        }
        return .system(size: size, weight: .semibold)
    }

    private static func hasFont(_ postScriptName: String) -> Bool {
        #if canImport(UIKit)
        return UIFont(name: postScriptName, size: 12) != nil
        #else
        return false
        #endif
    }
}
