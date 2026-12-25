import SwiftUI
import PhotosUI
import UniformTypeIdentifiers
import LibraryManager
#if canImport(UIKit)
import UIKit
#endif

/// Skin pack (`assets` / `SkinPack.zip`) & global background/track override management screen.
public struct ThemeOverrideView: View {
    @EnvironmentObject private var env: AppEnvironment
    @EnvironmentObject private var themeOverrides: ThemeOverrideManager
    @EnvironmentObject private var skinManager: AssetSkinManager

    @State private var bgPickerItem: PhotosPickerItem?
    @State private var trackPickerItem: PhotosPickerItem?
    #if canImport(UIKit)
    @State private var activeSkinPickerMode: DocumentPickMode?
    #endif
    @State private var isImportingSkin = false
    @State private var statusMessage: String?

    public init() {}

    public var body: some View {
        Form {
            Section("视觉与音效皮肤包 (assets)") {
                VStack(alignment: .leading, spacing: 6) {
                    Text(skinManager.statusSummary.activeRootDescription)
                        .font(.subheadline.bold())
                    HStack(spacing: 12) {
                        Label("贴图 \(skinManager.statusSummary.loadedTextureCount)/14", systemImage: "square.grid.2x2")
                        Label("背景 \(skinManager.statusSummary.loadedBackgroundCount) 张", systemImage: "photo")
                        Label(
                            skinManager.statusSummary.hasNativeTapAndArcSFX ? "原生音效" : "合成音效",
                            systemImage: "speaker.wave.2"
                        )
                    }
                    .font(.caption)
                    .foregroundStyle(.secondary)

                    if !skinManager.statusSummary.loadedFontNames.isEmpty {
                        Text("已注册字体：\(skinManager.statusSummary.loadedFontNames.prefix(4).joined(separator: " / "))")
                            .font(.caption2)
                            .foregroundStyle(.cyan)
                    }
                }
                .padding(.vertical, 2)

                #if canImport(UIKit)
                Button {
                    activeSkinPickerMode = .zipArchive
                } label: {
                    Label("导入皮肤压缩包 (.zip，如 ArcPractice-SkinPack.zip)", systemImage: "doc.zipper")
                }

                Button {
                    activeSkinPickerMode = .folder
                } label: {
                    Label("导入外部 assets 文件夹", systemImage: "folder.badge.gearshape")
                }
                #endif

                Button {
                    skinManager.refreshSkinStateAndRegisterFonts()
                    let s = skinManager.statusSummary
                    statusMessage = "已刷新皮肤目录：\(s.activeRootDescription)（贴图 \(s.loadedTextureCount)/14，背景 \(s.loadedBackgroundCount) 张）"
                } label: {
                    Label("重新扫描共享皮肤目录 (SkinAssets)", systemImage: "arrow.clockwise")
                }

                Button("还原为程序化默认皮肤", role: .destructive) {
                    skinManager.clearImportedSkin()
                    statusMessage = "已清除外部导入皮肤，恢复默认视觉方案"
                }
                .disabled(!skinManager.statusSummary.isExternalOrBundledSkinActive)
            }

            Section("Files 共享目录与沙盒路径") {
                VStack(alignment: .leading, spacing: 4) {
                    Text("我的 iPad / ArcPractice 实际路径：")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Text(env.sharedDocumentsDirectory.path)
                        .font(.system(size: 11, design: .monospaced))
                        .textSelection(.enabled)
                }
                #if canImport(UIKit)
                Button {
                    UIPasteboard.general.string = env.sharedDocumentsDirectory.path
                    statusMessage = "已复制沙盒 Documents 路径，可直接在 Filza 中粘贴跳转。"
                } label: {
                    Label("复制沙盒路径（供 Filza 直达）", systemImage: "doc.on.doc")
                }
                #endif
            }

            Section("全曲背景替换") {
                HStack {
                    Text("当前状态")
                    Spacer()
                    Text(themeOverrides.state.isGlobalBackgroundOverrideEnabled ? "已启用自定义背景" : "使用各曲目默认背景")
                        .foregroundStyle(.secondary)
                }

                PhotosPicker(selection: $bgPickerItem, matching: .images) {
                    Label("选择并替换全曲背景图", systemImage: "photo.on.rectangle")
                }

                Button("恢复默认背景", role: .destructive) {
                    themeOverrides.restoreGlobalBackground()
                    statusMessage = "已恢复默认曲目背景"
                }
                .disabled(!themeOverrides.state.isGlobalBackgroundOverrideEnabled)
            }

            Section("全曲轨道替换与 6K 兼容") {
                HStack {
                    Text("当前状态")
                    Spacer()
                    Text(themeOverrides.state.isGlobalTrackOverrideEnabled ? "已启用自定义轨道" : "使用默认轨道")
                        .foregroundStyle(.secondary)
                }

                PhotosPicker(selection: $trackPickerItem, matching: .images) {
                    Label("选择并替换全曲轨道贴图", systemImage: "road.lanes")
                }

                Toggle("替换模式 6K 轨道兼容（自动拼接 0 / 5 扩展轨）", isOn: Binding(
                    get: { themeOverrides.state.enableSixKeyReplacementCompatibility },
                    set: { themeOverrides.setSixKeyReplacementCompatibility($0) }
                ))

                Button("恢复默认轨道", role: .destructive) {
                    themeOverrides.restoreGlobalTrack()
                    statusMessage = "已恢复默认轨道"
                }
                .disabled(!themeOverrides.state.isGlobalTrackOverrideEnabled)
            }

            Section {
                Button("一键恢复全部背景与轨道", role: .destructive) {
                    themeOverrides.restoreAllOverrides()
                    statusMessage = "已全部恢复默认主题资源"
                }
            }
        }
        .navigationTitle("皮肤与主题替换")
        #if canImport(UIKit)
        .sheet(item: $activeSkinPickerMode) { mode in
            NativeDocumentPickerSheet(
                mode: mode,
                allowsMultipleSelection: false,
                onPick: { urls in
                    activeSkinPickerMode = nil
                    guard let url = urls.first else { return }
                    importSkinAsync(url: url, needsSecurityScope: mode == .folder)
                },
                onCancel: {
                    activeSkinPickerMode = nil
                }
            )
        }
        #endif
        .overlay {
            if isImportingSkin {
                VStack(spacing: 12) {
                    ProgressView()
                        .scaleEffect(1.2)
                    Text("正在解压并导入皮肤资源包，请稍候...")
                        .font(.subheadline.bold())
                        .foregroundStyle(.white)
                }
                .padding(24)
                .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 16))
            }
        }
        .onChange(of: bgPickerItem) { item in
            guard let item else { return }
            Task {
                if let data = try? await item.loadTransferable(type: Data.self) {
                    try? themeOverrides.replaceGlobalBackground(withImageData: data)
                    statusMessage = "全曲背景已替换"
                }
                bgPickerItem = nil
            }
        }
        .onChange(of: trackPickerItem) { item in
            guard let item else { return }
            Task {
                if let data = try? await item.loadTransferable(type: Data.self) {
                    try? themeOverrides.replaceGlobalTrack(withImageData: data)
                    statusMessage = "全曲轨道已替换（6K 自动兼容已就绪）"
                }
                trackPickerItem = nil
            }
        }
        .alert("提示", isPresented: Binding(get: { statusMessage != nil }, set: { if !$0 { statusMessage = nil } })) {
            Button("确定", role: .cancel) {}
        } message: {
            Text(statusMessage ?? "")
        }
    }

    private func importSkinAsync(url: URL, needsSecurityScope: Bool) {
        isImportingSkin = true
        let mgr = skinManager
        Task {
            let accessed = needsSecurityScope ? url.startAccessingSecurityScopedResource() : false
            defer { if accessed { url.stopAccessingSecurityScopedResource() } }
            do {
                try await Task.detached(priority: .userInitiated) {
                    try mgr.importSkinSource(at: url)
                }.value
                isImportingSkin = false
                let s = mgr.statusSummary
                statusMessage = "皮肤导入成功：贴图 \(s.loadedTextureCount)/14，背景 \(s.loadedBackgroundCount) 张，字体 \(s.loadedFontNames.count) 套。"
            } catch {
                isImportingSkin = false
                statusMessage = "导入失败：\(error.localizedDescription)"
            }
        }
    }
}
