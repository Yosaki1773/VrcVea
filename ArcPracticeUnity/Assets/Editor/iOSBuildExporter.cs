using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ArcPractice.Editor
{
    /// <summary>
    /// Stage 5 one-click iOS PlayerSettings configurator, Xcode project exporter, and preflight validator.
    /// Supports both Editor MenuItems and headless `-executeMethod ArcPractice.Editor.iOSBuildExporter.ExportForCI`.
    /// </summary>
    public static class iOSBuildExporter
    {
        public const string DefaultExportRelativePath = "Builds/iOS-Xcode";
        public const string BundleId = "com.arcpractice.app";
        public const string TargetIOSVersion = "16.0";

        public static readonly string[] RequiredRuntimeShaderNames =
        {
            "ArcPractice/Track",
            "ArcPractice/Note",
            "ArcPractice/Arc",
            "ArcPractice/ArcTap",
            "ArcPractice/AlphaVfx",
            "ArcPractice/AdditiveVfx",
            "ArcPractice/Background",
            "ArcPractice/BitmapText"
        };

        public static string DefaultExportFullPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultExportRelativePath));

        [MenuItem("ArcPractice/iOS/Apply Recommended iOS PlayerSettings", priority = 10)]
        public static void ApplyRecommendedIOSPlayerSettings()
        {
            PlayerSettings.companyName = "ArcPractice";
            PlayerSettings.productName = "ArcPractice";
            PlayerSettings.bundleVersion = "1.0.0";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, BundleId);
            PlayerSettings.iOS.buildNumber = "1";

            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetArchitecture(NamedBuildTarget.iOS, 1); // ARM64
            PlayerSettings.iOS.targetOSVersionString = TargetIOSVersion;
            PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;

            // Lock landscape orientation with auto-rotation between LandscapeLeft and LandscapeRight
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            PlayerSettings.iOS.requiresFullScreen = true;
            PlayerSettings.statusBarHidden = true;
            PlayerSettings.iOS.deferSystemGesturesMode = UnityEngine.iOS.SystemGestureDeferMode.All;
            PlayerSettings.iOS.appleEnableAutomaticSigning = false;
            PlayerSettings.iOS.appleDeveloperTeamID = "";

            // Preserve runtime & audio/zip assemblies cleanly under IL2CPP
            PlayerSettings.stripEngineCode = false;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.iOS, ManagedStrippingLevel.Minimal);

            // Enable ProMotion 120Hz display support in PlayerSettings serialized property if present
            TrySetSerializedPlayerSetting("appleEnableProMotion", 1);

            EnsurePracticeSceneInBuildSettings();
            EnsureNativeIOSPluginImporters();
            EnsureCustomShadersAlwaysIncluded();

            AssetDatabase.SaveAssets();
            Debug.Log("[iOSBuildExporter] Applied recommended iOS 16+ / ARM64 / IL2CPP / ProMotion / Landscape PlayerSettings.");
        }

        [MenuItem("ArcPractice/iOS/Export iOS Xcode Project (Release)", priority = 20)]
        public static void ExportIOSXcodeProjectRelease()
        {
            ExportIOSXcodeProject(DefaultExportFullPath, developmentBuild: false);
        }

        [MenuItem("ArcPractice/iOS/Validate Last Exported Xcode Project", priority = 30)]
        public static void ValidateLastExportedXcodeProjectMenu()
        {
            string path = DefaultExportFullPath;
            if (ValidateExportedXcodeProject(path, out List<string> errors))
            {
                Debug.Log($"[iOSBuildExporter] Preflight validation PASSED for {path}");
            }
            else
            {
                Debug.LogError($"[iOSBuildExporter] Preflight validation FAILED for {path}:\n - " + string.Join("\n - ", errors));
            }
        }

        /// <summary>
        /// Batchmode entry point:
        /// Unity -batchmode -nographics -quit -projectPath ArcPracticeUnity -executeMethod ArcPractice.Editor.iOSBuildExporter.ExportForCI
        /// </summary>
        public static void ExportForCI()
        {
            string outPath = DefaultExportFullPath;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "-exportPath", StringComparison.OrdinalIgnoreCase))
                {
                    outPath = Path.GetFullPath(args[i + 1]);
                    break;
                }
            }

            BuildReport report = ExportIOSXcodeProject(outPath, developmentBuild: false);
            if (report == null || report.summary.result != BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }

        public static BuildReport ExportIOSXcodeProject(string exportDirectory, bool developmentBuild)
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.iOS, BuildTarget.iOS))
            {
                Debug.LogError("[iOSBuildExporter] iOS Build Support module is not installed in this Unity Editor.");
                return null;
            }

            ApplyRecommendedIOSPlayerSettings();

            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled && !string.IsNullOrEmpty(s.path))
                .Select(s => s.path)
                .ToArray();
            if (scenes.Length == 0)
            {
                Debug.LogError("[iOSBuildExporter] No enabled scenes found in EditorBuildSettings.");
                return null;
            }

            Directory.CreateDirectory(exportDirectory);

            var buildOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = exportDirectory,
                target = BuildTarget.iOS,
                targetGroup = BuildTargetGroup.iOS,
                options = developmentBuild ? BuildOptions.Development : BuildOptions.None
            };

            Debug.Log($"[iOSBuildExporter] Exporting iOS Xcode project to '{exportDirectory}' ({scenes.Length} scene(s))...");
            BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
            Debug.Log($"[iOSBuildExporter] Build finished: result={report.summary.result}, errors={report.summary.totalErrors}, warnings={report.summary.totalWarnings}, time={report.summary.totalTime}");

            if (report.summary.result == BuildResult.Succeeded)
            {
                if (ValidateExportedXcodeProject(exportDirectory, out List<string> errors))
                    Debug.Log($"[iOSBuildExporter] Post-export validation PASSED ({exportDirectory}).");
                else
                    Debug.LogError("[iOSBuildExporter] Post-export validation FAILED:\n - " + string.Join("\n - ", errors));
            }

            return report;
        }

        /// <summary>
        /// Pure-C# preflight validator for an exported Unity iOS Xcode project.
        /// Verifies Info.plist keys, landscape orientations, Xcode target frameworks/C++17 flags,
        /// and bundled native audio + document picker sources.
        /// </summary>
        public static bool ValidateExportedXcodeProject(string xcodeDir, out List<string> errors)
        {
            errors = new List<string>();
            if (string.IsNullOrEmpty(xcodeDir) || !Directory.Exists(xcodeDir))
            {
                errors.Add($"Export directory not found: '{xcodeDir}'");
                return false;
            }

            string plistPath = Path.Combine(xcodeDir, "Info.plist");
            if (!File.Exists(plistPath))
            {
                errors.Add($"Missing Info.plist at '{plistPath}'");
            }
            else
            {
                string plist = File.ReadAllText(plistPath);
                string[] requiredBoolKeys =
                {
                    "UIFileSharingEnabled",
                    "LSSupportsOpeningDocumentsInPlace",
                    "UISupportsDocumentBrowser",
                    "UIRequiresFullScreen",
                    "UIStatusBarHidden",
                    "CADisableMinimumFrameDurationOnPhone"
                };

                for (int i = 0; i < requiredBoolKeys.Length; i++)
                {
                    string key = requiredBoolKeys[i];
                    var rx = new Regex($@"<key>{Regex.Escape(key)}</key>\s*<true\s*/>", RegexOptions.Singleline);
                    if (!rx.IsMatch(plist))
                        errors.Add($"Info.plist missing '{key} = true'");
                }

                if (!plist.Contains("UIInterfaceOrientationLandscapeLeft") || !plist.Contains("UIInterfaceOrientationLandscapeRight"))
                    errors.Add("Info.plist missing required Landscape orientations (LandscapeLeft + LandscapeRight)");
                if (!plist.Contains("UISupportedInterfaceOrientations~ipad"))
                    errors.Add("Info.plist missing UISupportedInterfaceOrientations~ipad");
            }

            string pbxPath = Path.Combine(xcodeDir, "Unity-iPhone.xcodeproj", "project.pbxproj");
            if (!File.Exists(pbxPath))
            {
                errors.Add($"Missing Unity-iPhone.xcodeproj/project.pbxproj at '{pbxPath}'");
            }
            else
            {
                string pbx = File.ReadAllText(pbxPath);
                string[] requiredTokens =
                {
                    "UniformTypeIdentifiers.framework",
                    "gnu++17",
                    "ENABLE_BITCODE = NO",
                    "iOSDocumentPicker.mm",
                    "arc_signalsmith_dsp.cpp",
                    "arc_stb_vorbis_bridge.c",
                    "stb_vorbis.c"
                };
                for (int i = 0; i < requiredTokens.Length; i++)
                {
                    if (!pbx.Contains(requiredTokens[i]))
                        errors.Add($"project.pbxproj missing required entry '{requiredTokens[i]}'");
                }
            }

            string[] requiredPluginFiles =
            {
                Path.Combine("Libraries", "Plugins", "iOS", "iOSDocumentPicker.mm"),
                Path.Combine("Libraries", "Plugins", "iOS", "ArcPracticeAudio", "arc_signalsmith_dsp.cpp"),
                Path.Combine("Libraries", "Plugins", "iOS", "ArcPracticeAudio", "arc_stb_vorbis_bridge.c"),
                Path.Combine("Libraries", "Plugins", "iOS", "ArcPracticeAudio", "stb_vorbis.c"),
                Path.Combine("Libraries", "Plugins", "iOS", "ArcPracticeAudio", "signalsmith-stretch.h"),
                Path.Combine("Libraries", "Plugins", "iOS", "ArcPracticeAudio", "include", "arc_signalsmith_dsp.h"),
                Path.Combine("Libraries", "Plugins", "iOS", "ArcPracticeAudio", "include", "arc_stb_vorbis_bridge.h"),
                Path.Combine("Libraries", "Plugins", "iOS", "ArcPracticeAudio", "signalsmith-linear", "stft.h")
            };

            for (int i = 0; i < requiredPluginFiles.Length; i++)
            {
                string full = Path.Combine(xcodeDir, requiredPluginFiles[i]);
                if (!File.Exists(full))
                    errors.Add($"Missing exported native plugin file: '{requiredPluginFiles[i]}'");
            }

            // Verify all custom runtime shaders survived build stripping inside Data/
            string dataDir = Path.Combine(xcodeDir, "Data");
            if (!Directory.Exists(dataDir))
            {
                errors.Add("Missing Unity Data directory in exported Xcode project.");
            }
            else
            {
                string[] assetFiles = Directory.GetFiles(dataDir)
                    .Where(f =>
                    {
                        string n = Path.GetFileName(f);
                        return n.StartsWith("globalgamemanagers", StringComparison.OrdinalIgnoreCase)
                            || n.StartsWith("resources.assets", StringComparison.OrdinalIgnoreCase)
                            || n.StartsWith("sharedassets", StringComparison.OrdinalIgnoreCase)
                            || n.Equals("level0", StringComparison.OrdinalIgnoreCase);
                    })
                    .ToArray();

                var foundShaders = new HashSet<string>(StringComparer.Ordinal);
                for (int f = 0; f < assetFiles.Length; f++)
                {
                    string ascii = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(assetFiles[f]));
                    for (int s = 0; s < RequiredRuntimeShaderNames.Length; s++)
                    {
                        if (ascii.Contains(RequiredRuntimeShaderNames[s]))
                            foundShaders.Add(RequiredRuntimeShaderNames[s]);
                    }
                }

                for (int s = 0; s < RequiredRuntimeShaderNames.Length; s++)
                {
                    if (!foundShaders.Contains(RequiredRuntimeShaderNames[s]))
                        errors.Add($"Stripped runtime shader '{RequiredRuntimeShaderNames[s]}' not found in exported Data/ assets (must be in GraphicsSettings AlwaysIncludedShaders)");
                }
            }

            return errors.Count == 0;
        }

        private static void EnsurePracticeSceneInBuildSettings()
        {
            const string scenePath = PracticeSceneBuilder.PracticeScenePath;
            if (!File.Exists(Path.Combine(Application.dataPath, "..", scenePath))) return;
            var existing = EditorBuildSettings.scenes;
            if (existing != null && existing.Any(s => s.enabled && s.path == scenePath))
                return;
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
        }

        public static void EnsureCustomShadersAlwaysIncluded()
        {
            var graphicsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAssets == null || graphicsAssets.Length == 0) return;

            var so = new SerializedObject(graphicsAssets[0]);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null || !prop.isArray) return;

            var existing = new HashSet<UnityEngine.Object>();
            for (int i = 0; i < prop.arraySize; i++)
            {
                var elem = prop.GetArrayElementAtIndex(i).objectReferenceValue;
                if (elem != null) existing.Add(elem);
            }

            bool changed = false;
            string[] shaderGuids = AssetDatabase.FindAssets("t:Shader", new[] { "Assets/Shaders" });
            for (int i = 0; i < shaderGuids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(shaderGuids[i]);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader != null && existing.Add(shader))
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
                    changed = true;
                }
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[iOSBuildExporter] Registered all Assets/Shaders/*.shader into GraphicsSettings AlwaysIncludedShaders.");
            }
        }

        private static void EnsureNativeIOSPluginImporters()
        {
            string[] guids = AssetDatabase.FindAssets("", new[] { "Assets/Plugins/iOS" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (AssetImporter.GetAtPath(path) is PluginImporter pi)
                {
                    bool changed = false;
                    if (pi.GetCompatibleWithAnyPlatform()) { pi.SetCompatibleWithAnyPlatform(false); changed = true; }
                    if (pi.GetCompatibleWithEditor()) { pi.SetCompatibleWithEditor(false); changed = true; }
                    if (!pi.GetCompatibleWithPlatform(BuildTarget.iOS)) { pi.SetCompatibleWithPlatform(BuildTarget.iOS, true); changed = true; }
                    if (changed) pi.SaveAndReimport();
                }
            }
        }

        private static void TrySetSerializedPlayerSetting(string propertyName, int value)
        {
            try
            {
                var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
                if (assets == null || assets.Length == 0) return;
                var so = new SerializedObject(assets[0]);
                var prop = so.FindProperty(propertyName);
                if (prop != null && prop.propertyType == SerializedPropertyType.Integer)
                {
                    prop.intValue = value;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                else if (prop != null && prop.propertyType == SerializedPropertyType.Boolean)
                {
                    prop.boolValue = value != 0;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            catch { }
        }
    }
}
