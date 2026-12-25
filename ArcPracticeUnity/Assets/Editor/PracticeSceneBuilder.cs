using System.IO;
using ArcPractice.Gameplay3D;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ArcPractice.Editor
{
    /// <summary>
    /// One-click generators for Assets/Scenes/PracticeScene.unity supporting both
    /// 4K Light (Vulcānus FTR) and 6K Colorless (Testify BYD 3.aff via songlist).
    /// </summary>
    public static class PracticeSceneBuilder
    {
        public const string PracticeScenePath = "Assets/Scenes/PracticeScene.unity";

        [MenuItem("ArcPractice/Build & Open PracticeScene (Vulcanus FTR)")]
        public static void BuildAndOpenVulcanusScene()
        {
            BuildScene(controller =>
            {
                controller.SonglistRelativePath = "";
                controller.SonglistSongId = "";
                controller.DifficultyRatingClass = 2;
                controller.ChartRelativePath = "- Rotaeno/rotaeno_vulcanus/2.aff";
                controller.AudioRelativePath = "- Rotaeno/rotaeno_vulcanus/base.ogg";
                controller.JacketRelativePath = "- Rotaeno/rotaeno_vulcanus/1080_base.jpg";
                controller.SongTitle = "Vulcānus";
                controller.SongArtist = "Team Grimoire vs Aoi";
                controller.DifficultyLabel = "Future 10+";
                controller.ChartDesigner = "Volution IV";
                controller.BackgroundName = "vulcanus";
                controller.SongSide = 0;
                controller.ConfiguredBaseBpm = 212.0;
                controller.AutoPlay = true;
                controller.BaseScrollSpeed = 4.5f;
                controller.RateCenti = 100;
            });
        }

        [MenuItem("ArcPractice/Build & Open PracticeScene (Testify BYD 6K)")]
        public static void BuildAndOpenTestify6KScene()
        {
            BuildScene(controller =>
            {
                controller.SonglistRelativePath = "songlist";
                controller.SonglistSongId = "tastify";
                controller.DifficultyRatingClass = 3;
                controller.ChartRelativePath = "- Final Verdict/finale_testify/3.aff";
                controller.AudioRelativePath = "- Final Verdict/finale_testify/base.ogg";
                controller.JacketRelativePath = "- Final Verdict/finale_testify/1080_base.jpg";
                controller.SongTitle = "Testify";
                controller.SongArtist = "void (Mournfinale) feat. 星熊南巫";
                controller.DifficultyLabel = "Beyond 12";
                controller.ChartDesigner = "Silent¦END";
                controller.BackgroundName = "testify";
                controller.SongSide = 2;
                controller.ConfiguredBaseBpm = 178.0;
                controller.AutoPlay = true;
                controller.BaseScrollSpeed = 4.5f;
                controller.RateCenti = 100;
            });
        }

        private static void BuildScene(System.Action<PracticeGameplayController> configure)
        {
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "Scenes"));

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 10000f;
            cam.fieldOfView = 50f;
            camGo.transform.position = new Vector3(0f, 9.0f, 9.0f);
            camGo.transform.LookAt(new Vector3(0f, -5.5f, -20f), Vector3.up);
            camGo.AddComponent<AudioListener>();

            var controllerGo = new GameObject("PracticeGameplayController");
            var controller = controllerGo.AddComponent<PracticeGameplayController>();
            configure(controller);

            EditorSceneManager.SaveScene(scene, PracticeScenePath);

            var buildScenes = new[] { new EditorBuildSettingsScene(PracticeScenePath, true) };
            EditorBuildSettings.scenes = buildScenes;

            AssetDatabase.SaveAssets();
            Debug.Log($"[PracticeSceneBuilder] Saved and registered {PracticeScenePath} ({controller.SongTitle} - {controller.DifficultyLabel})");
        }
    }
}
