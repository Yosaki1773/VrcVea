using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using ArcPractice.Chart;

namespace ArcPractice.Library
{
    public interface IZipExtractor
    {
        void ExtractZip(string archivePath, string destinationDirectory);
    }

    /// <summary>Built-in System.IO.Compression ZIP extractor with strict Zip-Slip path traversal defense.</summary>
    public sealed class SystemZipExtractor : IZipExtractor
    {
        public void ExtractZip(string archivePath, string destinationDirectory)
        {
            if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
                throw new FileNotFoundException("ZIP archive not found.", archivePath);

            string canonicalRoot = Path.GetFullPath(destinationDirectory);
            if (!canonicalRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                canonicalRoot += Path.DirectorySeparatorChar;
            Directory.CreateDirectory(canonicalRoot);

            using (var archive = ZipFile.OpenRead(archivePath))
            {
                foreach (var entry in archive.Entries)
                {
                    string rawName = entry.FullName.Replace('\\', '/');
                    if (string.IsNullOrEmpty(rawName)) continue;

                    if (rawName.StartsWith("/", StringComparison.Ordinal)
                        || rawName.Contains("../", StringComparison.Ordinal)
                        || rawName == "..")
                    {
                        throw new ZipChartImportException(
                            ZipChartImportErrorKind.UnsafeArchivePath,
                            $"Blocked unsafe ZIP entry path: {entry.FullName}");
                    }

                    string destPath = Path.GetFullPath(Path.Combine(canonicalRoot, rawName));
                    if (!destPath.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ZipChartImportException(
                            ZipChartImportErrorKind.UnsafeArchivePath,
                            $"Blocked unsafe ZIP entry path: {entry.FullName}");
                    }

                    if (rawName.EndsWith("/", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(destPath);
                        continue;
                    }

                    string parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }
        }
    }

    public sealed class ZipImportValidationReport
    {
        public string SongId { get; }
        public IReadOnlyList<string> AffFiles { get; }
        public string AudioFile { get; }
        public IReadOnlyList<string> JacketFiles { get; }
        public string BackgroundName { get; }
        public bool PreservedExistingMetadata { get; }
        public IReadOnlyList<string> Warnings { get; }

        public ZipImportValidationReport(
            string songId,
            IReadOnlyList<string> affFiles,
            string audioFile,
            IReadOnlyList<string> jacketFiles,
            string backgroundName,
            bool preservedExistingMetadata,
            IReadOnlyList<string> warnings)
        {
            SongId = songId;
            AffFiles = affFiles;
            AudioFile = audioFile;
            JacketFiles = jacketFiles;
            BackgroundName = backgroundName;
            PreservedExistingMetadata = preservedExistingMetadata;
            Warnings = warnings;
        }
    }

    public enum ZipChartImportErrorKind
    {
        UnsafeArchivePath,
        MissingAffCharts,
        InvalidAffChart,
        MissingAudioFile,
        InvalidAudioFile,
        MissingJacketImage,
        InvalidJacketImage,
        InvalidBackgroundName
    }

    public sealed class ZipChartImportException : Exception
    {
        public ZipChartImportErrorKind Kind { get; }

        public ZipChartImportException(ZipChartImportErrorKind kind, string message, Exception inner = null)
            : base(message, inner)
        {
            Kind = kind;
        }
    }

    /// <summary>
    /// Validates and imports single-song chart ZIP archives into LibraryRepository.
    /// Preserves existing title/artist/metadata when re-importing an already-present song,
    /// and matches built-in background catalogs by song ID / suffix when no songlist is bundled.
    /// </summary>
    public sealed class ZipChartImporter
    {
        public static readonly HashSet<string> DefaultBuiltInBackgrounds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "base_light", "base_conflict", "single_light", "single_conflict",
            "vs_light", "vs_conflict", "nihil", "nihil_light", "nihil_conflict",
            "alterego", "vulcanus", "arcahv",
            "rotaeno_light", "rotaeno_conflict", "finale_light", "finale_conflict", "epilogue"
        };

        public LibraryRepository Repository { get; }
        public IZipExtractor Extractor { get; }
        public HashSet<string> InstalledBackgroundNames { get; }
        public Func<HashSet<string>> DynamicBackgroundNamesProvider { get; }

        public ZipChartImporter(
            LibraryRepository repository,
            IZipExtractor extractor = null,
            IEnumerable<string> installedBackgroundNames = null,
            Func<HashSet<string>> dynamicBackgroundNamesProvider = null)
        {
            Repository = repository ?? throw new ArgumentNullException(nameof(repository));
            Extractor = extractor ?? new SystemZipExtractor();
            InstalledBackgroundNames = installedBackgroundNames != null
                ? new HashSet<string>(installedBackgroundNames, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(DefaultBuiltInBackgrounds, StringComparer.OrdinalIgnoreCase);
            DynamicBackgroundNamesProvider = dynamicBackgroundNamesProvider;
        }

        public ZipImportValidationReport ImportArchive(
            string zipPath,
            string targetPackId = "base",
            bool overrideExistingMetadata = false)
        {
            string stagingDir = Path.Combine(Path.GetTempPath(), "arc_zip_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDir);
            try
            {
                Extractor.ExtractZip(zipPath, stagingDir);
                VerifyNoPathTraversal(stagingDir);

                string chartRoot = ResolveChartRootDirectory(stagingDir);
                string fallbackName = !string.Equals(Path.GetFullPath(chartRoot), Path.GetFullPath(stagingDir), StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileName(chartRoot)
                    : Path.GetFileNameWithoutExtension(zipPath);

                var pack = Repository.Packlist.Packs.Find(p => string.Equals(p.Id, targetPackId, StringComparison.Ordinal));
                string categoryId = pack != null ? pack.Category : "default";

                var (entry, report, newlyCreatedDir) = ValidateAndStageSongFolder(
                    chartRoot,
                    fallbackName,
                    targetPackId,
                    categoryId,
                    Repository,
                    GetAllKnownBackgrounds(),
                    overrideExistingMetadata,
                    humanizeFallbackTitle: false);

                var createdPaths = string.IsNullOrEmpty(newlyCreatedDir)
                    ? (IReadOnlyList<string>)Array.Empty<string>()
                    : new[] { newlyCreatedDir };

                Repository.UpsertSong(
                    entry,
                    createdPaths: createdPaths,
                    actionSummary: report.PreservedExistingMetadata
                        ? $"更新谱面 {entry.DisplayTitle}"
                        : $"导入谱面 {entry.DisplayTitle}");

                return report;
            }
            finally
            {
                try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
            }
        }

        internal HashSet<string> GetAllKnownBackgrounds()
        {
            var all = new HashSet<string>(InstalledBackgroundNames, StringComparer.OrdinalIgnoreCase);
            var dyn = DynamicBackgroundNamesProvider?.Invoke();
            if (dyn != null) all.UnionWith(dyn);
            return all;
        }

        /// <summary>
        /// Matches a background name when importing without songlist metadata:
        /// 1. Exact song ID match in known backgrounds (e.g. "vulcanus", "arcahv")
        /// 2. Underscore suffix match (e.g. "rotaeno_vulcanus" -> "vulcanus", "nihil_alterego" -> "alterego")
        /// 3. Pack default background (e.g. "{packId}_light" / "{packId}_conflict" / "{packId}")
        /// 4. Fallback "base_light"
        /// </summary>
        public static string MatchBuiltInBackgroundName(
            string songId,
            string packId,
            HashSet<string> knownBackgrounds)
        {
            if (knownBackgrounds != null && knownBackgrounds.Count > 0)
            {
                if (TryFindExactIgnoringCase(knownBackgrounds, songId, out var exact))
                    return exact;

                int underscore = songId.IndexOf('_');
                while (underscore >= 0 && underscore + 1 < songId.Length)
                {
                    string suffix = songId.Substring(underscore + 1);
                    if (TryFindExactIgnoringCase(knownBackgrounds, suffix, out var matchedSuffix))
                        return matchedSuffix;
                    underscore = songId.IndexOf('_', underscore + 1);
                }

                if (!string.IsNullOrEmpty(packId))
                {
                    if (TryFindExactIgnoringCase(knownBackgrounds, packId, out var packExact))
                        return packExact;
                    if (TryFindExactIgnoringCase(knownBackgrounds, packId + "_light", out var packLight))
                        return packLight;
                    if (TryFindExactIgnoringCase(knownBackgrounds, packId + "_conflict", out var packConflict))
                        return packConflict;
                }
            }
            return "base_light";
        }

        private static bool TryFindExactIgnoringCase(HashSet<string> set, string candidate, out string matched)
        {
            if (!string.IsNullOrEmpty(candidate) && set.Contains(candidate))
            {
                foreach (var item in set)
                {
                    if (string.Equals(item, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = item;
                        return true;
                    }
                }
            }
            matched = null;
            return false;
        }

        internal static (SongEntry entry, ZipImportValidationReport report, string newlyCreatedDir) ValidateAndStageSongFolder(
            string songDir,
            string fallbackFolderName,
            string targetPackId,
            string targetCategoryId,
            LibraryRepository repository,
            HashSet<string> knownBackgrounds,
            bool overrideExistingMetadata,
            bool humanizeFallbackTitle)
        {
            var candidateFiles = GetVisibleFiles(songDir);
            var filesByLowerName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < candidateFiles.Count; i++)
                filesByLowerName[Path.GetFileName(candidateFiles[i])] = candidateFiles[i];

            var bundledSong = ParseBundledSongMetadata(songDir);
            string songId = SanitizeIdentifier(bundledSong != null ? bundledSong.Id : fallbackFolderName);

            // 1. Validate all .aff charts
            var affFiles = new List<string>();
            for (int i = 0; i < candidateFiles.Count; i++)
            {
                if (string.Equals(Path.GetExtension(candidateFiles[i]), ".aff", StringComparison.OrdinalIgnoreCase))
                    affFiles.Add(candidateFiles[i]);
            }
            affFiles.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
            if (affFiles.Count == 0)
            {
                throw new ZipChartImportException(
                    ZipChartImportErrorKind.MissingAffCharts,
                    "Archive contains no valid .aff chart files.");
            }

            var parser = new AffParser(new AffParserOptions(strictMode: true));
            double parsedBpmBase = 120.0;
            var detectedDifficulties = new List<DifficultyEntry>(affFiles.Count);

            for (int i = 0; i < affFiles.Count; i++)
            {
                string affPath = affFiles[i];
                try
                {
                    var doc = parser.ParseFile(affPath);
                    if (doc.BaseTimingGroup.Timings.Count > 0 && doc.BaseTimingGroup.Timings[0].Bpm > 0.0)
                        parsedBpmBase = doc.BaseTimingGroup.Timings[0].Bpm;

                    string stem = Path.GetFileNameWithoutExtension(affPath);
                    int ratingClass = int.TryParse(stem, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rc) ? rc : 2;
                    detectedDifficulties.Add(new DifficultyEntry(ratingClass));
                }
                catch (Exception ex)
                {
                    throw new ZipChartImportException(
                        ZipChartImportErrorKind.InvalidAffChart,
                        $"Chart '{Path.GetFileName(affPath)}' failed AFF validation: {ex.Message}",
                        ex);
                }
            }

            // 2. Validate audio file
            string[] preferredAudioNames = { "base.ogg", "base.wav", "base.m4a", "base.mp3", "base.caf" };
            string validAudioPath = null;
            for (int i = 0; i < preferredAudioNames.Length; i++)
            {
                if (filesByLowerName.TryGetValue(preferredAudioNames[i], out validAudioPath))
                    break;
            }
            if (validAudioPath == null)
            {
                for (int i = 0; i < candidateFiles.Count; i++)
                {
                    if (AudioContainerInspector.DetectFormat(candidateFiles[i]) != AudioContainerFormat.Unknown)
                    {
                        validAudioPath = candidateFiles[i];
                        break;
                    }
                }
            }
            if (validAudioPath == null)
            {
                throw new ZipChartImportException(
                    ZipChartImportErrorKind.MissingAudioFile,
                    "Missing music file (base.ogg / base.wav / base.mp3 / base.m4a).");
            }
            ValidateAudioFile(validAudioPath);

            // 3. Validate jacket image(s)
            string[] preferredJackets = { "1080_base.jpg", "1080_base_256.jpg", "base.jpg", "base_256.jpg", "base.png", "1080_base.png" };
            var jacketPaths = new List<string>();
            for (int i = 0; i < preferredJackets.Length; i++)
            {
                if (filesByLowerName.TryGetValue(preferredJackets[i], out var jPath))
                    jacketPaths.Add(jPath);
            }
            if (jacketPaths.Count == 0)
            {
                throw new ZipChartImportException(
                    ZipChartImportErrorKind.MissingJacketImage,
                    "Missing jacket image (1080_base.jpg / base.jpg / base.png).");
            }
            for (int i = 0; i < jacketPaths.Count; i++)
            {
                if (!AudioContainerInspector.IsValidJpegOrPng(jacketPaths[i]))
                {
                    throw new ZipChartImportException(
                        ZipChartImportErrorKind.InvalidJacketImage,
                        $"Jacket image '{Path.GetFileName(jacketPaths[i])}' is not a valid JPEG or PNG file.");
                }
            }

            // 4. Validate or auto-match background name
            var existingSong = repository.Songlist.Songs.Find(s => string.Equals(s.Id, songId, StringComparison.Ordinal));
            string bgName;
            if (bundledSong != null && !string.IsNullOrEmpty(bundledSong.Bg))
                bgName = bundledSong.Bg;
            else if (existingSong != null && !string.IsNullOrEmpty(existingSong.Bg))
                bgName = existingSong.Bg;
            else
                bgName = MatchBuiltInBackgroundName(songId, targetPackId, knownBackgrounds);

            string embeddedBgPath = null;
            if (filesByLowerName.TryGetValue(bgName + ".jpg", out var bgJpg)) embeddedBgPath = bgJpg;
            else if (filesByLowerName.TryGetValue(bgName + ".png", out var bgPng)) embeddedBgPath = bgPng;

            bool diskBgExists = File.Exists(Path.Combine(repository.BackgroundsDirectory, bgName + ".jpg"))
                                || File.Exists(Path.Combine(repository.BackgroundsDirectory, bgName + ".png"));

            if (!knownBackgrounds.Contains(bgName) && embeddedBgPath == null && !diskBgExists)
            {
                throw new ZipChartImportException(
                    ZipChartImportErrorKind.InvalidBackgroundName,
                    $"Background '{bgName}' is neither an installed background nor included in the archive.");
            }
            if (embeddedBgPath != null)
            {
                if (!AudioContainerInspector.IsValidJpegOrPng(embeddedBgPath))
                {
                    throw new ZipChartImportException(
                        ZipChartImportErrorKind.InvalidBackgroundName,
                        $"Embedded background '{bgName}' is not a valid JPEG or PNG file.");
                }
                string bgDest = Path.Combine(repository.BackgroundsDirectory, Path.GetFileName(embeddedBgPath));
                File.Copy(embeddedBgPath, bgDest, overwrite: true);
            }

            // 5. Copy validated assets into songs/<songId>/
            string destSongDir = repository.GetSongDirectory(songId);
            bool existedBefore = Directory.Exists(destSongDir);
            if (!existedBefore) Directory.CreateDirectory(destSongDir);
            for (int i = 0; i < candidateFiles.Count; i++)
            {
                string destFile = Path.Combine(destSongDir, Path.GetFileName(candidateFiles[i]));
                File.Copy(candidateFiles[i], destFile, overwrite: true);
            }

            // 6. Merge metadata while preserving existing title & artist on re-import
            SongEntry mergedEntry;
            bool preservedExisting;
            if (existingSong != null && !overrideExistingMetadata)
            {
                preservedExisting = true;
                var updated = existingSong.Clone();
                for (int i = 0; i < detectedDifficulties.Count; i++)
                {
                    var diff = detectedDifficulties[i];
                    if (!updated.Difficulties.Exists(d => d.RatingClass == diff.RatingClass))
                        updated.Difficulties.Add(diff);
                }
                updated.Difficulties.Sort((a, b) => a.RatingClass.CompareTo(b.RatingClass));
                mergedEntry = updated;
            }
            else
            {
                preservedExisting = false;
                if (bundledSong != null)
                {
                    var b = bundledSong.Clone();
                    b.Id = songId;
                    b.Set = targetPackId;
                    b.Category = targetCategoryId;
                    if (b.Difficulties.Count == 0) b.Difficulties = detectedDifficulties;
                    mergedEntry = b;
                }
                else
                {
                    string displayTitle = humanizeFallbackTitle ? HumanizeSongTitle(songId, targetPackId) : songId;
                    mergedEntry = new SongEntry(
                        id: songId,
                        titleLocalized: new Dictionary<string, string>(StringComparer.Ordinal) { ["en"] = displayTitle },
                        artist: "Unknown Artist",
                        bpm: ((int)Math.Round(parsedBpmBase, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture),
                        bpmBase: parsedBpmBase,
                        set: targetPackId,
                        category: targetCategoryId,
                        bg: bgName,
                        difficulties: detectedDifficulties);
                }
            }

            var warnings = new List<string>();
            if (!filesByLowerName.ContainsKey("1080_base_256.jpg") && !filesByLowerName.ContainsKey("base_256.jpg"))
                warnings.Add("Missing 256px thumbnail; main jacket will be scaled dynamically.");

            var affNames = new List<string>(affFiles.Count);
            for (int i = 0; i < affFiles.Count; i++) affNames.Add(Path.GetFileName(affFiles[i]));
            var jacketNames = new List<string>(jacketPaths.Count);
            for (int i = 0; i < jacketPaths.Count; i++) jacketNames.Add(Path.GetFileName(jacketPaths[i]));

            var report = new ZipImportValidationReport(
                songId,
                affNames,
                Path.GetFileName(validAudioPath),
                jacketNames,
                mergedEntry.Bg,
                preservedExisting,
                warnings);

            return (mergedEntry, report, existedBefore ? null : destSongDir);
        }

        internal static void VerifyNoPathTraversal(string rootDirectory)
        {
            string canonicalRoot = Path.GetFullPath(rootDirectory);
            if (!canonicalRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                canonicalRoot += Path.DirectorySeparatorChar;

            foreach (string entry in Directory.EnumerateFileSystemEntries(rootDirectory, "*", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(entry);
                if (!full.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ZipChartImportException(
                        ZipChartImportErrorKind.UnsafeArchivePath,
                        $"Blocked unsafe archive path: {entry}");
                }
            }
        }

        internal static List<string> GetVisibleFiles(string dir)
        {
            var result = new List<string>();
            foreach (string file in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(file);
                if (!name.StartsWith(".", StringComparison.Ordinal) && name != "__MACOSX")
                    result.Add(file);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        internal static List<string> GetVisibleDirectories(string dir)
        {
            var result = new List<string>();
            foreach (string sub in Directory.GetDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                if (!name.StartsWith(".", StringComparison.Ordinal) && name != "__MACOSX")
                    result.Add(sub);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        internal static string HumanizeSongTitle(string songId, string packId)
        {
            string core = songId;
            string[] prefixes = { packId + "_", "nihil_", "rotaeno_" };
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (core.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    core = core.Substring(prefixes[i].Length);
                    break;
                }
            }
            string[] parts = core.Split('_');
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(char.ToUpperInvariant(part[0]));
                if (part.Length > 1) sb.Append(part.Substring(1));
            }
            return sb.Length > 0 ? sb.ToString() : songId;
        }

        private static string ResolveChartRootDirectory(string stagingDir)
        {
            var files = GetVisibleFiles(stagingDir);
            for (int i = 0; i < files.Count; i++)
            {
                if (string.Equals(Path.GetExtension(files[i]), ".aff", StringComparison.OrdinalIgnoreCase))
                    return stagingDir;
            }
            var dirs = GetVisibleDirectories(stagingDir);
            if (dirs.Count == 1)
                return dirs[0];
            return stagingDir;
        }

        private static SongEntry ParseBundledSongMetadata(string songDir)
        {
            string[] names = { "songlist", "songlist.json", "meta.json" };
            for (int i = 0; i < names.Length; i++)
            {
                string path = Path.Combine(songDir, names[i]);
                if (!File.Exists(path)) continue;
                try
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    var doc = SonglistDocument.Parse(bytes);
                    if (doc.Songs.Count > 0) return doc.Songs[0];
                    var raw = JsonValue.Parse(bytes);
                    if (raw.Kind == JsonValueKind.Object && raw.TryGetProperty("id", out _))
                        return SongEntry.FromJson(raw);
                }
                catch
                {
                    // Ignore malformed optional metadata snippet
                }
            }
            return null;
        }

        private static void ValidateAudioFile(string audioPath)
        {
            var fmt = AudioContainerInspector.DetectFormat(audioPath);
            switch (fmt)
            {
                case AudioContainerFormat.OggVorbis:
                    try
                    {
                        var meta = AudioContainerInspector.InspectOggVorbisHeader(audioPath);
                        if (meta.SampleRate <= 0 || meta.Channels <= 0)
                            throw new ZipChartImportException(ZipChartImportErrorKind.InvalidAudioFile, $"Invalid Vorbis stream in '{Path.GetFileName(audioPath)}'.");
                    }
                    catch (ZipChartImportException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        throw new ZipChartImportException(
                            ZipChartImportErrorKind.InvalidAudioFile,
                            $"Audio file '{Path.GetFileName(audioPath)}' failed validation: {ex.Message}",
                            ex);
                    }
                    break;
                case AudioContainerFormat.Wav:
                case AudioContainerFormat.M4a:
                case AudioContainerFormat.Mp3:
                case AudioContainerFormat.Caf:
                case AudioContainerFormat.Aiff:
                    var info = new FileInfo(audioPath);
                    if (info.Length <= 64)
                        throw new ZipChartImportException(ZipChartImportErrorKind.InvalidAudioFile, $"Audio file '{Path.GetFileName(audioPath)}' is too small.");
                    break;
                default:
                    throw new ZipChartImportException(ZipChartImportErrorKind.InvalidAudioFile, $"Unsupported audio extension: '{Path.GetFileName(audioPath)}'.");
            }
        }

        private static string SanitizeIdentifier(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "imported_song";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                else sb.Append('_');
            }
            string cleaned = sb.ToString().Trim('_');
            return cleaned.Length > 0 ? cleaned : "imported_song";
        }
    }
}
