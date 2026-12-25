using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using ArcPractice.Library;
using NUnit.Framework;
using UnityEngine;

namespace ArcPractice.Tests
{
    public sealed class LibraryManagerTests
    {
        private static string WorkspaceRoot
            => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

        private static string CreateTempDir(string prefix)
        {
            string dir = Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void CleanupDir(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }

        [Test]
        public void SonglistSerialization_FourSpaceUtf8NoBom_UnescapedSlash_LosslessExtraFields_AndUndo()
        {
            string tmp = CreateTempDir("arc_lib_test");
            try
            {
                var repo = new LibraryRepository(tmp);
                repo.CreateCategory("pack_cat", "联动曲包");
                repo.CreatePack(new PackEntry(
                    "nihil",
                    new Dictionary<string, string> { ["en"] = "Absolute Nihil" },
                    category: "pack_cat"));

                var song = new SongEntry(
                    id: "nihil_alterego",
                    titleLocalized: new Dictionary<string, string>
                    {
                        ["en"] = "ALTER EGO",
                        ["zh-Hans"] = "ALTER EGO"
                    },
                    artist: "Yuta Imai / Qlarabelle",
                    bpm: "195",
                    bpmBase: 195.0,
                    set: "nihil",
                    category: "pack_cat",
                    bg: "nihil_conflict",
                    difficulties: new List<DifficultyEntry>
                    {
                        new DifficultyEntry(2, rating: 10),
                        new DifficultyEntry(4, rating: 11, ratingPlus: true)
                    },
                    extraFields: new List<KeyValuePair<string, JsonValue>>
                    {
                        new KeyValuePair<string, JsonValue>("source_url", JsonValue.FromString("https://example.com/chart/alterego")),
                        new KeyValuePair<string, JsonValue>("custom_meta", JsonValue.FromObject(new List<KeyValuePair<string, JsonValue>>
                        {
                            new KeyValuePair<string, JsonValue>("flags", JsonValue.FromInt(42))
                        }))
                    });

                repo.UpsertSong(song);

                // 1. Verify strict UTF-8 (no BOM), 4-space indentation, unescaped '/'
                byte[] rawBytes = File.ReadAllBytes(repo.SonglistPath);
                Assert.IsFalse(
                    rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
                    "songlist must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(rawBytes);
                Assert.IsTrue(text.Contains("\n    \"songs\": [\n        {\n            \"id\": \"nihil_alterego\""));
                Assert.IsTrue(text.Contains("\"artist\": \"Yuta Imai / Qlarabelle\""), "Must not escape '/'");
                Assert.IsTrue(text.Contains("\"source_url\": \"https://example.com/chart/alterego\""), "Must preserve unknown field without escaping '/'");

                // 2. Reload from disk and verify lossless extra fields
                var reloaded = new LibraryRepository(tmp);
                Assert.AreEqual(1, reloaded.Songlist.Songs.Count);
                Assert.AreEqual(2, reloaded.Songlist.Songs[0].ExtraFields.Count);
                Assert.AreEqual("https://example.com/chart/alterego", reloaded.Songlist.Songs[0].ExtraFields[0].Value.AsString());

                // 3. Move song -> verify -> UndoLastChange -> restored
                repo.MoveSong("nihil_alterego", "base");
                Assert.AreEqual("base", repo.Songlist.Songs[0].Set);
                Assert.IsTrue(repo.CanUndoLastChange);

                repo.UndoLastChange();
                Assert.AreEqual("nihil", repo.Songlist.Songs[0].Set);
                Assert.IsFalse(repo.CanUndoLastChange);

                // 4. Soft-delete song with asset folder -> UndoLastChange restores folder
                string songDir = repo.GetSongDirectory("nihil_alterego");
                Directory.CreateDirectory(songDir);
                File.WriteAllText(Path.Combine(songDir, "marker.txt"), "ok");

                repo.DeleteSong("nihil_alterego", deleteAssetFolder: true);
                Assert.AreEqual(0, repo.Songlist.Songs.Count);
                Assert.IsFalse(Directory.Exists(songDir));

                repo.UndoLastChange();
                Assert.AreEqual(1, repo.Songlist.Songs.Count);
                Assert.IsTrue(File.Exists(Path.Combine(songDir, "marker.txt")));
            }
            finally
            {
                CleanupDir(tmp);
            }
        }

        [Test]
        public void BatchPackImport_RealPackFolders_BackgroundAutoMatch_AndSingleStepUndo()
        {
            var r = BatchPackImporter.NormalizePackName("- Rotaeno");
            Assert.AreEqual("rotaeno", r.id);
            Assert.AreEqual("Rotaeno", r.displayName);

            var n = BatchPackImporter.NormalizePackName("- Absolute Nihil");
            Assert.AreEqual("absolute_nihil", n.id);
            Assert.AreEqual("Absolute Nihil", n.displayName);

            string nihilDir = Path.Combine(WorkspaceRoot, "- Absolute Nihil");
            string rotaenoDir = Path.Combine(WorkspaceRoot, "- Rotaeno");
            if (!Directory.Exists(nihilDir) || !Directory.Exists(rotaenoDir))
                Assert.Ignore("Local pack folders (- Absolute Nihil / - Rotaeno) not present.");

            string tmp = CreateTempDir("arc_batch_test");
            try
            {
                var repo = new LibraryRepository(tmp);
                var importer = new BatchPackImporter(repo);

                var rNihil = importer.ImportExternalPath(nihilDir);
                Assert.AreEqual("absolute_nihil", rNihil.PackId);
                Assert.AreEqual("Absolute Nihil", rNihil.PackDisplayName);
                Assert.IsTrue(rNihil.DidCreatePack);
                Assert.AreEqual(5, rNihil.ImportedSongs.Count);
                Assert.AreEqual(17, rNihil.TotalAffCount);
                Assert.AreEqual(0, rNihil.FailedSongs.Count);

                // Verify smart background matching (nihil_alterego -> alterego)
                var alterEgoEntry = repo.Songlist.Songs.Find(s => s.Id == "nihil_alterego");
                Assert.IsNotNull(alterEgoEntry);
                Assert.AreEqual("alterego", alterEgoEntry.Bg);

                var rRotaeno = importer.ImportExternalPath(rotaenoDir);
                Assert.AreEqual("rotaeno", rRotaeno.PackId);
                Assert.AreEqual("Rotaeno", rRotaeno.PackDisplayName);
                Assert.IsTrue(rRotaeno.DidCreatePack);
                Assert.AreEqual(5, rRotaeno.ImportedSongs.Count);
                Assert.AreEqual(18, rRotaeno.TotalAffCount);
                Assert.AreEqual(0, rRotaeno.FailedSongs.Count);
                Assert.AreEqual(10, repo.Songlist.Songs.Count);

                // Verify smart background matching (rotaeno_vulcanus -> vulcanus)
                var vulcanusEntry = repo.Songlist.Songs.Find(s => s.Id == "rotaeno_vulcanus");
                Assert.IsNotNull(vulcanusEntry);
                Assert.AreEqual("vulcanus", vulcanusEntry.Bg);

                // Single-step Undo rolls back the entire 5-song Rotaeno import cleanly while preserving Absolute Nihil
                Assert.IsTrue(repo.CanUndoLastChange);
                repo.UndoLastChange();
                Assert.AreEqual(5, repo.Songlist.Songs.Count);
                Assert.IsFalse(repo.Packlist.Packs.Exists(p => p.Id == "rotaeno"));
                Assert.IsFalse(Directory.Exists(repo.GetSongDirectory("rotaeno_vulcanus")));
                Assert.IsTrue(Directory.Exists(repo.GetSongDirectory("nihil_alterego")));
            }
            finally
            {
                CleanupDir(tmp);
            }
        }

        [Test]
        public void MultiSongPackZipImport_PreservesMetadataOnReimport_AndBlocksZipSlip()
        {
            string rotaenoDir = Path.Combine(WorkspaceRoot, "- Rotaeno");
            if (!Directory.Exists(rotaenoDir))
                Assert.Ignore("- Rotaeno pack folder not present.");

            string tmp = CreateTempDir("arc_zip_pack_test");
            try
            {
                // Build a real multi-song pack ZIP wrapping "- Rotaeno/"
                string zipPath = Path.Combine(tmp, "- Rotaeno.zip");
                using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    foreach (string fullPath in Directory.EnumerateFiles(rotaenoDir, "*", SearchOption.AllDirectories))
                    {
                        string rel = Path.GetRelativePath(WorkspaceRoot, fullPath).Replace('\\', '/');
                        archive.CreateEntryFromFile(fullPath, rel);
                    }
                }

                string libDir = Path.Combine(tmp, "Library");
                var repo = new LibraryRepository(libDir);
                var importer = new BatchPackImporter(repo);

                var firstImport = importer.ImportExternalPath(zipPath);
                Assert.AreEqual("rotaeno", firstImport.PackId);
                Assert.IsTrue(firstImport.DidCreatePack);
                Assert.AreEqual(5, firstImport.ImportedSongs.Count);
                Assert.AreEqual(18, firstImport.TotalAffCount);

                // Customize title & artist on rotaeno_vulcanus
                var vul = repo.Songlist.Songs.Find(s => s.Id == "rotaeno_vulcanus");
                Assert.IsNotNull(vul);
                vul.TitleLocalized["en"] = "Vulcānus";
                vul.TitleLocalized["zh-Hans"] = "Vulcānus";
                vul.Artist = "Team Grimoire";
                repo.SaveToDisk();

                // Re-import the same ZIP -> must preserve existing title & artist
                var secondImport = importer.ImportExternalPath(zipPath);
                Assert.IsFalse(secondImport.DidCreatePack);
                for (int i = 0; i < secondImport.ImportedSongs.Count; i++)
                    Assert.IsTrue(secondImport.ImportedSongs[i].PreservedExistingMetadata);

                var vulAfter = repo.Songlist.Songs.Find(s => s.Id == "rotaeno_vulcanus");
                Assert.AreEqual("Vulcānus", vulAfter.TitleLocalized["en"]);
                Assert.AreEqual("Team Grimoire", vulAfter.Artist);

                // Zip-Slip path traversal defense test
                string evilZip = Path.Combine(tmp, "evil.zip");
                using (var archive = ZipFile.Open(evilZip, ZipArchiveMode.Create))
                {
                    var entry = archive.CreateEntry("../escape.txt");
                    using (var sw = new StreamWriter(entry.Open()))
                        sw.Write("malicious");
                }

                var ex = Assert.Throws<ZipChartImportException>(() => importer.ImportPackZip(evilZip));
                Assert.AreEqual(ZipChartImportErrorKind.UnsafeArchivePath, ex.Kind);
            }
            finally
            {
                CleanupDir(tmp);
            }
        }

        [Test]
        public void ThemeOverrideManager_ReplacePersistAndRestore()
        {
            string tmp = CreateTempDir("arc_theme_test");
            try
            {
                var mgr = new ThemeOverrideManager(tmp);
                Assert.IsFalse(mgr.State.IsGlobalBackgroundOverrideEnabled);
                Assert.IsFalse(mgr.State.IsGlobalTrackOverrideEnabled);

                byte[] pngHeader = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
                mgr.ReplaceGlobalBackground(pngHeader);
                mgr.ReplaceGlobalTrack(pngHeader);

                Assert.IsTrue(mgr.State.IsGlobalBackgroundOverrideEnabled);
                Assert.IsTrue(mgr.ResolvedTrackTexture(null).isReplacementMode);

                // Reload persistence
                var reloaded = new ThemeOverrideManager(tmp);
                Assert.IsTrue(reloaded.State.IsGlobalBackgroundOverrideEnabled);
                Assert.IsTrue(reloaded.State.IsGlobalTrackOverrideEnabled);

                mgr.RestoreAllOverrides();
                Assert.IsFalse(mgr.State.IsGlobalBackgroundOverrideEnabled);
                Assert.IsFalse(mgr.State.IsGlobalTrackOverrideEnabled);
                Assert.IsFalse(mgr.ResolvedTrackTexture(null).isReplacementMode);
            }
            finally
            {
                CleanupDir(tmp);
            }
        }

        [Test]
        public void AssetSkinManager_DocumentsUnwrapSideResolutionAndOverlays()
        {
            Assert.AreEqual(ChartVisualSide.Light, ChartVisualSideExtensions.Resolve(0, "base_light"));
            Assert.AreEqual(ChartVisualSide.Conflict, ChartVisualSideExtensions.Resolve(1, "base_conflict"));
            Assert.AreEqual(ChartVisualSide.Colorless, ChartVisualSideExtensions.Resolve(2, "epilogue"));
            Assert.AreEqual(ChartVisualSide.Conflict, ChartVisualSideExtensions.Resolve(0, "alterego"));

            string tmp = CreateTempDir("arc_skin_test");
            try
            {
                string mockAssets = Path.Combine(tmp, "assets", "Documents");
                string imgDir = Path.Combine(mockAssets, "img");
                string bg1080Dir = Path.Combine(imgDir, "bg", "1080");
                string gradeDir = Path.Combine(imgDir, "grade");
                string audioDir = Path.Combine(mockAssets, "audio");
                Directory.CreateDirectory(bg1080Dir);
                Directory.CreateDirectory(gradeDir);
                Directory.CreateDirectory(audioDir);

                byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
                byte[] jpg = { 0xFF, 0xD8, 0xFF, 0xE0 };
                byte[] wav = Encoding.ASCII.GetBytes("RIFF");

                File.WriteAllBytes(Path.Combine(imgDir, "track_dark.png"), png);
                File.WriteAllBytes(Path.Combine(imgDir, "note_dark.png"), png);
                File.WriteAllBytes(Path.Combine(imgDir, "skylabel.png"), png);
                File.WriteAllBytes(Path.Combine(imgDir, "shutter_l.png"), png);
                File.WriteAllBytes(Path.Combine(imgDir, "shutter_r.png"), png);
                File.WriteAllBytes(Path.Combine(gradeDir, "explus.png"), png);
                File.WriteAllBytes(Path.Combine(bg1080Dir, "vulcanus.jpg"), jpg);
                File.WriteAllBytes(Path.Combine(bg1080Dir, "vulcanus_clear.png"), png);
                File.WriteAllBytes(Path.Combine(audioDir, "tap.wav"), wav);
                File.WriteAllBytes(Path.Combine(audioDir, "arc.wav"), wav);

                var skinMgr = new AssetSkinManager(Path.Combine(tmp, "Lib"));
                skinMgr.ImportSkinSource(Path.Combine(tmp, "assets"));

                Assert.IsTrue(skinMgr.StatusSummary.IsExternalOrBundledSkinActive);
                Assert.IsTrue(skinMgr.StatusSummary.HasNativeTapAndArcSfx);
                Assert.IsTrue(skinMgr.AvailableBackgroundNames().Contains("vulcanus"));
                Assert.AreEqual("explus.png", Path.GetFileName(skinMgr.ResolveGradeImagePath(10_001_542)));

                var overrides = new ThemeOverrideManager(Path.Combine(tmp, "Overrides"));
                var vulcanus = new SongEntry("rotaeno_vulcanus", new Dictionary<string, string> { ["en"] = "Vulcanus" }, "Team Grimoire", side: 0, bg: "vulcanus");
                var resolved = skinMgr.ResolveGameplaySkin(vulcanus, tmp, overrides);
                Assert.AreEqual("vulcanus.jpg", Path.GetFileName(resolved.BackgroundPath));
                Assert.AreEqual("vulcanus_clear.png", Path.GetFileName(resolved.BackgroundOverlayPath));
            }
            finally
            {
                CleanupDir(tmp);
            }
        }

        [Test]
        public void AspectFillCropRect_Default403x717AndEdgeCases()
        {
            var small = AspectFillCropRect.Compute(128, 200, 512, 512);
            Assert.AreEqual(4.0, small.ScaleFactor, 1e-6);
            Assert.AreEqual(512.0, small.ScaledWidth, 1e-6);
            Assert.AreEqual(800.0, small.ScaledHeight, 1e-6);
            Assert.AreEqual(0.0, small.DrawOriginX, 1e-6);
            Assert.AreEqual(-144.0, small.DrawOriginY, 1e-6);

            var portraitCard = AspectFillCropRect.Compute(512, 512);
            Assert.AreEqual(717.0, portraitCard.ScaledHeight, 1e-6);
            Assert.Greater(portraitCard.ScaledWidth, 403.0);
            Assert.Less(portraitCard.DrawOriginX, 0.0);
        }
    }
}
