using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.iOS.Xcode;
using UnityEngine;

namespace ArcPractice.Editor
{
    /// <summary>
    /// Locks required Info.plist keys and configures Unity-iPhone.xcodeproj (UniformTypeIdentifiers,
    /// C++17 for Signalsmith Stretch 1.3.2, header search paths, iOS 16.0 target, no bitcode)
    /// after iOS Xcode project export for iPadOS 16+ / TrollStore / GitHub Actions unsigned IPA builds.
    /// </summary>
    public sealed class iOSPostBuildProcessor : IPostprocessBuildWithReport
    {
        public int callbackOrder => 100;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.iOS)
                return;

            ApplyPostProcessToDirectory(report.summary.outputPath);
        }

        public static void ApplyPostProcessToDirectory(string outputPath)
        {
            ConfigureInfoPlist(outputPath);
            ConfigureXcodeProject(outputPath);

            if (!iOSBuildExporter.ValidateExportedXcodeProject(outputPath, out List<string> errors))
            {
                string summary = string.Join("\n - ", errors);
                throw new BuildFailedException($"[iOSPostBuildProcessor] Exported Xcode project failed preflight validation:\n - {summary}");
            }

            Debug.Log($"[iOSPostBuildProcessor] Post-processed and verified iOS Xcode project at: {outputPath}");
        }

        private static void ConfigureInfoPlist(string outputPath)
        {
            string plistPath = Path.Combine(outputPath, "Info.plist");
            if (!File.Exists(plistPath))
                throw new BuildFailedException($"[iOSPostBuildProcessor] Info.plist not found at {plistPath}");

            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            PlistElementDict root = plist.root;

            root.SetString("CFBundleDisplayName", "ArcPractice");
            root.SetBoolean("UIFileSharingEnabled", true);
            root.SetBoolean("LSSupportsOpeningDocumentsInPlace", true);
            root.SetBoolean("UISupportsDocumentBrowser", true);
            root.SetBoolean("UIRequiresFullScreen", true);
            root.SetBoolean("UIStatusBarHidden", true);
            root.SetBoolean("UIViewControllerBasedStatusBarAppearance", false);
            root.SetBoolean("CADisableMinimumFrameDurationOnPhone", true);
            root.SetBoolean("ITSAppUsesNonExemptEncryption", false);

            PlistElementArray orientations = root.CreateArray("UISupportedInterfaceOrientations");
            orientations.AddString("UIInterfaceOrientationLandscapeLeft");
            orientations.AddString("UIInterfaceOrientationLandscapeRight");

            PlistElementArray ipadOrientations = root.CreateArray("UISupportedInterfaceOrientations~ipad");
            ipadOrientations.AddString("UIInterfaceOrientationLandscapeLeft");
            ipadOrientations.AddString("UIInterfaceOrientationLandscapeRight");

            plist.WriteToFile(plistPath);
            Debug.Log($"[iOSPostBuildProcessor] Locked required Info.plist keys at {plistPath}");
        }

        private static void ConfigureXcodeProject(string outputPath)
        {
            string pbxPath = PBXProject.GetPBXProjectPath(outputPath);
            if (!File.Exists(pbxPath))
                throw new BuildFailedException($"[iOSPostBuildProcessor] project.pbxproj not found at {pbxPath}");

            var pbx = new PBXProject();
            pbx.ReadFromFile(pbxPath);

            string mainTarget = pbx.GetUnityMainTargetGuid();
            string frameworkTarget = pbx.GetUnityFrameworkTargetGuid();
            string projectGuid = pbx.ProjectGuid();

            // Required frameworks for iOSDocumentPicker.mm (UTTypeZIP/UTTypeFolder/UTTypeImage) & audio
            pbx.AddFrameworkToProject(frameworkTarget, "UniformTypeIdentifiers.framework", false);
            pbx.AddFrameworkToProject(frameworkTarget, "AudioToolbox.framework", false);
            pbx.AddFrameworkToProject(frameworkTarget, "AVFoundation.framework", false);

            // C++17 & header search paths for Signalsmith Stretch 1.3.2 + stb_vorbis bridge
            pbx.SetBuildProperty(frameworkTarget, "CLANG_CXX_LANGUAGE_STANDARD", "gnu++17");
            pbx.SetBuildProperty(frameworkTarget, "CLANG_CXX_LIBRARY", "libc++");
            pbx.AddBuildProperty(frameworkTarget, "HEADER_SEARCH_PATHS", "$(SRCROOT)/Libraries/Plugins/iOS/ArcPracticeAudio");
            pbx.AddBuildProperty(frameworkTarget, "HEADER_SEARCH_PATHS", "$(SRCROOT)/Libraries/Plugins/iOS/ArcPracticeAudio/include");

            // Disable deprecated Bitcode, pin iOS 16.0, and keep signing clean for unsigned CI / TrollStore builds
            string[] allTargets = { projectGuid, mainTarget, frameworkTarget };
            for (int i = 0; i < allTargets.Length; i++)
            {
                string t = allTargets[i];
                if (string.IsNullOrEmpty(t)) continue;
                pbx.SetBuildProperty(t, "ENABLE_BITCODE", "NO");
                pbx.SetBuildProperty(t, "IPHONEOS_DEPLOYMENT_TARGET", "16.0");
                pbx.SetBuildProperty(t, "SUPPORTS_MACCATALYST", "NO");
                pbx.SetBuildProperty(t, "DEVELOPMENT_TEAM", "");
            }

            pbx.WriteToFile(pbxPath);
            Debug.Log($"[iOSPostBuildProcessor] Configured Xcode targets (UniformTypeIdentifiers, gnu++17, iOS 16.0, ENABLE_BITCODE=NO) at {pbxPath}");
        }
    }
}
