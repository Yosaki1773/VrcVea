import SwiftUI
import UniformTypeIdentifiers
import LibraryManager
#if canImport(UIKit)
import UIKit
#endif

/// Main library browser with real song jacket thumbnails, Light/Conflict frame accents,
/// authentic difficulty color pills, live search, ZIP/folder batch import, and single-step Undo.
public struct MainLibraryView: View {
    @EnvironmentObject private var env: AppEnvironment
    @EnvironmentObject private var repository: LibraryRepository
    @EnvironmentObject private var skinManager: AssetSkinManager

    @State private var selectedPackFilter: String? = nil
    @State private var searchText: String = ""
    @State private var isImportingZip = false
    @State private var moveTargetSong: SongEntry?
    @State private var activePracticeTarget: PracticeLaunchTarget?
    @State private var alertMessage: String?

    struct PracticeLaunchTarget: Identifiable {
        let id = UUID()
        let song: SongEntry
        let ratingClass: Int
        let chartURL: URL
        let audioURL: URL
    }

    public init() {}

    private var filteredSongs: [SongEntry] {
        let byPack = selectedPackFilter == nil
            ? repository.songlist.songs
            : repository.songlist.songs.filter { $0.set == selectedPackFilter }
        let query = searchText.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard !query.isEmpty else { return byPack }
        return byPack.filter { song in
            song.displayTitle.lowercased().contains(query)
                || song.artist.lowercased().contains(query)
                || song.id.lowercased().contains(query)
        }
    }

    public var body: some View {
        NavigationStack {
            List {
                // Quick Pack Filter Bar
                Section("曲包筛选") {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 8) {
                            Button("全部 (\(repository.songlist.songs.count))") {
                                selectedPackFilter = nil
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(selectedPackFilter == nil ? Color(red: 0.48, green: 0.36, blue: 0.86) : .gray.opacity(0.30))

                            ForEach(repository.packlist.packs) { pack in
                                Button(pack.displayName) {
                                    selectedPackFilter = pack.id
                                }
                                .buttonStyle(.borderedProminent)
                                .tint(selectedPackFilter == pack.id ? Color(red: 0.48, green: 0.36, blue: 0.86) : .gray.opacity(0.30))
                            }
                        }
                        .padding(.vertical, 4)
                    }
                }

                // Song List with real jackets & authentic difficulty pills
                Section("歌曲列表（UTF-8 4 空格 songlist · 共 \(filteredSongs.count) 首）") {
                    if filteredSongs.isEmpty {
                        Text("暂无匹配曲目，请点击右上角导入曲包文件夹或 ZIP。")
                            .foregroundStyle(.secondary)
                    } else {
                        ForEach(filteredSongs) { song in
                            songRow(for: song)
                                .padding(.vertical, 4)
                        }
                    }
                }
            }
            .searchable(text: $searchText, prompt: "搜索曲名、曲师或 ID")
            .navigationTitle("ArcPractice")
            .toolbar {
                ToolbarItemGroup(placement: .navigationBarTrailing) {
                    if repository.canUndoLastChange {
                        Button("撤销：\(repository.lastUndoDescription ?? "")") {
                            do {
                                try repository.undoLastChange()
                            } catch {
                                alertMessage = error.localizedDescription
                            }
                        }
                    }

                    Menu {
                        Button {
                            isImportingZip = true
                        } label: {
                            Label("选择曲包文件夹或 ZIP", systemImage: "folder.badge.plus")
                        }
                        Button {
                            scanSharedInbox()
                        } label: {
                            Label("扫描 Files 共享目录 (Inbox)", systemImage: "tray.and.arrow.down")
                        }
                    } label: {
                        Label("导入", systemImage: "square.and.arrow.down")
                    }

                    NavigationLink {
                        PackManagementView()
                    } label: {
                        Label("曲包管理", systemImage: "rectangle.stack")
                    }

                    NavigationLink {
                        ThemeOverrideView()
                    } label: {
                        Label("皮肤与主题", systemImage: "paintbrush")
                    }
                }
            }
            .fileImporter(
                isPresented: $isImportingZip,
                allowedContentTypes: [.zip, .folder],
                allowsMultipleSelection: true
            ) { result in
                switch result {
                case .success(let urls):
                    importExternalItems(urls)
                case .failure(let err):
                    alertMessage = err.localizedDescription
                }
            }
            .sheet(item: $moveTargetSong) { song in
                NavigationStack {
                    List(repository.packlist.packs) { pack in
                        Button(pack.displayName) {
                            try? repository.moveSong(id: song.id, toPack: pack.id)
                            moveTargetSong = nil
                        }
                    }
                    .navigationTitle("移动《\(song.displayTitle)》到曲包")
                    .toolbar {
                        ToolbarItem(placement: .cancellationAction) {
                            Button("取消") { moveTargetSong = nil }
                        }
                    }
                }
            }
            .fullScreenCover(item: $activePracticeTarget) { target in
                PracticePlayerView(
                    song: target.song,
                    ratingClass: target.ratingClass,
                    chartFileURL: target.chartURL,
                    audioFileURL: target.audioURL
                )
            }
            .alert("提示", isPresented: Binding(get: { alertMessage != nil }, set: { if !$0 { alertMessage = nil } })) {
                Button("确定", role: .cancel) {}
            } message: {
                Text(alertMessage ?? "")
            }
        }
    }

    @ViewBuilder
    private func songRow(for song: SongEntry) -> some View {
        let side = ChartVisualSide.resolve(songSide: song.side, bgName: song.bg)
        let accentBorder: Color = side.isDarkTrackStyle
            ? Color(red: 0.64, green: 0.34, blue: 0.88)
            : Color(red: 0.42, green: 0.80, blue: 0.96)

        HStack(spacing: 12) {
            songJacketView(for: song, borderColor: accentBorder)

            VStack(alignment: .leading, spacing: 6) {
                HStack(alignment: .top) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(song.displayTitle)
                            .font(AppTypography.titleFont(size: 16))
                            .lineLimit(1)
                        Text("\(song.artist) · BPM \(song.bpm) · \(song.set)")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }

                    Spacer()

                    Menu {
                        Button("移动到其他曲包") { moveTargetSong = song }
                        Button("删除歌曲", role: .destructive) {
                            try? repository.deleteSong(id: song.id)
                        }
                    } label: {
                        Image(systemName: "ellipsis.circle")
                            .foregroundStyle(.secondary)
                    }
                }

                // Authentic Arcaea Difficulty Launch Pills
                HStack(spacing: 6) {
                    ForEach(song.difficulties, id: \.ratingClass) { diff in
                        Button {
                            launchPractice(song: song, ratingClass: diff.ratingClass)
                        } label: {
                            HStack(spacing: 3) {
                                Text(difficultyLabel(diff.ratingClass))
                                if diff.rating > 0 {
                                    Text("\(diff.rating)\(diff.ratingPlus ? "+" : "")")
                                }
                            }
                            .font(.system(size: 11, weight: .bold, design: .rounded))
                            .padding(.horizontal, 9)
                            .padding(.vertical, 5)
                            .background(difficultyColor(diff.ratingClass).opacity(0.24), in: Capsule())
                            .overlay(Capsule().stroke(difficultyColor(diff.ratingClass).opacity(0.85), lineWidth: 1))
                            .foregroundStyle(difficultyColor(diff.ratingClass))
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
        }
    }

    @ViewBuilder
    private func songJacketView(for song: SongEntry, borderColor: Color) -> some View {
        let dir = repository.songDirectory(for: song.id)
        #if canImport(UIKit)
        if let jacketURL = skinManager.resolveSongJacketURL(in: dir),
           let uiImg = UIImage(contentsOfFile: jacketURL.path) {
            Image(uiImage: uiImg)
                .resizable()
                .aspectRatio(contentMode: .fill)
                .frame(width: 60, height: 60)
                .clipShape(RoundedRectangle(cornerRadius: 8))
                .overlay(RoundedRectangle(cornerRadius: 8).stroke(borderColor.opacity(0.75), lineWidth: 1.5))
                .shadow(color: borderColor.opacity(0.25), radius: 4, y: 2)
        } else {
            placeholderJacket(borderColor: borderColor)
        }
        #else
        placeholderJacket(borderColor: borderColor)
        #endif
    }

    private func placeholderJacket(borderColor: Color) -> some View {
        RoundedRectangle(cornerRadius: 8)
            .fill(LinearGradient(colors: [borderColor.opacity(0.35), Color.black.opacity(0.6)], startPoint: .topLeading, endPoint: .bottomTrailing))
            .frame(width: 60, height: 60)
            .overlay(Image(systemName: "music.note").foregroundStyle(.white.opacity(0.75)))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(borderColor.opacity(0.65), lineWidth: 1))
    }

    private func importExternalItems(_ urls: [URL]) {
        var summaries: [String] = []
        var errors: [String] = []
        for url in urls {
            let accessed = url.startAccessingSecurityScopedResource()
            defer { if accessed { url.stopAccessingSecurityScopedResource() } }
            do {
                let report = try env.batchImporter.importExternalURL(
                    url,
                    fallbackPackID: selectedPackFilter
                )
                #if canImport(UIKit)
                if report.didCreatePack,
                   let createdPack = repository.packlist.packs.first(where: { $0.id == report.packID }) {
                    _ = env.packCovers.resetToDefaultCover(for: createdPack)
                }
                #endif
                summaries.append("曲包「\(report.packDisplayName)」：导入 \(report.importedSongs.count) 曲 / \(report.totalAFFCount) 份谱面")
            } catch {
                errors.append("\(url.lastPathComponent)：\(error.localizedDescription)")
            }
        }
        let combined = (summaries + errors).joined(separator: "\n")
        if !combined.isEmpty {
            alertMessage = combined
        }
    }

    private func scanSharedInbox() {
        do {
            let reports = try env.batchImporter.scanSharedInbox()
            if reports.isEmpty {
                alertMessage = "共享目录 Inbox 为空。请在「文件」App 中将曲包文件夹（如 - Rotaeno）或 .zip 放入 ArcPractice/ArcPracticeLibrary/Inbox 后重试。"
                return
            }
            #if canImport(UIKit)
            for report in reports where report.didCreatePack {
                if let pack = repository.packlist.packs.first(where: { $0.id == report.packID }) {
                    _ = env.packCovers.resetToDefaultCover(for: pack)
                }
            }
            #endif
            let totalSongs = reports.reduce(0) { $0 + $1.importedSongs.count }
            let totalAFFs = reports.reduce(0) { $0 + $1.totalAFFCount }
            alertMessage = "扫描入库完成：共 \(reports.count) 个曲包，\(totalSongs) 首曲目，\(totalAFFs) 份谱面。"
        } catch {
            alertMessage = error.localizedDescription
        }
    }

    private func launchPractice(song: SongEntry, ratingClass: Int) {
        let dir = repository.songDirectory(for: song.id)
        let chartURL = dir.appendingPathComponent("\(ratingClass).aff")
        let audioCandidates = ["base.ogg", "base.wav", "base.m4a", "base.mp3", "base.caf"]
        guard let audioURL = audioCandidates.map({ dir.appendingPathComponent($0) }).first(where: { FileManager.default.fileExists(atPath: $0.path) }) else {
            alertMessage = "未找到歌曲音频文件"
            return
        }
        guard FileManager.default.fileExists(atPath: chartURL.path) else {
            alertMessage = "未找到谱面文件 \(ratingClass).aff"
            return
        }
        ShutterAudioPlayer.shared.play(url: skinManager.assetURL("audio/song_confirm.wav"))
        activePracticeTarget = PracticeLaunchTarget(song: song, ratingClass: ratingClass, chartURL: chartURL, audioURL: audioURL)
    }

    private func difficultyLabel(_ ratingClass: Int) -> String {
        switch ratingClass {
        case 0: return "PST"
        case 1: return "PRS"
        case 2: return "FTR"
        case 3: return "BYD"
        case 4: return "ETR"
        default: return "DIFF \(ratingClass)"
        }
    }

    private func difficultyColor(_ ratingClass: Int) -> Color {
        switch ratingClass {
        case 0: return Color(red: 0.30, green: 0.78, blue: 0.96) // Past Cyan
        case 1: return Color(red: 0.42, green: 0.84, blue: 0.44) // Present Emerald
        case 2: return Color(red: 0.72, green: 0.44, blue: 0.96) // Future Purple
        case 3: return Color(red: 0.94, green: 0.24, blue: 0.38) // Beyond Crimson
        case 4: return Color(red: 0.62, green: 0.56, blue: 0.98) // Eternal Violet-Indigo
        default: return .gray
        }
    }
}
