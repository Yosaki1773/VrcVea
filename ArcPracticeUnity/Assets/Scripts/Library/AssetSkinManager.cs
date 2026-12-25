using System;
using System.Collections.Generic;
using System.IO;

namespace ArcPractice.Library
{
    public enum ChartVisualSide
    {
        Light = 0,
        Conflict = 1,
        Colorless = 2,
        Lephon = 3
    }

    public static class ChartVisualSideExtensions
    {
        public static ChartVisualSide Resolve(int songSide, string bgName)
        {
            string lowerBg = (bgName ?? string.Empty).ToLowerInvariant();
            if (songSide == 2 || lowerBg.Contains("colorless") || lowerBg.Contains("epilogue"))
                return ChartVisualSide.Colorless;
            if (songSide >= 3 || lowerBg.Contains("lephon") || lowerBg.Contains("designant"))
                return ChartVisualSide.Lephon;
            if (songSide == 1
                || lowerBg.Contains("conflict")
                || lowerBg.Contains("dark")
                || lowerBg.Contains("tempest")
                || lowerBg.Contains("grievous")
                || lowerBg.Contains("finale")
                || lowerBg.Contains("alterego")
                || lowerBg.Contains("pentiment")
                || lowerBg.Contains("arcana"))
                return ChartVisualSide.Conflict;
            return ChartVisualSide.Light;
        }

        public static bool IsDarkTrackStyle(this ChartVisualSide side)
            => side == ChartVisualSide.Conflict || side == ChartVisualSide.Lephon;
    }

    public sealed class ResolvedGameplaySkin
    {
        public ChartVisualSide Side;
        public string BackgroundPath;
        public string BackgroundOverlayPath;
        public string BgDarkenOverlayPath;
        public string ArcahvDistortOverlayPath;
        public string ArcahvDebrisOverlayPath;
        public string RedlineOverlayPath;

        public string TrackPath;
        public bool IsReplacementFourKeyTrack;
        public string ExtraLanePath;
        public string CriticalLinePath;
        public string CriticalExtraPath;
        public string LaneDividerPath;
        public string LaneHitPath;

        public string TapNotePath;
        public string HoldNotePath;
        public string HoldNoteHighlightPath;

        public string ArcBodyPath;
        public string ArcBodyHighlightPath;
        public string ArcCapPath;
        public string ArcTapBoxPath;
        public string ArcTapSfxBoxPath;
        public string ArcTapShadowPath;
        public string AirInputLinePath;
        public string SkyLabelPath;
        public string HeightIndicatorPath;

        public string HudPausePanelPath;
        public string HudPausePressedPath;
        public string HudScorePanelPath;
        public string HudCutoffDiamondPath;
        public string[] HudCutoffDiamondPaths;
        public string HudProgressGlowPath;
        public string HudScoreBitmapPath;
        public string HudComboBitmapPath;

        public string HitParticleSheetPath;
        public string SfxHitParticleSheetPath;
        public string TouchEffectSheetPath;
        public string ArcHoldParticlePath;
        public string BurstFlarePath;
        public string HitPureBadgePath;
        public string HitFarBadgePath;
        public string HitLostBadgePath;

        public string PmDotPath;
        public string FrDotPath;
        public string HpBarFillPath;
        public string HpBarClearFillPath;
        public string HpBarGridPath;
        public string HpBarGradeOverlayPath;
        public string PauseBackingPath;
        public string ClearPureBannerPath;
        public string ClearFullBannerPath;
        public string ClearNormalBannerPath;
        public string ClearFailBannerPath;
        public string ClearEndBackPath;
        public string ClearEndMidPurePath;
        public string ClearEndMidFullPath;
        public string ClearEndMidNormalPath;
        public string ClearEndMidFailPath;
        public string ClearEndStripeTopPath;
        public string ClearEndStripeBottomPath;
        public string GradeDiamondBackPath;
        public string ResultBgLightPath;
        public string ResultBgDarkPath;
        public string ResultGradeBackPath;
        public string DialogHeaderPath;
        public string ShutterLeftPath;
        public string ShutterRightPath;
        public string SongLoadShadowPath;
        public string JacketShadowPath;

        public string TapAudioPath;
        public string ArcAudioPath;
        public string TrackPureAudioPath;
        public string TrackClearAudioPath;
        public string GradeAppearAudioPath;
        public string SongConfirmAudioPath;
        public string ShutterCloseAudioPath;
        public string ShutterOpenAudioPath;
    }

    public sealed class SkinPackStatusSummary
    {
        public bool IsExternalOrBundledSkinActive { get; set; }
        public string ActiveRootDescription { get; set; } = "内置程序化高清皮肤";
        public int LoadedTextureCount { get; set; }
        public int LoadedBackgroundCount { get; set; }
        public bool HasNativeTapAndArcSfx { get; set; }
    }

    /// <summary>
    /// Manages external or bundled skin asset trees (img/, audio/, Fonts/, models/, particle/),
    /// supporting both direct assets/ roots and assets/Documents/ hierarchies.
    /// </summary>
    public sealed class AssetSkinManager
    {
        public string ImportedSkinDirectory { get; }
        public string SharedSkinDirectory { get; }
        public string BundledSkinDirectory { get; }
        public IZipExtractor Extractor { get; }

        public int SkinRevision { get; private set; }
        public SkinPackStatusSummary StatusSummary { get; private set; } = new SkinPackStatusSummary();

        public AssetSkinManager(
            string libraryRootDirectory,
            string sharedSkinDirectory = null,
            string bundledSkinDirectory = null,
            IZipExtractor extractor = null)
        {
            ImportedSkinDirectory = Path.Combine(Path.GetFullPath(libraryRootDirectory), "SkinAssets");
            SharedSkinDirectory = !string.IsNullOrEmpty(sharedSkinDirectory) ? Path.GetFullPath(sharedSkinDirectory) : null;
            BundledSkinDirectory = !string.IsNullOrEmpty(bundledSkinDirectory) ? Path.GetFullPath(bundledSkinDirectory) : null;
            Extractor = extractor ?? new SystemZipExtractor();

            Directory.CreateDirectory(ImportedSkinDirectory);
            if (!string.IsNullOrEmpty(SharedSkinDirectory))
                Directory.CreateDirectory(SharedSkinDirectory);

            RefreshSkinState();
        }

        public void ImportSkinSource(string sourcePath)
        {
            bool isDir = Directory.Exists(sourcePath);
            bool isFile = !isDir && File.Exists(sourcePath);
            if (!isDir && !isFile)
                throw new LibraryException(LibraryErrorKind.NotFound, $"Skin source '{sourcePath}' not found.");

            string staging = Path.Combine(Path.GetTempPath(), "arc_skin_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                string extractedRoot;
                if (isDir)
                {
                    extractedRoot = LocateAssetsContentRoot(sourcePath);
                }
                else if (string.Equals(Path.GetExtension(sourcePath), ".zip", StringComparison.OrdinalIgnoreCase))
                {
                    Extractor.ExtractZip(sourcePath, staging);
                    extractedRoot = LocateAssetsContentRoot(staging);
                }
                else
                {
                    throw new LibraryException(LibraryErrorKind.InvalidOperation, "请选择包含 img / audio / Fonts 的皮肤文件夹或 .zip 包");
                }

                if (!Directory.Exists(Path.Combine(extractedRoot, "img")))
                    throw new LibraryException(LibraryErrorKind.InvalidOperation, "未在所选目录中找到有效的 img 资源目录");

                string targetTemp = Path.Combine(Path.GetTempPath(), "arc_skin_commit_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(targetTemp);

                string[] folders = { "audio", "Fonts", "img", "models", "particle" };
                for (int i = 0; i < folders.Length; i++)
                {
                    string srcSub = Path.Combine(extractedRoot, folders[i]);
                    if (Directory.Exists(srcSub))
                        CopyDirectoryRecursive(srcSub, Path.Combine(targetTemp, folders[i]));
                }

                if (Directory.Exists(ImportedSkinDirectory))
                    Directory.Delete(ImportedSkinDirectory, recursive: true);
                Directory.Move(targetTemp, ImportedSkinDirectory);
                RefreshSkinState();
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            }
        }

        public void ClearImportedSkin()
        {
            if (Directory.Exists(ImportedSkinDirectory))
                Directory.Delete(ImportedSkinDirectory, recursive: true);
            Directory.CreateDirectory(ImportedSkinDirectory);
            RefreshSkinState();
        }

        public ResolvedGameplaySkin ResolveGameplaySkin(
            SongEntry song,
            string songDirectory,
            ThemeOverrideManager themeOverrides)
        {
            var side = ChartVisualSideExtensions.Resolve(song.Side, song.Bg);
            string defaultBg = ResolveBackground(song.Bg, side, songDirectory);
            string activeBg = themeOverrides != null ? themeOverrides.ResolvedBackgroundPath(defaultBg) : defaultBg;
            string bgOverlay = (themeOverrides != null && themeOverrides.State.IsGlobalBackgroundOverrideEnabled)
                ? null
                : ResolveBackgroundOverlay(activeBg, song.Bg);

            string defaultTrack = ResolveTrackTexture(song.Bg, side);
            var trackChoice = themeOverrides != null
                ? themeOverrides.ResolvedTrackTexture(defaultTrack)
                : (path: defaultTrack, isReplacementMode: false);

            bool useDarkExtras = trackChoice.isReplacementMode || side.IsDarkTrackStyle();
            string extraLaneName = useDarkExtras ? "img/track_extralane_dark.png" : "img/track_extralane_light.png";
            string critLineName = side == ChartVisualSide.Colorless ? "img/track_critical_line_colorless.png" : "img/track_critical_line.png";
            string critExtraName = useDarkExtras ? "img/track_critical_extra_dark.png" : "img/track_critical_extra_light.png";

            string tapName = side.IsDarkTrackStyle() ? "img/note_dark.png" : "img/note.png";
            string holdName = side.IsDarkTrackStyle() ? "img/note_hold_dark.png" : "img/note_hold.png";
            string holdHiName = side.IsDarkTrackStyle() ? "img/note_hold_dark_hi.png" : "img/note_hold_hi.png";
            string arcTapModelTex = side.IsDarkTrackStyle() ? "models/tap_d.png" : "models/tap_l.png";
            string arcTapSfxTex = side.IsDarkTrackStyle() ? "models/sfx_d_note.jpg" : "models/sfx_l_note.jpg";

            string particleName = side == ChartVisualSide.Colorless
                ? "particle/note_colorless.png"
                : (side.IsDarkTrackStyle() ? "particle/note_conflict.png" : "particle/note_light.png");

            return new ResolvedGameplaySkin
            {
                Side = side,
                BackgroundPath = activeBg,
                BackgroundOverlayPath = bgOverlay,
                BgDarkenOverlayPath = AssetPath("img/t_bg_darken.png") ?? AssetPath("img/bg/bg_darken.png"),
                ArcahvDistortOverlayPath = AssetPath("img/scenecontrol/arcahv-srt.png"),
                ArcahvDebrisOverlayPath = AssetPath("img/scenecontrol/arcahv-debris.png") ?? AssetPath("img/bg/1080/arcahv-debris.png"),
                RedlineOverlayPath = AssetPath("img/scenecontrol/redline.png"),
                TrackPath = trackChoice.path,
                IsReplacementFourKeyTrack = trackChoice.isReplacementMode,
                ExtraLanePath = AssetPath(extraLaneName),
                CriticalLinePath = AssetPath(critLineName) ?? AssetPath("img/track_critical_line.png"),
                CriticalExtraPath = AssetPath(critExtraName),
                LaneDividerPath = AssetPath("img/track_lane_divider.png"),
                LaneHitPath = AssetPath("img/lane_hit.png"),
                TapNotePath = AssetPath(tapName),
                HoldNotePath = AssetPath(holdName),
                HoldNoteHighlightPath = AssetPath(holdHiName),
                ArcBodyPath = AssetPath("img/arc_body.png"),
                ArcBodyHighlightPath = AssetPath("img/arc_body_hi.png"),
                ArcCapPath = AssetPath("img/1080/arc_cap.png") ?? AssetPath("img/arc_cap.png"),
                ArcTapBoxPath = AssetPath(arcTapModelTex),
                ArcTapSfxBoxPath = AssetPath(arcTapSfxTex),
                ArcTapShadowPath = AssetPath("img/arctap_shadow.png"),
                AirInputLinePath = AssetPath("img/1080/air_input.png") ?? AssetPath("img/air_input.png"),
                SkyLabelPath = AssetPath("img/1080/skylabel.png") ?? AssetPath("img/skylabel.png"),
                HeightIndicatorPath = AssetPath("img/height_indicator.png"),
                HudPausePanelPath = AssetPath("img/hud/uileft.png"),
                HudPausePressedPath = AssetPath("img/hud/uileft_pressed.png"),
                HudScorePanelPath = AssetPath("img/hud/uiright.png"),
                HudCutoffDiamondPath = AssetPath("img/hud/cutoff_dia_2.png"),
                HudCutoffDiamondPaths = new[]
                {
                    AssetPath("img/hud/cutoff_dia_0.png"),
                    AssetPath("img/hud/cutoff_dia_1.png"),
                    AssetPath("img/hud/cutoff_dia_2.png"),
                    AssetPath("img/hud/cutoff_dia_3.png"),
                    AssetPath("img/hud/cutoff_dia_4.png")
                },
                HudProgressGlowPath = AssetPath("img/hud/progress_glow.png"),
                HudScoreBitmapPath = AssetPath("img/hud/ScoreBitmap.png"),
                HudComboBitmapPath = AssetPath("img/hud/ComboBitmap.png"),
                HitParticleSheetPath = AssetPath(particleName) ?? AssetPath("particle/note_light.png"),
                SfxHitParticleSheetPath = AssetPath("particle/note_sfx.png"),
                TouchEffectSheetPath = AssetPath("img/touch_effect.png"),
                ArcHoldParticlePath = AssetPath("particle/particle_arc.png"),
                BurstFlarePath = AssetPath("img/burst_mini.png") ?? AssetPath("img/burst.png"),
                HitPureBadgePath = AssetPath("img/hit_pure.png"),
                HitFarBadgePath = AssetPath("img/hit_far.png"),
                HitLostBadgePath = AssetPath("img/hit_lost.png"),
                PmDotPath = AssetPath("img/dot_pm.png"),
                FrDotPath = AssetPath("img/dot_fr.png"),
                HpBarFillPath = AssetPath("img/hp_bar_overflow.png") ?? AssetPath("img/hp_bar_easy.png"),
                HpBarClearFillPath = AssetPath("img/hp_bar_overflow_clear.png") ?? AssetPath("img/hp_bar_easy_clear.png"),
                HpBarGridPath = AssetPath("img/hp_bar_course_grid.png") ?? AssetPath("img/hp_grid_beyond.png"),
                HpBarGradeOverlayPath = AssetPath("img/hp_bar_grade.png"),
                PauseBackingPath = AssetPath("img/bgshape-pause.png"),
                ClearPureBannerPath = AssetPath("img/clear_pure.png"),
                ClearFullBannerPath = AssetPath("img/clear_full.png"),
                ClearNormalBannerPath = AssetPath("img/clear_normal.png"),
                ClearFailBannerPath = AssetPath("img/clear_fail.png"),
                ClearEndBackPath = AssetPath("img/end_back_p.png"),
                ClearEndMidPurePath = AssetPath("img/end_mid_p.png"),
                ClearEndMidFullPath = AssetPath("img/end_mid_f.png"),
                ClearEndMidNormalPath = AssetPath("img/end_mid_c.png"),
                ClearEndMidFailPath = AssetPath("img/end_mid_ff.png"),
                ClearEndStripeTopPath = AssetPath("img/end_stripe_top_p.png"),
                ClearEndStripeBottomPath = AssetPath("img/end_stripe_bottom_p.png"),
                GradeDiamondBackPath = side.IsDarkTrackStyle()
                    ? (AssetPath("img/grade_diamond_back.png") ?? AssetPath("img/grade_diamond_back_light.png"))
                    : (AssetPath("img/grade_diamond_back_light.png") ?? AssetPath("img/grade_diamond_back.png")),
                ResultBgLightPath = AssetPath("img/1080/bg_select_light.jpg") ?? AssetPath("img/bg_select_light.jpg"),
                ResultBgDarkPath = AssetPath("img/1080/bg_select_dark.jpg") ?? AssetPath("img/bg_select_dark.jpg"),
                ResultGradeBackPath = AssetPath("img/grade/back.png"),
                DialogHeaderPath = AssetPath("img/dialog_v2/top.png"),
                ShutterLeftPath = AssetPath("img/shutter_l.png"),
                ShutterRightPath = AssetPath("img/shutter_r.png"),
                SongLoadShadowPath = AssetPath("img/songload_shadow.png"),
                JacketShadowPath = AssetPath("img/jacket_shadow.png"),
                TapAudioPath = AssetPath("audio/tap.wav"),
                ArcAudioPath = AssetPath("audio/arc.wav"),
                TrackPureAudioPath = AssetPath("audio/track_pure.wav"),
                TrackClearAudioPath = AssetPath("audio/track_clear.wav"),
                GradeAppearAudioPath = AssetPath("audio/grade_appear.wav"),
                SongConfirmAudioPath = AssetPath("audio/song_confirm.wav"),
                ShutterCloseAudioPath = AssetPath("audio/shutter_close.wav"),
                ShutterOpenAudioPath = AssetPath("audio/shutter_open.wav")
            };
        }

        public string ResolveGradeImagePath(int score)
        {
            string name;
            if (score >= 9_900_000) name = "explus";
            else if (score >= 9_800_000) name = "ex";
            else if (score >= 9_500_000) name = "aa";
            else if (score >= 9_200_000) name = "a";
            else if (score >= 8_900_000) name = "b";
            else if (score >= 8_600_000) name = "c";
            else name = "d";
            return AssetPath($"img/grade/{name}.png");
        }

        public HashSet<string> AvailableBackgroundNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var roots = ActiveSearchRoots();
            string[] relDirs = { "img/bg/1080", "img/bg" };
            for (int r = 0; r < roots.Count; r++)
            {
                for (int d = 0; d < relDirs.Length; d++)
                {
                    string dir = Path.Combine(roots[r], relDirs[d].Replace('/', Path.DirectorySeparatorChar));
                    if (!Directory.Exists(dir)) continue;
                    foreach (string file in Directory.GetFiles(dir))
                    {
                        string ext = Path.GetExtension(file).ToLowerInvariant();
                        if (ext == ".jpg" || ext == ".jpeg" || ext == ".png")
                            names.Add(Path.GetFileNameWithoutExtension(file));
                    }
                }
            }
            return names;
        }

        public string AssetPath(string relativePath)
        {
            string normalizedRel = relativePath.Replace('/', Path.DirectorySeparatorChar);
            var roots = ActiveSearchRoots();
            for (int i = 0; i < roots.Count; i++)
            {
                string candidate = Path.Combine(roots[i], normalizedRel);
                if (File.Exists(candidate))
                    return candidate;
            }
            return null;
        }

        public string ResolveSongJacketPath(string songDirectory)
        {
            if (string.IsNullOrEmpty(songDirectory) || !Directory.Exists(songDirectory)) return null;
            string[] candidates =
            {
                "1080_base_256.jpg", "1080_base_256.png",
                "base_256.jpg", "base_256.png",
                "1080_base.jpg", "1080_base.png",
                "base.jpg", "base.png"
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                string full = Path.Combine(songDirectory, candidates[i]);
                if (File.Exists(full)) return full;
            }
            return null;
        }

        public string ResolveCustomArcSfx(string rawName, string songDirectory)
        {
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0 || string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase))
                return null;
            string baseName = trimmed.Replace("_wav", "");
            if (!string.IsNullOrEmpty(songDirectory))
            {
                string[] songCandidates =
                {
                    Path.Combine(songDirectory, trimmed),
                    Path.Combine(songDirectory, trimmed + ".wav"),
                    Path.Combine(songDirectory, baseName + ".wav")
                };
                for (int i = 0; i < songCandidates.Length; i++)
                    if (File.Exists(songCandidates[i])) return songCandidates[i];
            }
            return AssetPath($"audio/{trimmed}.wav") ?? AssetPath($"audio/{baseName}.wav");
        }

        public void RefreshSkinState()
        {
            string[] probeFiles =
            {
                "img/track.png", "img/track_dark.png", "img/note.png", "img/note_dark.png",
                "img/note_hold.png", "img/note_hold_hi.png", "img/arc_body.png", "img/arc_cap.png",
                "models/tap_l.png", "models/tap_d.png", "particle/note_light.png", "particle/note_conflict.png",
                "img/hit_pure.png", "img/hit_far.png", "img/hit_lost.png"
            };
            int foundTextures = 0;
            for (int i = 0; i < probeFiles.Length; i++)
                if (AssetPath(probeFiles[i]) != null) foundTextures++;

            int bgCount = AvailableBackgroundNames().Count;
            bool hasSfx = AssetPath("audio/tap.wav") != null && AssetPath("audio/arc.wav") != null;

            string activeDesc;
            if (!string.IsNullOrEmpty(SharedSkinDirectory)
                && Directory.Exists(Path.Combine(LocateAssetsContentRoot(SharedSkinDirectory), "img")))
                activeDesc = "已启用共享目录皮肤包 (Documents/SkinAssets)";
            else if (Directory.Exists(Path.Combine(LocateAssetsContentRoot(ImportedSkinDirectory), "img")))
                activeDesc = "已启用导入外部皮肤包 (SkinAssets)";
            else if (!string.IsNullOrEmpty(BundledSkinDirectory)
                     && Directory.Exists(Path.Combine(LocateAssetsContentRoot(BundledSkinDirectory), "img")))
                activeDesc = "已启用内置打包皮肤包 (BundledSkinAssets)";
            else
                activeDesc = "内置程序化高清皮肤（可随时导入原版 assets）";

            StatusSummary = new SkinPackStatusSummary
            {
                IsExternalOrBundledSkinActive = foundTextures > 0,
                ActiveRootDescription = activeDesc,
                LoadedTextureCount = foundTextures,
                LoadedBackgroundCount = bgCount,
                HasNativeTapAndArcSfx = hasSfx
            };
            SkinRevision++;
        }

        public static string LocateAssetsContentRoot(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return root;
            if (Directory.Exists(Path.Combine(root, "img"))) return root;
            string docs = Path.Combine(root, "Documents");
            if (Directory.Exists(Path.Combine(docs, "img"))) return docs;

            var children = ZipChartImporter.GetVisibleDirectories(root);
            if (children.Count == 1)
            {
                string only = children[0];
                if (Directory.Exists(Path.Combine(only, "img"))) return only;
                string nestedDocs = Path.Combine(only, "Documents");
                if (Directory.Exists(Path.Combine(nestedDocs, "img"))) return nestedDocs;
            }
            return root;
        }

        private List<string> ActiveSearchRoots()
        {
            var roots = new List<string>();
            TryAddRoot(roots, SharedSkinDirectory);
            TryAddRoot(roots, ImportedSkinDirectory);
            TryAddRoot(roots, BundledSkinDirectory);
            return roots;
        }

        private static void TryAddRoot(List<string> roots, string candidate)
        {
            if (string.IsNullOrEmpty(candidate) || !Directory.Exists(candidate)) return;
            string resolved = LocateAssetsContentRoot(candidate);
            if (Directory.Exists(Path.Combine(resolved, "img")))
                roots.Add(resolved);
        }

        private string ResolveBackground(string bgName, ChartVisualSide side, string songDirectory)
        {
            string[] exts = { "jpg", "png" };
            for (int i = 0; i < exts.Length; i++)
            {
                if (!string.IsNullOrEmpty(songDirectory))
                {
                    string songLocal = Path.Combine(songDirectory, $"{bgName}.{exts[i]}");
                    if (File.Exists(songLocal)) return songLocal;
                }
                string hit1080 = AssetPath($"img/bg/1080/{bgName}.{exts[i]}");
                if (hit1080 != null) return hit1080;
                string hitBase = AssetPath($"img/bg/{bgName}.{exts[i]}");
                if (hitBase != null) return hitBase;
            }
            switch (side)
            {
                case ChartVisualSide.Colorless:
                    return AssetPath("img/bg/1080/epilogue.jpg") ?? AssetPath("img/bg_colorless.jpg") ?? AssetPath("img/bg/1080/base_light.jpg");
                case ChartVisualSide.Conflict:
                case ChartVisualSide.Lephon:
                    return AssetPath("img/bg/1080/base_conflict.jpg") ?? AssetPath("img/bg_byd_dark.jpg");
                default:
                    return AssetPath("img/bg/1080/base_light.jpg") ?? AssetPath("img/bg_light.jpg");
            }
        }

        private string ResolveBackgroundOverlay(string bgPath, string bgName)
        {
            string stem = !string.IsNullOrEmpty(bgPath) ? Path.GetFileNameWithoutExtension(bgPath) : bgName;
            string[] suffixes = { "_clear.png", "-clear.png", "_diamond.png", "_.png" };
            for (int i = 0; i < suffixes.Length; i++)
            {
                string hit = AssetPath($"img/bg/1080/{stem}{suffixes[i]}");
                if (hit != null) return hit;
            }
            return null;
        }

        private string ResolveTrackTexture(string bgName, ChartVisualSide side)
        {
            string lower = (bgName ?? string.Empty).ToLowerInvariant();
            if (lower.Contains("finale")) return AssetPath("img/track_finale.png") ?? AssetPath("img/track_dark.png");
            if (lower.Contains("tempest")) return AssetPath("img/track_tempestissimo.png") ?? AssetPath("img/track_dark.png");
            if (lower.Contains("pentiment")) return AssetPath("img/track_pentiment.png") ?? AssetPath("img/track_dark.png");
            if (lower.Contains("arcana")) return AssetPath("img/track_arcana.png") ?? AssetPath("img/track_dark.png");
            if (lower.Contains("rei")) return AssetPath("img/track_rei.png") ?? AssetPath("img/track.png");
            switch (side)
            {
                case ChartVisualSide.Colorless:
                    return AssetPath("img/track_colorless.png") ?? AssetPath("img/track.png");
                case ChartVisualSide.Conflict:
                case ChartVisualSide.Lephon:
                    return AssetPath("img/track_dark.png") ?? AssetPath("img/track_dark_vs.png");
                default:
                    return AssetPath("img/track.png");
            }
        }

        private static void CopyDirectoryRecursive(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (string file in Directory.GetFiles(sourceDir))
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
            foreach (string dir in Directory.GetDirectories(sourceDir))
                CopyDirectoryRecursive(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }
}
