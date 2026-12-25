import SwiftUI
import UniformTypeIdentifiers
#if canImport(UIKit)
import UIKit

/// Distinct picker modes because iOS/iPadOS 16 `UIDocumentPickerViewController` does not reliably allow
/// mixing `UTType.folder` with file types (`UTType.zip`) in a single picker session.
public enum DocumentPickMode: String, Identifiable {
    case zipArchive
    case folder

    public var id: String { rawValue }
}

/// Native `UIDocumentPickerViewController` bridge presented cleanly via `.sheet(item:)`:
/// - `.zipArchive`: opens with `asCopy: true` so selected ZIPs from Downloads / iCloud / USB are copied into
///   readable app storage immediately without security-scoped access failures.
/// - `.folder`: opens a dedicated folder picker for external directories such as `- Rotaeno/` or `assets/`.
public struct NativeDocumentPickerSheet: UIViewControllerRepresentable {
    public let mode: DocumentPickMode
    public let allowsMultipleSelection: Bool
    public let onPick: ([URL]) -> Void
    public let onCancel: () -> Void

    public init(
        mode: DocumentPickMode,
        allowsMultipleSelection: Bool = false,
        onPick: @escaping ([URL]) -> Void,
        onCancel: @escaping () -> Void = {}
    ) {
        self.mode = mode
        self.allowsMultipleSelection = allowsMultipleSelection
        self.onPick = onPick
        self.onCancel = onCancel
    }

    public func makeCoordinator() -> Coordinator {
        Coordinator(onPick: onPick, onCancel: onCancel)
    }

    public func makeUIViewController(context: Context) -> UIDocumentPickerViewController {
        let picker: UIDocumentPickerViewController
        switch mode {
        case .zipArchive:
            picker = UIDocumentPickerViewController(
                forOpeningContentTypes: [.zip, .archive],
                asCopy: true
            )
        case .folder:
            picker = UIDocumentPickerViewController(
                forOpeningContentTypes: [.folder]
            )
        }
        picker.allowsMultipleSelection = allowsMultipleSelection
        picker.shouldShowFileExtensions = true
        picker.delegate = context.coordinator
        return picker
    }

    public func updateUIViewController(_ uiViewController: UIDocumentPickerViewController, context: Context) {}

    public final class Coordinator: NSObject, UIDocumentPickerDelegate {
        let onPick: ([URL]) -> Void
        let onCancel: () -> Void

        init(onPick: @escaping ([URL]) -> Void, onCancel: @escaping () -> Void) {
            self.onPick = onPick
            self.onCancel = onCancel
        }

        public func documentPicker(_ controller: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) {
            onPick(urls)
        }

        public func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) {
            onCancel()
        }
    }
}
#endif
