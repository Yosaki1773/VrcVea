import SwiftUI
import PhotosUI
import UniformTypeIdentifiers
import LibraryManager

/// Skin pack (`assets` / `SkinPack.zip`) & global background/track override management screen.
public struct ThemeOverrideView: View {
    @EnvironmentObject private var themeOverrides: ThemeOverrideManager
    @EnvironmentObject private var skinManager: AssetSkinManager

    @State private var bgPickerItem: PhotosPickerItem?
    @State private var trackPickerItem: PhotosPickerItem?
    @State private var isImportingSkinPack = false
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

                Button {
                    isImportingSkinPack = true
                } label: {
                    Label("导入外部 assets 文件夹或皮肤 ZIP", systemImage: "folder.badge.gearshape")
                }

                Button("还原为程序化默认皮肤", role: .destructive) {
                    skinManager.clearImportedSkin()
                    statusMessage = "已清除外部导入皮肤，恢复默认视觉方案"
                }
                .disabled(!skinManager.statusSummary.isExternalOrBundledSkinActive)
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
        .fileImporter(
            isPresented: $isImportingSkinPack,
            allowedContentTypes: [.folder, .zip],
            allowsMultipleSelection: false
        ) { result in
            switch result {
            case .success(let urls):
                guard let url = urls.first else { return }
                let accessed = url.startAccessingSecurityScopedResource()
                defer { if accessed { url.stopAccessingSecurityScopedResource() } }
                do {
                    try skinManager.importSkinSource(at: url)
                    let s = skinManager.statusSummary
                    statusMessage = "皮肤导入成功：贴图 \(s.loadedTextureCount)/14，背景 \(s.loadedBackgroundCount) 张，字体 \(s.loadedFontNames.count) 套。"
                } catch {
                    statusMessage = error.localizedDescription
                }
            case .failure(let err):
                statusMessage = err.localizedDescription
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
}
