import SwiftUI
import PhotosUI
import LibraryManager

/// Dedicated Pack Management screen:
/// - Create / edit / move / delete packs
/// - Procedural default cover generation
/// - Upload custom cover via PhotosPicker with Aspect-Fill proportional upscale & center crop
/// - Instant native cover cache invalidation & UI refresh
public struct PackManagementView: View {
    @EnvironmentObject private var repository: LibraryRepository
    #if canImport(UIKit)
    @EnvironmentObject private var packCovers: PackCoverManager
    #endif

    @State private var newPackID = ""
    @State private var newPackTitle = ""
    @State private var selectedCategoryID = "default"
    @State private var activeCoverPackID: String?
    @State private var selectedPhotoItem: PhotosPickerItem?
    @State private var alertMessage: String?

    public init() {}

    public var body: some View {
        List {
            Section("新建曲包") {
                TextField("曲包 ID（如 custom_pack）", text: $newPackID)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                TextField("曲包显示名称", text: $newPackTitle)
                Picker("所属分类", selection: $selectedCategoryID) {
                    ForEach(repository.packlist.categories) { cat in
                        Text(cat.title).tag(cat.id)
                    }
                }
                Button("创建曲包并生成默认封面") {
                    createPack()
                }
                .disabled(newPackID.trimmingCharacters(in: .whitespaces).isEmpty || newPackTitle.trimmingCharacters(in: .whitespaces).isEmpty)
            }

            Section("已有曲包（支持上传封面等比放大居中裁剪）") {
                ForEach(repository.packlist.packs) { pack in
                    HStack(spacing: 14) {
                        #if canImport(UIKit)
                        let coverImage = packCovers.image(for: pack)
                        Image(uiImage: coverImage)
                            .resizable()
                            .aspectRatio(contentMode: .fill)
                            .frame(width: 46, height: 82)
                            .clipShape(RoundedRectangle(cornerRadius: 8))
                            .id("\(pack.id)_\(packCovers.cacheRevision)")
                        #endif

                        VStack(alignment: .leading, spacing: 4) {
                            Text(pack.displayName)
                                .font(.headline)
                            Text("ID: \(pack.id) · 分类: \(pack.category)")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }

                        Spacer()

                        PhotosPicker(
                            selection: Binding(
                                get: { activeCoverPackID == pack.id ? selectedPhotoItem : nil },
                                set: { item in
                                    activeCoverPackID = pack.id
                                    selectedPhotoItem = item
                                }
                            ),
                            matching: .images
                        ) {
                            Label("换封面", systemImage: "photo")
                                .font(.caption)
                        }
                        .buttonStyle(.bordered)

                        Button("默认") {
                            #if canImport(UIKit)
                            _ = packCovers.resetToDefaultCover(for: pack)
                            #endif
                        }
                        .buttonStyle(.bordered)
                        .font(.caption)

                        if pack.id != "base" {
                            Button(role: .destructive) {
                                do {
                                    try repository.deletePack(id: pack.id)
                                } catch {
                                    alertMessage = error.localizedDescription
                                }
                            } label: {
                                Image(systemName: "trash")
                            }
                            .buttonStyle(.borderless)
                        }
                    }
                }
            }
        }
        .navigationTitle("曲包管理")
        .toolbar {
            ToolbarItem(placement: .navigationBarTrailing) {
                if repository.canUndoLastChange {
                    Button("撤销上次修改") {
                        try? repository.undoLastChange()
                    }
                }
            }
        }
        .onChange(of: selectedPhotoItem) { newItem in
            guard let item = newItem, let packID = activeCoverPackID else { return }
            Task {
                if let data = try? await item.loadTransferable(type: Data.self) {
                    #if canImport(UIKit)
                    do {
                        _ = try packCovers.saveUploadedCover(imageData: data, forPackID: packID)
                        if var pack = repository.packlist.packs.first(where: { $0.id == packID }) {
                            pack.customCoverFileName = "pack_\(packID).png"
                            try repository.updatePack(pack)
                        }
                    } catch {
                        alertMessage = error.localizedDescription
                    }
                    #endif
                }
                selectedPhotoItem = nil
            }
        }
        .alert("提示", isPresented: Binding(get: { alertMessage != nil }, set: { if !$0 { alertMessage = nil } })) {
            Button("确定", role: .cancel) {}
        } message: {
            Text(alertMessage ?? "")
        }
    }

    private func createPack() {
        let id = newPackID.trimmingCharacters(in: .whitespacesAndNewlines)
        let title = newPackTitle.trimmingCharacters(in: .whitespacesAndNewlines)
        let pack = PackEntry(
            id: id,
            nameLocalized: ["en": title, "zh-Hans": title],
            category: selectedCategoryID
        )
        do {
            try repository.createPack(pack)
            #if canImport(UIKit)
            _ = packCovers.resetToDefaultCover(for: pack)
            #endif
            newPackID = ""
            newPackTitle = ""
        } catch {
            alertMessage = error.localizedDescription
        }
    }
}
