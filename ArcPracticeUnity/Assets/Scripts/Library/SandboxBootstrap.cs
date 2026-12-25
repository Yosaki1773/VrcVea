using System;
using System.IO;
using UnityEngine;

namespace ArcPractice.Library
{
    /// <summary>
    /// Ensures visible top-level folders (Inbox, SkinAssets) and a readme file exist in
    /// Application.persistentDataPath on first launch so iPadOS Files app indexes the sandbox immediately.
    /// </summary>
    public static class SandboxBootstrap
    {
        public static string RootPath => Application.persistentDataPath;
        public static string InboxPath => Path.Combine(RootPath, "Inbox");
        public static string SkinAssetsPath => Path.Combine(RootPath, "SkinAssets");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void EnsureSandboxDirectories()
        {
            try
            {
                Directory.CreateDirectory(InboxPath);
                Directory.CreateDirectory(SkinAssetsPath);

                string readmePath = Path.Combine(RootPath, "使用说明.txt");
                if (!File.Exists(readmePath))
                {
                    File.WriteAllText(
                        readmePath,
                        "ArcPractice 本地文件目录说明：\n" +
                        "1. Inbox/：将 .zip 谱面包或整曲文件夹放入此目录，在应用内点击扫描导入。\n" +
                        "2. SkinAssets/：放置自定义视觉/音频皮肤素材包。\n"
                    );
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SandboxBootstrap] Failed to initialize sandbox directories: {ex.Message}");
            }
        }
    }
}
