using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ArcPractice.Library
{
    public readonly struct FailedSongImport
    {
        public string FolderName { get; }
        public string Reason { get; }

        public FailedSongImport(string folderName, string reason)
        {
            FolderName = folderName;
            Reason = reason;
        }
    }

    public sealed class BatchPackImportReport
    {
        public string PackId { get; }
        public string PackDisplayName { get; }
        public bool DidCreatePack { get; }
        public IReadOnlyList<ZipImportValidationReport> ImportedSongs { get; }
        public IReadOnlyList<FailedSongImport> FailedSongs { get; }

        public int TotalAffCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < ImportedSongs.Count; i++)
                    total += ImportedSongs[i].AffFiles.Count;
                return total;
            }
        }

        public BatchPackImportReport(
            string packId,
            string packDisplayName,
            bool didCreatePack,
            IReadOnlyList<ZipImportValidationReport> importedSongs,
            IReadOnlyList<FailedSongImport> failedSongs)
        {
            PackId = packId;
            PackDisplayName = packDisplayName;
            DidCreatePack = didCreatePack;
            ImportedSongs = importedSongs;
            FailedSongs = failedSongs;
        }
    }

    /// <summary>
    /// Imports external multi-song pack folders (e.g. "- Rotaeno/", "- Absolute Nihil/"),
    /// multi-song pack ZIPs, single-song folders/ZIPs, or items dropped into the shared Inbox/ directory.
    /// Commits an entire pack import under one atomic undo snapshot in LibraryRepository.
    /// </summary>
    public sealed class BatchPackImporter
    {
        public LibraryRepository Repository { get; }
        public IZipExtractor Extractor { get; }
        public HashSet<string> InstalledBackgroundNames { get; }
        public Func<HashSet<string>> DynamicBackgroundNamesProvider { get; }

        public BatchPackImporter(
            LibraryRepository repository,
            IZipExtractor extractor = null,
            IEnumerable<string> installedBackgroundNames = null,
            Func<HashSet<string>> dynamicBackgroundNamesProvider = null)
        {
            Repository = repository ?? throw new ArgumentNullException(nameof(repository));
            Extractor = extractor ?? new SystemZipExtractor();
            InstalledBackgroundNames = installedBackgroundNames != null
                ? new HashSet<string>(installedBackgroundNames, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(ZipChartImporter.DefaultBuiltInBackgrounds, StringComparer.OrdinalIgnoreCase);
            DynamicBackgroundNamesProvider = dynamicBackgroundNamesProvider;
        }

        public BatchPackImportReport ImportExternalPath(
            string path,
            string fallbackPackId = null,
            bool overrideExistingMetadata = false)
        {
            if (Directory.Exists(path))
                return ImportPackFolder(path, null, fallbackPackId, overrideExistingMetadata);
            if (File.Exists(path) && string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
                return ImportPackZip(path, fallbackPackId, overrideExistingMetadata);
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new LibraryException(LibraryErrorKind.NotFound, $"Item '{Path.GetFileName(path)}' not found.");
            throw new LibraryException(LibraryErrorKind.InvalidOperation, $"仅支持导入曲包文件夹或 .zip 压缩包：{Path.GetFileName(path)}");
        }

        public BatchPackImportReport ImportPackZip(
            string zipPath,
            string fallbackPackId = null,
            bool overrideExistingMetadata = false)
        {
            string stagingDir = Path.Combine(Path.GetTempPath(), "arc_pack_zip_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDir);
            try
            {
                Extractor.ExtractZip(zipPath, stagingDir);
                ZipChartImporter.VerifyNoPathTraversal(stagingDir);

                var topDirs = ZipChartImporter.GetVisibleDirectories(stagingDir);
                var topFiles = ZipChartImporter.GetVisibleFiles(stagingDir);

                string effectiveRoot;
                string suggestedPackName;
                if (topFiles.Count == 0 && topDirs.Count == 1)
                {
                    effectiveRoot = topDirs[0];
                    suggestedPackName = Path.GetFileName(topDirs[0]);
                }
                else
                {
                    effectiveRoot = stagingDir;
                    suggestedPackName = Path.GetFileNameWithoutExtension(zipPath);
                }

                return ImportPackFolder(effectiveRoot, suggestedPackName, fallbackPackId, overrideExistingMetadata);
            }
            finally
            {
                try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
            }
        }

        public BatchPackImportReport ImportPackFolder(
            string folderPath,
            string overridePackRawName = null,
            string fallbackPackId = null,
            bool overrideExistingMetadata = false)
        {
            var songFolders = DiscoverSongFolders(folderPath);
            if (songFolders.Count == 0)
                throw new ZipChartImportException(ZipChartImportErrorKind.MissingAffCharts, "No valid .aff chart folders found.");

            bool isSingleSongDirectFolder = songFolders.Count == 1
                && string.Equals(Path.GetFullPath(songFolders[0]), Path.GetFullPath(folderPath), StringComparison.OrdinalIgnoreCase);

            string rawPackName = !string.IsNullOrEmpty(overridePackRawName)
                ? overridePackRawName
                : Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            string derivedPackId;
            string derivedPackTitle;
            if (isSingleSongDirectFolder && !string.IsNullOrEmpty(fallbackPackId))
            {
                derivedPackId = fallbackPackId;
                var fbPack = Repository.Packlist.Packs.Find(p => string.Equals(p.Id, fallbackPackId, StringComparison.Ordinal));
                derivedPackTitle = fbPack != null ? fbPack.DisplayName : fallbackPackId;
            }
            else
            {
                var norm = NormalizePackName(rawPackName);
                derivedPackId = norm.id;
                derivedPackTitle = norm.displayName;
            }

            var existingPack = Repository.Packlist.Packs.Find(p => string.Equals(p.Id, derivedPackId, StringComparison.Ordinal));
            bool didCreatePack = existingPack == null;
            var targetPack = existingPack ?? new PackEntry(
                id: derivedPackId,
                nameLocalized: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["en"] = derivedPackTitle,
                    ["zh-Hans"] = derivedPackTitle
                },
                category: "default");

            var knownBackgrounds = new HashSet<string>(InstalledBackgroundNames, StringComparer.OrdinalIgnoreCase);
            var dynBgs = DynamicBackgroundNamesProvider?.Invoke();
            if (dynBgs != null) knownBackgrounds.UnionWith(dynBgs);

            var importedReports = new List<ZipImportValidationReport>();
            var failedSongs = new List<FailedSongImport>();
            var songsToUpsert = new List<SongEntry>();
            var createdPaths = new List<string>();

            for (int i = 0; i < songFolders.Count; i++)
            {
                string songDir = songFolders[i];
                string folderName = Path.GetFileName(songDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                try
                {
                    var (entry, report, newlyCreatedDir) = ZipChartImporter.ValidateAndStageSongFolder(
                        songDir,
                        folderName,
                        targetPack.Id,
                        targetPack.Category,
                        Repository,
                        knownBackgrounds,
                        overrideExistingMetadata,
                        humanizeFallbackTitle: true);

                    songsToUpsert.Add(entry);
                    importedReports.Add(report);
                    if (!string.IsNullOrEmpty(newlyCreatedDir))
                        createdPaths.Add(newlyCreatedDir);
                }
                catch (Exception ex)
                {
                    failedSongs.Add(new FailedSongImport(folderName, ex.Message));
                }
            }

            if (songsToUpsert.Count == 0)
            {
                string firstReason = failedSongs.Count > 0 ? failedSongs[0].Reason : "未找到有效谱面";
                throw new LibraryException(LibraryErrorKind.InvalidOperation, $"整包导入失败：{firstReason}");
            }

            var packsToUpsert = didCreatePack ? (IReadOnlyList<PackEntry>)new[] { targetPack } : Array.Empty<PackEntry>();
            string summary = $"导入曲包 {targetPack.DisplayName}（{songsToUpsert.Count} 曲）";
            Repository.ApplyBatchImport(packsToUpsert, songsToUpsert, createdPaths, summary);

            return new BatchPackImportReport(
                targetPack.Id,
                targetPack.DisplayName,
                didCreatePack,
                importedReports,
                failedSongs);
        }

        public List<BatchPackImportReport> ScanSharedInbox(
            IEnumerable<string> additionalInboxDirectories = null,
            bool overrideExistingMetadata = false)
        {
            var dirsToScan = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (additionalInboxDirectories != null)
            {
                foreach (string dir in additionalInboxDirectories)
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    string full = Path.GetFullPath(dir);
                    if (seen.Add(full) && Directory.Exists(full))
                        dirsToScan.Add(full);
                }
            }

            string repoInbox = Path.GetFullPath(Repository.InboxDirectory);
            if (seen.Add(repoInbox) && Directory.Exists(repoInbox))
                dirsToScan.Add(repoInbox);

            var reports = new List<BatchPackImportReport>();
            for (int i = 0; i < dirsToScan.Count; i++)
            {
                foreach (string subDir in ZipChartImporter.GetVisibleDirectories(dirsToScan[i]))
                    reports.Add(ImportExternalPath(subDir, overrideExistingMetadata: overrideExistingMetadata));

                foreach (string file in ZipChartImporter.GetVisibleFiles(dirsToScan[i]))
                {
                    if (string.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase))
                        reports.Add(ImportExternalPath(file, overrideExistingMetadata: overrideExistingMetadata));
                }
            }
            return reports;
        }

        /// <summary>
        /// Normalizes pack folder names such as "- Rotaeno" or "- Absolute Nihil"
        /// into clean display names ("Rotaeno", "Absolute Nihil") and stable IDs ("rotaeno", "absolute_nihil").
        /// </summary>
        public static (string id, string displayName) NormalizePackName(string rawName)
        {
            string display = (rawName ?? string.Empty).Trim();
            int start = 0;
            while (start < display.Length && (display[start] == '-' || display[start] == '_' || display[start] == ' '))
                start++;
            display = display.Substring(start).Trim();
            if (display.Length == 0)
                return ("imported_pack", "Imported Pack");

            string lower = display.ToLowerInvariant();
            var slug = new StringBuilder(lower.Length);
            bool prevUnderscore = false;
            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                if (char.IsLetterOrDigit(c))
                {
                    slug.Append(c);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore && slug.Length > 0)
                {
                    slug.Append('_');
                    prevUnderscore = true;
                }
            }
            string finalSlug = slug.ToString().Trim('_');
            if (finalSlug.Length == 0) finalSlug = "imported_pack";
            return (finalSlug, display);
        }

        private static List<string> DiscoverSongFolders(string root)
        {
            var files = ZipChartImporter.GetVisibleFiles(root);
            for (int i = 0; i < files.Count; i++)
            {
                if (string.Equals(Path.GetExtension(files[i]), ".aff", StringComparison.OrdinalIgnoreCase))
                    return new List<string> { root };
            }

            var discovered = new List<string>();
            var dirs = ZipChartImporter.GetVisibleDirectories(root);
            for (int i = 0; i < dirs.Count; i++)
            {
                string sub = dirs[i];
                var subFiles = ZipChartImporter.GetVisibleFiles(sub);
                bool hasAff = false;
                for (int j = 0; j < subFiles.Count; j++)
                {
                    if (string.Equals(Path.GetExtension(subFiles[j]), ".aff", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAff = true;
                        break;
                    }
                }
                if (hasAff)
                    discovered.Add(sub);
                else
                    discovered.AddRange(DiscoverSongFolders(sub));
            }
            discovered.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
            return discovered;
        }
    }
}
