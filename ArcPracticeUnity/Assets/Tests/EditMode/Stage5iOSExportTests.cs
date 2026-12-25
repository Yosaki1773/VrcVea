using System.Collections.Generic;
using System.IO;
using ArcPractice.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace ArcPractice.Tests
{
    public sealed class Stage5iOSExportTests
    {
        [Test]
        public void NativeIOSPlugins_ExistAndDeclareExternCAndSeparatedPickers()
        {
            string pluginsRoot = Path.Combine(Application.dataPath, "Plugins", "iOS");
            string pickerPath = Path.Combine(pluginsRoot, "iOSDocumentPicker.mm");
            string dspPath = Path.Combine(pluginsRoot, "ArcPracticeAudio", "arc_signalsmith_dsp.cpp");
            string vorbisBridgePath = Path.Combine(pluginsRoot, "ArcPracticeAudio", "arc_stb_vorbis_bridge.c");
            string vorbisCorePath = Path.Combine(pluginsRoot, "ArcPracticeAudio", "stb_vorbis.c");

            Assert.IsTrue(File.Exists(pickerPath), "Missing iOSDocumentPicker.mm");
            Assert.IsTrue(File.Exists(dspPath), "Missing arc_signalsmith_dsp.cpp");
            Assert.IsTrue(File.Exists(vorbisBridgePath), "Missing arc_stb_vorbis_bridge.c");
            Assert.IsTrue(File.Exists(vorbisCorePath), "Missing stb_vorbis.c");

            string pickerSrc = File.ReadAllText(pickerPath);
            Assert.IsTrue(pickerSrc.Contains("extern \"C\""), "iOSDocumentPicker.mm must declare Unity C symbols inside extern \"C\"");
            Assert.IsTrue(pickerSrc.Contains("arc_ios_pick_zip_file"), "Missing separated ZIP picker entrypoint");
            Assert.IsTrue(pickerSrc.Contains("arc_ios_pick_folder"), "Missing separated Folder picker entrypoint");
            Assert.IsTrue(pickerSrc.Contains("@[UTTypeZIP, UTTypeArchive]"), "ZIP picker must only request ZIP/Archive UTTypes");
            Assert.IsTrue(pickerSrc.Contains("@[UTTypeFolder]"), "Folder picker must only request Folder UTType");
        }

        [Test]
        public void LinkXml_AndGitHubActionsWorkflow_ExistAndVerifyRequiredInfoPlistKeys()
        {
            string linkXml = Path.Combine(Application.dataPath, "link.xml");
            Assert.IsTrue(File.Exists(linkXml), "Assets/link.xml must exist to preserve runtime assemblies under IL2CPP");
            string linkText = File.ReadAllText(linkXml);
            Assert.IsTrue(linkText.Contains("ArcPractice.Runtime"));
            Assert.IsTrue(linkText.Contains("System.IO.Compression"));

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string workflowPath = Path.Combine(repoRoot, ".github", "workflows", "unity-ios-unsigned-ipa.yml");
            Assert.IsTrue(File.Exists(workflowPath), "Missing .github/workflows/unity-ios-unsigned-ipa.yml");
            string wf = File.ReadAllText(workflowPath);
            Assert.IsTrue(wf.Contains("runs-on: macos-latest"));
            Assert.IsTrue(wf.Contains("UIFileSharingEnabled"));
            Assert.IsTrue(wf.Contains("LSSupportsOpeningDocumentsInPlace"));
            Assert.IsTrue(wf.Contains("UISupportsDocumentBrowser"));
            Assert.IsTrue(wf.Contains("UIRequiresFullScreen"));
            Assert.IsTrue(wf.Contains("UIStatusBarHidden"));
            Assert.IsTrue(wf.Contains("CADisableMinimumFrameDurationOnPhone"));
            Assert.IsTrue(wf.Contains("arc_audio_render_ogg_to_float_wav"));
            Assert.IsTrue(wf.Contains("ArcPractice-Unity-unsigned.ipa"));
        }

        [Test]
        public void ExportedIOSXcodeProject_WhenPresent_PassesAllPreflightChecks()
        {
            string exportPath = iOSBuildExporter.DefaultExportFullPath;
            if (!Directory.Exists(exportPath))
            {
                Assert.Ignore($"Skipping local Xcode export check; directory not present at {exportPath}");
                return;
            }

            bool ok = iOSBuildExporter.ValidateExportedXcodeProject(exportPath, out List<string> errors);
            Assert.IsTrue(ok, "Exported iOS Xcode project failed preflight validation:\n - " + string.Join("\n - ", errors));
        }

        [Test]
        public void CustomRuntimeShaders_AreRegisteredInAlwaysIncludedShaders()
        {
            var graphicsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            Assert.IsNotNull(graphicsAssets);
            Assert.Greater(graphicsAssets.Length, 0);

            var so = new SerializedObject(graphicsAssets[0]);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            Assert.IsNotNull(prop);

            var includedNames = new HashSet<string>();
            for (int i = 0; i < prop.arraySize; i++)
            {
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue is Shader s)
                    includedNames.Add(s.name);
            }

            foreach (string required in iOSBuildExporter.RequiredRuntimeShaderNames)
            {
                Assert.IsTrue(
                    includedNames.Contains(required),
                    $"Custom shader '{required}' must be in GraphicsSettings AlwaysIncludedShaders to avoid iOS startup black screen.");
            }
        }

        [Test]
        public void IOSPlayerSettings_MatchStage5Requirements()
        {
            Assert.AreEqual("com.arcpractice.app", PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.iOS));
            Assert.AreEqual("16.0", PlayerSettings.iOS.targetOSVersionString);
            Assert.IsTrue(PlayerSettings.iOS.requiresFullScreen);
            Assert.IsTrue(PlayerSettings.statusBarHidden);
            Assert.IsFalse(PlayerSettings.allowedAutorotateToPortrait);
            Assert.IsFalse(PlayerSettings.allowedAutorotateToPortraitUpsideDown);
            Assert.IsTrue(PlayerSettings.allowedAutorotateToLandscapeLeft);
            Assert.IsTrue(PlayerSettings.allowedAutorotateToLandscapeRight);
        }
    }
}
