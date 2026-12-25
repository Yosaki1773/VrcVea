using System;
using System.Collections.Generic;
using System.IO;

namespace ArcPractice.Library
{
    public enum LibraryErrorKind
    {
        DuplicateId,
        NotFound,
        NothingToUndo,
        InvalidOperation
    }

    public sealed class LibraryException : Exception
    {
        public LibraryErrorKind Kind { get; }

        public LibraryException(LibraryErrorKind kind, string message) : base(message)
        {
            Kind = kind;
        }
    }

    public readonly struct StagedDeletion
    {
        public string OriginalPath { get; }
        public string StagedPath { get; }
        public bool IsDirectory { get; }

        public StagedDeletion(string originalPath, string stagedPath, bool isDirectory)
        {
            OriginalPath = originalPath;
            StagedPath = stagedPath;
            IsDirectory = isDirectory;
        }
    }

    /// <summary>Snapshot captured immediately before every mutating library action for one-step atomic rollback.</summary>
    public sealed class LibraryUndoSnapshot
    {
        public string ActionSummary { get; }
        public SonglistDocument PreviousSonglist { get; }
        public PacklistDocument PreviousPacklist { get; }
        public IReadOnlyList<StagedDeletion> StagedDeletions { get; }
        public IReadOnlyList<string> CreatedPaths { get; }

        public LibraryUndoSnapshot(
            string actionSummary,
            SonglistDocument previousSonglist,
            PacklistDocument previousPacklist,
            IReadOnlyList<StagedDeletion> stagedDeletions,
            IReadOnlyList<string> createdPaths)
        {
            ActionSummary = actionSummary;
            PreviousSonglist = previousSonglist;
            PreviousPacklist = previousPacklist;
            StagedDeletions = stagedDeletions ?? Array.Empty<StagedDeletion>();
            CreatedPaths = createdPaths ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// Manages Songs, Packs, and Categories with atomic UTF-8 (no BOM) 4-space songlist/packlist persistence
    /// and single-step atomic rollback (UndoLastChange) covering both metadata and staged file moves/deletions.
    /// </summary>
    public sealed class LibraryRepository
    {
        public string RootDirectory { get; }
        public string SongsDirectory { get; }
        public string PackCoversDirectory { get; }
        public string BackgroundsDirectory { get; }
        public string InboxDirectory { get; }
        public string SonglistPath { get; }
        public string PacklistPath { get; }
        private readonly string _undoTrashDirectory;

        public SonglistDocument Songlist { get; private set; } = new SonglistDocument();
        public PacklistDocument Packlist { get; private set; } = new PacklistDocument();
        public LibraryUndoSnapshot LastUndoSnapshot { get; private set; }

        public bool CanUndoLastChange => LastUndoSnapshot != null;
        public string LastUndoDescription => LastUndoSnapshot?.ActionSummary;

        public event Action Changed;

        public LibraryRepository(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("Root directory must not be empty.", nameof(rootDirectory));

            RootDirectory = Path.GetFullPath(rootDirectory);
            SongsDirectory = Path.Combine(RootDirectory, "songs");
            PackCoversDirectory = Path.Combine(RootDirectory, "pack_covers");
            BackgroundsDirectory = Path.Combine(RootDirectory, "backgrounds");
            InboxDirectory = Path.Combine(RootDirectory, "Inbox");
            SonglistPath = Path.Combine(SongsDirectory, "songlist");
            PacklistPath = Path.Combine(SongsDirectory, "packlist");
            _undoTrashDirectory = Path.Combine(RootDirectory, ".undo_trash");

            EnsureBaseDirectories();
            LoadFromDisk();
        }

        public string GetSongDirectory(string songId) => Path.Combine(SongsDirectory, songId);

        public void LoadFromDisk()
        {
            if (File.Exists(SonglistPath))
                Songlist = SonglistDocument.Parse(File.ReadAllBytes(SonglistPath));
            else
                Songlist = new SonglistDocument();

            if (File.Exists(PacklistPath))
            {
                Packlist = PacklistDocument.Parse(File.ReadAllBytes(PacklistPath));
            }
            else
            {
                Packlist = new PacklistDocument(
                    packs: new List<PackEntry>
                    {
                        new PackEntry(
                            "base",
                            new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["en"] = "Default Pack",
                                ["zh-Hans"] = "默认曲包"
                            },
                            category: "default")
                    },
                    categories: new List<CategoryEntry>
                    {
                        new CategoryEntry("default", "默认分类", sortOrder: 0)
                    });
                SaveToDisk();
            }
        }

        public void SaveToDisk()
        {
            EnsureBaseDirectories();
            WriteFileAtomically(SonglistPath, Songlist.SerializeFourSpaceUtf8());
            WriteFileAtomically(PacklistPath, Packlist.SerializeFourSpaceUtf8());
            Changed?.Invoke();
        }

        // MARK: - Category CRUD

        public void CreateCategory(string id, string title)
        {
            if (Packlist.Categories.Exists(c => string.Equals(c.Id, id, StringComparison.Ordinal)))
                throw new LibraryException(LibraryErrorKind.DuplicateId, $"Duplicate identifier '{id}' already exists.");

            CaptureUndo($"新建分类 {title}");
            int maxOrder = -1;
            for (int i = 0; i < Packlist.Categories.Count; i++)
                if (Packlist.Categories[i].SortOrder > maxOrder) maxOrder = Packlist.Categories[i].SortOrder;

            Packlist.Categories.Add(new CategoryEntry(id, title, maxOrder + 1));
            SaveToDisk();
        }

        public void DeleteCategory(string id, string fallbackCategoryId = "default")
        {
            if (string.Equals(id, fallbackCategoryId, StringComparison.Ordinal))
                throw new LibraryException(LibraryErrorKind.InvalidOperation, "Cannot delete the default category.");

            int idx = Packlist.Categories.FindIndex(c => string.Equals(c.Id, id, StringComparison.Ordinal));
            if (idx < 0)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{id}' not found.");

            string title = Packlist.Categories[idx].Title;
            CaptureUndo($"删除分类 {title}");
            Packlist.Categories.RemoveAt(idx);
            for (int i = 0; i < Packlist.Packs.Count; i++)
                if (string.Equals(Packlist.Packs[i].Category, id, StringComparison.Ordinal))
                    Packlist.Packs[i].Category = fallbackCategoryId;
            for (int i = 0; i < Songlist.Songs.Count; i++)
                if (string.Equals(Songlist.Songs[i].Category, id, StringComparison.Ordinal))
                    Songlist.Songs[i].Category = fallbackCategoryId;
            SaveToDisk();
        }

        // MARK: - Pack CRUD

        public void CreatePack(PackEntry pack)
        {
            if (pack == null) throw new ArgumentNullException(nameof(pack));
            if (Packlist.Packs.Exists(p => string.Equals(p.Id, pack.Id, StringComparison.Ordinal)))
                throw new LibraryException(LibraryErrorKind.DuplicateId, $"Duplicate identifier '{pack.Id}' already exists.");

            CaptureUndo($"新建曲包 {pack.DisplayName}");
            Packlist.Packs.Add(pack.Clone());
            SaveToDisk();
        }

        public void UpdatePack(PackEntry updated)
        {
            if (updated == null) throw new ArgumentNullException(nameof(updated));
            int idx = Packlist.Packs.FindIndex(p => string.Equals(p.Id, updated.Id, StringComparison.Ordinal));
            if (idx < 0)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{updated.Id}' not found.");

            CaptureUndo($"更新曲包 {updated.DisplayName}");
            Packlist.Packs[idx] = updated.Clone();
            SaveToDisk();
        }

        public void MovePack(string id, string toCategoryId)
        {
            int idx = Packlist.Packs.FindIndex(p => string.Equals(p.Id, id, StringComparison.Ordinal));
            if (idx < 0)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{id}' not found.");

            CaptureUndo($"移动曲包 {Packlist.Packs[idx].DisplayName}");
            Packlist.Packs[idx].Category = toCategoryId;
            for (int i = 0; i < Songlist.Songs.Count; i++)
                if (string.Equals(Songlist.Songs[i].Set, id, StringComparison.Ordinal))
                    Songlist.Songs[i].Category = toCategoryId;
            SaveToDisk();
        }

        public void DeletePack(string id, string fallbackPackId = "base")
        {
            if (string.Equals(id, fallbackPackId, StringComparison.Ordinal))
                throw new LibraryException(LibraryErrorKind.InvalidOperation, "Cannot delete the default pack.");

            int idx = Packlist.Packs.FindIndex(p => string.Equals(p.Id, id, StringComparison.Ordinal));
            if (idx < 0)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{id}' not found.");

            var pack = Packlist.Packs[idx];
            var staged = new List<StagedDeletion>();
            if (!string.IsNullOrEmpty(pack.CustomCoverFileName))
            {
                string coverPath = Path.Combine(PackCoversDirectory, pack.CustomCoverFileName);
                var del = StageForUndoDeletion(coverPath);
                if (del.HasValue) staged.Add(del.Value);
            }

            CaptureUndo($"删除曲包 {pack.DisplayName}", staged);
            Packlist.Packs.RemoveAt(idx);
            for (int i = 0; i < Songlist.Songs.Count; i++)
                if (string.Equals(Songlist.Songs[i].Set, id, StringComparison.Ordinal))
                    Songlist.Songs[i].Set = fallbackPackId;
            SaveToDisk();
        }

        // MARK: - Song CRUD

        public void UpsertSong(SongEntry song, IReadOnlyList<string> createdPaths = null, string actionSummary = null)
        {
            if (song == null) throw new ArgumentNullException(nameof(song));
            CaptureUndo(actionSummary ?? $"保存歌曲 {song.DisplayTitle}", createdPaths: createdPaths);
            int idx = Songlist.Songs.FindIndex(s => string.Equals(s.Id, song.Id, StringComparison.Ordinal));
            if (idx >= 0) Songlist.Songs[idx] = song.Clone();
            else Songlist.Songs.Add(song.Clone());
            SaveToDisk();
        }

        /// <summary>Commits a multi-song batch import under a single atomic undo snapshot.</summary>
        public void ApplyBatchImport(
            IReadOnlyList<PackEntry> packsToUpsert,
            IReadOnlyList<SongEntry> songsToUpsert,
            IReadOnlyList<string> createdPaths,
            string actionSummary)
        {
            CaptureUndo(actionSummary, createdPaths: createdPaths);
            if (packsToUpsert != null)
            {
                for (int i = 0; i < packsToUpsert.Count; i++)
                {
                    var pack = packsToUpsert[i];
                    int idx = Packlist.Packs.FindIndex(p => string.Equals(p.Id, pack.Id, StringComparison.Ordinal));
                    if (idx >= 0) Packlist.Packs[idx] = pack.Clone();
                    else Packlist.Packs.Add(pack.Clone());
                }
            }
            if (songsToUpsert != null)
            {
                for (int i = 0; i < songsToUpsert.Count; i++)
                {
                    var song = songsToUpsert[i];
                    int idx = Songlist.Songs.FindIndex(s => string.Equals(s.Id, song.Id, StringComparison.Ordinal));
                    if (idx >= 0) Songlist.Songs[idx] = song.Clone();
                    else Songlist.Songs.Add(song.Clone());
                }
            }
            SaveToDisk();
        }

        public void MoveSong(string id, string toPackId, string toCategoryId = null)
        {
            int idx = Songlist.Songs.FindIndex(s => string.Equals(s.Id, id, StringComparison.Ordinal));
            if (idx < 0)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{id}' not found.");

            CaptureUndo($"移动歌曲 {Songlist.Songs[idx].DisplayTitle}");
            Songlist.Songs[idx].Set = toPackId;
            if (!string.IsNullOrEmpty(toCategoryId))
            {
                Songlist.Songs[idx].Category = toCategoryId;
            }
            else
            {
                var pack = Packlist.Packs.Find(p => string.Equals(p.Id, toPackId, StringComparison.Ordinal));
                if (pack != null) Songlist.Songs[idx].Category = pack.Category;
            }
            SaveToDisk();
        }

        public void DeleteSong(string id, bool deleteAssetFolder = true)
        {
            int idx = Songlist.Songs.FindIndex(s => string.Equals(s.Id, id, StringComparison.Ordinal));
            if (idx < 0)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{id}' not found.");

            var song = Songlist.Songs[idx];
            var staged = new List<StagedDeletion>();
            if (deleteAssetFolder)
            {
                var del = StageForUndoDeletion(GetSongDirectory(id));
                if (del.HasValue) staged.Add(del.Value);
            }

            CaptureUndo($"删除歌曲 {song.DisplayTitle}", staged);
            Songlist.Songs.RemoveAt(idx);
            SaveToDisk();
        }

        public bool TogglePinSong(string id)
        {
            int idx = Songlist.Songs.FindIndex(s => string.Equals(s.Id, id, StringComparison.Ordinal));
            if (idx < 0)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{id}' not found.");

            var song = Songlist.Songs[idx];
            bool nextPinned = !song.IsPinned;
            CaptureUndo(nextPinned ? $"置顶歌曲 {song.DisplayTitle}" : $"取消置顶 {song.DisplayTitle}");
            song.IsPinned = nextPinned;
            SaveToDisk();
            return nextPinned;
        }

        // MARK: - Single-Step Undo

        public void UndoLastChange()
        {
            if (LastUndoSnapshot == null)
                throw new LibraryException(LibraryErrorKind.NothingToUndo, "There is no recent change to undo.");

            var snapshot = LastUndoSnapshot;

            for (int i = 0; i < snapshot.CreatedPaths.Count; i++)
                SafeDeletePath(snapshot.CreatedPaths[i]);

            for (int i = 0; i < snapshot.StagedDeletions.Count; i++)
            {
                var del = snapshot.StagedDeletions[i];
                if (del.IsDirectory && Directory.Exists(del.StagedPath))
                {
                    SafeDeletePath(del.OriginalPath);
                    string parent = Path.GetDirectoryName(del.OriginalPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    Directory.Move(del.StagedPath, del.OriginalPath);
                }
                else if (!del.IsDirectory && File.Exists(del.StagedPath))
                {
                    SafeDeletePath(del.OriginalPath);
                    string parent = Path.GetDirectoryName(del.OriginalPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    File.Move(del.StagedPath, del.OriginalPath);
                }
            }

            Songlist = snapshot.PreviousSonglist;
            Packlist = snapshot.PreviousPacklist;
            LastUndoSnapshot = null;
            SaveToDisk();
        }

        private void CaptureUndo(
            string summary,
            IReadOnlyList<StagedDeletion> stagedDeletions = null,
            IReadOnlyList<string> createdPaths = null)
        {
            if (LastUndoSnapshot != null)
            {
                for (int i = 0; i < LastUndoSnapshot.StagedDeletions.Count; i++)
                    SafeDeletePath(LastUndoSnapshot.StagedDeletions[i].StagedPath);
            }

            LastUndoSnapshot = new LibraryUndoSnapshot(
                summary,
                Songlist.Clone(),
                Packlist.Clone(),
                stagedDeletions ?? Array.Empty<StagedDeletion>(),
                createdPaths ?? Array.Empty<string>());
        }

        private StagedDeletion? StageForUndoDeletion(string path)
        {
            bool isDir = Directory.Exists(path);
            bool isFile = !isDir && File.Exists(path);
            if (!isDir && !isFile) return null;

            Directory.CreateDirectory(_undoTrashDirectory);
            string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string stagedPath = Path.Combine(_undoTrashDirectory, $"{Guid.NewGuid():N}_{name}");
            if (isDir) Directory.Move(path, stagedPath);
            else File.Move(path, stagedPath);
            return new StagedDeletion(path, stagedPath, isDir);
        }

        private void EnsureBaseDirectories()
        {
            Directory.CreateDirectory(RootDirectory);
            Directory.CreateDirectory(SongsDirectory);
            Directory.CreateDirectory(PackCoversDirectory);
            Directory.CreateDirectory(BackgroundsDirectory);
            Directory.CreateDirectory(InboxDirectory);
        }

        private static void WriteFileAtomically(string path, byte[] bytes)
        {
            string tempPath = path + ".tmp_" + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tempPath, bytes);
            if (File.Exists(path))
                File.Delete(path);
            File.Move(tempPath, path);
        }

        private static void SafeDeletePath(string path)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }
}
