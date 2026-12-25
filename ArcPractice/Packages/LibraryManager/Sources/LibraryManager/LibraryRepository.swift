import Foundation
import Combine

public enum LibraryError: Error, LocalizedError, Sendable {
    case duplicateID(String)
    case notFound(String)
    case nothingToUndo
    case invalidOperation(String)

    public var errorDescription: String? {
        switch self {
        case .duplicateID(let id): return "Duplicate identifier '\(id)' already exists."
        case .notFound(let id): return "Item '\(id)' not found."
        case .nothingToUndo: return "There is no recent change to undo."
        case .invalidOperation(let msg): return msg
        }
    }
}

/// Snapshot captured immediately before every mutating library action so the last change can be rolled back atomically.
public struct LibraryUndoSnapshot: Equatable, Sendable {
    public let actionSummary: String
    public let previousSonglist: SonglistDocument
    public let previousPacklist: PacklistDocument
    /// Pairs of `(originalURL, stagedTrashURL)` for soft-deleted song folders or cover files.
    public let stagedDeletions: [(originalPath: String, stagedPath: String)]
    /// Newly created directories/files that should be removed if undone.
    public let createdPaths: [String]

    public static func == (lhs: LibraryUndoSnapshot, rhs: LibraryUndoSnapshot) -> Bool {
        lhs.actionSummary == rhs.actionSummary &&
        lhs.previousSonglist == rhs.previousSonglist &&
        lhs.previousPacklist == rhs.previousPacklist &&
        lhs.createdPaths == rhs.createdPaths &&
        lhs.stagedDeletions.count == rhs.stagedDeletions.count
    }
}

/// Manages Songs, Packs, and Categories with atomic UTF-8 4-space `songlist`/`packlist` persistence
/// and one-step rollback (`undoLastChange`) covering both metadata and staged file moves/deletions.
public final class LibraryRepository: ObservableObject {
    public let rootDirectory: URL
    public let songsDirectory: URL
    public let packCoversDirectory: URL
    public let backgroundsDirectory: URL
    public let inboxDirectory: URL
    public let songlistURL: URL
    public let packlistURL: URL
    private let undoTrashDirectory: URL

    @Published public private(set) var songlist: SonglistDocument = SonglistDocument()
    @Published public private(set) var packlist: PacklistDocument = PacklistDocument()
    @Published public private(set) var lastUndoSnapshot: LibraryUndoSnapshot?

    private let fileManager = FileManager.default

    public var canUndoLastChange: Bool {
        lastUndoSnapshot != nil
    }

    public var lastUndoDescription: String? {
        lastUndoSnapshot?.actionSummary
    }

    public init(rootDirectory: URL) throws {
        self.rootDirectory = rootDirectory
        self.songsDirectory = rootDirectory.appendingPathComponent("songs", isDirectory: true)
        self.packCoversDirectory = rootDirectory.appendingPathComponent("pack_covers", isDirectory: true)
        self.backgroundsDirectory = rootDirectory.appendingPathComponent("backgrounds", isDirectory: true)
        self.inboxDirectory = rootDirectory.appendingPathComponent("Inbox", isDirectory: true)
        self.songlistURL = songsDirectory.appendingPathComponent("songlist")
        self.packlistURL = songsDirectory.appendingPathComponent("packlist")
        self.undoTrashDirectory = rootDirectory.appendingPathComponent(".undo_trash", isDirectory: true)

        try ensureBaseDirectories()
        try loadFromDisk()
    }

    public func songDirectory(for songID: String) -> URL {
        songsDirectory.appendingPathComponent(songID, isDirectory: true)
    }

    // MARK: - Persistence (UTF-8 + 4-Space Indentation)

    public func loadFromDisk() throws {
        if fileManager.fileExists(atPath: songlistURL.path) {
            let data = try Data(contentsOf: songlistURL)
            songlist = try SonglistDocument.parse(data: data)
        } else {
            songlist = SonglistDocument(songs: [])
        }

        if fileManager.fileExists(atPath: packlistURL.path) {
            let data = try Data(contentsOf: packlistURL)
            packlist = try PacklistDocument.parse(data: data)
        } else {
            packlist = PacklistDocument(
                packs: [PackEntry(id: "base", nameLocalized: ["en": "Default Pack", "zh-Hans": "默认曲包"], category: "default")],
                categories: [CategoryEntry(id: "default", title: "默认分类", sortOrder: 0)]
            )
            try saveToDisk()
        }
    }

    public func saveToDisk() throws {
        try ensureBaseDirectories()
        try songlist.serializeFourSpaceUTF8().write(to: songlistURL, options: .atomic)
        try packlist.serializeFourSpaceUTF8().write(to: packlistURL, options: .atomic)
    }

    // MARK: - Category CRUD

    public func createCategory(id: String, title: String) throws {
        guard !packlist.categories.contains(where: { $0.id == id }) else {
            throw LibraryError.duplicateID(id)
        }
        captureUndo(summary: "新建分类 \(title)")
        let nextOrder = (packlist.categories.map(\.sortOrder).max() ?? -1) + 1
        packlist.categories.append(CategoryEntry(id: id, title: title, sortOrder: nextOrder))
        try saveToDisk()
    }

    public func deleteCategory(id: String, fallbackCategoryID: String = "default") throws {
        guard id != fallbackCategoryID else {
            throw LibraryError.invalidOperation("Cannot delete the default category.")
        }
        guard let idx = packlist.categories.firstIndex(where: { $0.id == id }) else {
            throw LibraryError.notFound(id)
        }
        let title = packlist.categories[idx].title
        captureUndo(summary: "删除分类 \(title)")
        packlist.categories.remove(at: idx)
        for i in packlist.packs.indices where packlist.packs[i].category == id {
            packlist.packs[i].category = fallbackCategoryID
        }
        for i in songlist.songs.indices where songlist.songs[i].category == id {
            songlist.songs[i].category = fallbackCategoryID
        }
        try saveToDisk()
    }

    // MARK: - Pack CRUD

    public func createPack(_ pack: PackEntry) throws {
        guard !packlist.packs.contains(where: { $0.id == pack.id }) else {
            throw LibraryError.duplicateID(pack.id)
        }
        captureUndo(summary: "新建曲包 \(pack.displayName)")
        packlist.packs.append(pack)
        try saveToDisk()
    }

    public func updatePack(_ updated: PackEntry) throws {
        guard let idx = packlist.packs.firstIndex(where: { $0.id == updated.id }) else {
            throw LibraryError.notFound(updated.id)
        }
        captureUndo(summary: "更新曲包 \(updated.displayName)")
        packlist.packs[idx] = updated
        try saveToDisk()
    }

    public func movePack(id: String, toCategory categoryID: String) throws {
        guard let idx = packlist.packs.firstIndex(where: { $0.id == id }) else {
            throw LibraryError.notFound(id)
        }
        captureUndo(summary: "移动曲包 \(packlist.packs[idx].displayName)")
        packlist.packs[idx].category = categoryID
        for i in songlist.songs.indices where songlist.songs[i].set == id {
            songlist.songs[i].category = categoryID
        }
        try saveToDisk()
    }

    public func deletePack(id: String, fallbackPackID: String = "base") throws {
        guard id != fallbackPackID else {
            throw LibraryError.invalidOperation("Cannot delete the default pack.")
        }
        guard let idx = packlist.packs.firstIndex(where: { $0.id == id }) else {
            throw LibraryError.notFound(id)
        }
        let pack = packlist.packs[idx]
        var staged: [(String, String)] = []
        if let coverName = pack.customCoverFileName {
            let coverURL = packCoversDirectory.appendingPathComponent(coverName)
            if let stagedPath = try stageForUndoDeletion(coverURL) {
                staged.append((coverURL.path, stagedPath))
            }
        }
        captureUndo(summary: "删除曲包 \(pack.displayName)", stagedDeletions: staged)
        packlist.packs.remove(at: idx)
        for i in songlist.songs.indices where songlist.songs[i].set == id {
            songlist.songs[i].set = fallbackPackID
        }
        try saveToDisk()
    }

    // MARK: - Song CRUD

    public func upsertSong(_ song: SongEntry, createdPaths: [String] = [], actionSummary: String? = nil) throws {
        captureUndo(summary: actionSummary ?? "保存歌曲 \(song.displayTitle)", createdPaths: createdPaths)
        if let idx = songlist.songs.firstIndex(where: { $0.id == song.id }) {
            songlist.songs[idx] = song
        } else {
            songlist.songs.append(song)
        }
        try saveToDisk()
    }

    /// Commits a batch import (multiple packs and songs) under one atomic undo snapshot so the entire
    /// pack import can be rolled back in a single step. Safe to invoke from background import tasks.
    public func applyBatchImport(
        packsToUpsert: [PackEntry],
        songsToUpsert: [SongEntry],
        createdPaths: [String],
        actionSummary: String
    ) throws {
        let performCommit: () throws -> Void = {
            self.captureUndo(summary: actionSummary, createdPaths: createdPaths)
            for pack in packsToUpsert {
                if let idx = self.packlist.packs.firstIndex(where: { $0.id == pack.id }) {
                    self.packlist.packs[idx] = pack
                } else {
                    self.packlist.packs.append(pack)
                }
            }
            for song in songsToUpsert {
                if let idx = self.songlist.songs.firstIndex(where: { $0.id == song.id }) {
                    self.songlist.songs[idx] = song
                } else {
                    self.songlist.songs.append(song)
                }
            }
            try self.saveToDisk()
        }
        if Thread.isMainThread {
            try performCommit()
        } else {
            try DispatchQueue.main.sync(execute: performCommit)
        }
    }

    public func moveSong(id: String, toPack packID: String, toCategory categoryID: String? = nil) throws {
        guard let idx = songlist.songs.firstIndex(where: { $0.id == id }) else {
            throw LibraryError.notFound(id)
        }
        captureUndo(summary: "移动歌曲 \(songlist.songs[idx].displayTitle)")
        songlist.songs[idx].set = packID
        if let cat = categoryID {
            songlist.songs[idx].category = cat
        } else if let pack = packlist.packs.first(where: { $0.id == packID }) {
            songlist.songs[idx].category = pack.category
        }
        try saveToDisk()
    }

    public func deleteSong(id: String, deleteAssetFolder: Bool = true) throws {
        guard let idx = songlist.songs.firstIndex(where: { $0.id == id }) else {
            throw LibraryError.notFound(id)
        }
        let song = songlist.songs[idx]
        var staged: [(String, String)] = []
        if deleteAssetFolder {
            let folderURL = songDirectory(for: id)
            if let stagedPath = try stageForUndoDeletion(folderURL) {
                staged.append((folderURL.path, stagedPath))
            }
        }
        captureUndo(summary: "删除歌曲 \(song.displayTitle)", stagedDeletions: staged)
        songlist.songs.remove(at: idx)
        try saveToDisk()
    }

    // MARK: - Undo Last Modification

    public func undoLastChange() throws {
        guard let snapshot = lastUndoSnapshot else {
            throw LibraryError.nothingToUndo
        }

        // Remove newly created files/folders from the undone operation
        for path in snapshot.createdPaths {
            try? fileManager.removeItem(atPath: path)
        }

        // Restore any soft-deleted folders/files from `.undo_trash`
        for (originalPath, stagedPath) in snapshot.stagedDeletions {
            let origURL = URL(fileURLWithPath: originalPath)
            let stagedURL = URL(fileURLWithPath: stagedPath)
            if fileManager.fileExists(atPath: stagedURL.path) {
                try? fileManager.removeItem(at: origURL)
                try fileManager.createDirectory(at: origURL.deletingLastPathComponent(), withIntermediateDirectories: true)
                try fileManager.moveItem(at: stagedURL, to: origURL)
            }
        }

        songlist = snapshot.previousSonglist
        packlist = snapshot.previousPacklist
        lastUndoSnapshot = nil
        try saveToDisk()
    }

    // MARK: - Internal Staging Helpers

    private func captureUndo(
        summary: String,
        stagedDeletions: [(String, String)] = [],
        createdPaths: [String] = []
    ) {
        // Clear previous undo trash before recording the new single-step snapshot
        if let old = lastUndoSnapshot {
            for (_, stagedPath) in old.stagedDeletions {
                try? fileManager.removeItem(atPath: stagedPath)
            }
        }
        lastUndoSnapshot = LibraryUndoSnapshot(
            actionSummary: summary,
            previousSonglist: songlist,
            previousPacklist: packlist,
            stagedDeletions: stagedDeletions,
            createdPaths: createdPaths
        )
    }

    private func stageForUndoDeletion(_ url: URL) throws -> String? {
        guard fileManager.fileExists(atPath: url.path) else { return nil }
        try fileManager.createDirectory(at: undoTrashDirectory, withIntermediateDirectories: true)
        let stagedURL = undoTrashDirectory.appendingPathComponent("\(UUID().uuidString)_\(url.lastPathComponent)")
        try fileManager.moveItem(at: url, to: stagedURL)
        return stagedURL.path
    }

    private func ensureBaseDirectories() throws {
        for dir in [rootDirectory, songsDirectory, packCoversDirectory, backgroundsDirectory, inboxDirectory] {
            if !fileManager.fileExists(atPath: dir.path) {
                try fileManager.createDirectory(at: dir, withIntermediateDirectories: true)
            }
        }
    }
}
