using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CoinChain.EditorTools
{
    /// <summary>
    /// Headless project setup and WebGL build.
    ///   Unity.exe -batchmode -quit -projectPath Unity -executeMethod CoinChain.EditorTools.Builder.Setup     -logFile setup.log
    ///   Unity.exe -batchmode -quit -projectPath Unity -buildTarget WebGL -executeMethod CoinChain.EditorTools.Builder.BuildWebGL -logFile build.log
    /// </summary>
    public static class Builder
    {
        const string ScenePath = "Assets/Scenes/Main.unity";
        const string OutDir = "Build/WebGL";

        public static void Setup()
        {
            CopyLevelData();
            ImportArt();
            EnsureScene();
            ApplyPlayerSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("CoinChain setup: OK");
        }

        /// <summary>Levels/*.json (the single source, also read by the simulator) -> Assets/Resources/CoinChainData as TextAssets.</summary>
        public static void CopyLevelData()
        {
            const string dst = "Assets/Resources/CoinChainData";
            Directory.CreateDirectory(dst);
            foreach (var name in new[] { "campaign.json", "rooms.json" })
            {
                string src = Path.GetFullPath(Path.Combine("..", "Levels", name));
                if (!File.Exists(src)) { Debug.LogError("CoinChain: missing " + src); continue; }
                string to = dst + "/" + name;
                if (!File.Exists(to) || File.ReadAllText(to) != File.ReadAllText(src)) File.Copy(src, to, true);
                AssetDatabase.ImportAsset(to, ImportAssetOptions.ForceSynchronousImport);
            }
            Debug.Log("CoinChain levels: copied campaign.json + rooms.json into " + dst);
        }

        /// <summary>Re-import the art Tools/import-art.py wrote and (re)build the TMP fonts when needed.</summary>
        public static void ImportArt()
        {
            ArtImport.ReimportAll();
            bool fontsMissing = AssetDatabase.FindAssets("t:TMP_FontAsset", new[] { "Assets/Art/Resources/CoinChainFonts" }).Length < 3;
            if (fontsMissing || System.Environment.GetCommandLineArgs().Contains("-rebuildFonts")) FontBuilder.Build();
            Debug.Log("CoinChain art: atlas pages=" + AssetDatabase.FindAssets("t:Texture2D", new[] { ArtImport.ArtDir }).Length
                      + " fonts=" + AssetDatabase.FindAssets("t:TMP_FontAsset", new[] { "Assets/Art/Resources/CoinChainFonts" }).Length);
        }

        static void EnsureScene()
        {
            Directory.CreateDirectory("Assets/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // The scene is (almost) empty: one object whose GameApp builds camera, canvas, board and HUD at runtime.
            var go = new GameObject("CoinChain");
            go.AddComponent<CoinChain.Game.GameApp>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        static void ApplyPlayerSettings()
        {
            PlayerSettings.companyName = "Prototype";
            PlayerSettings.productName = "CoinChain";
            PlayerSettings.bundleVersion = "0.1.0";
            PlayerSettings.runInBackground = true;
            PlayerSettings.colorSpace = ColorSpace.Gamma;
            PlayerSettings.SplashScreen.show = false;
            // gzip + JS decompression fallback: works from a plain static server (no Content-Encoding headers needed)
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = false;
            PlayerSettings.WebGL.nameFilesAsHashes = false;
            PlayerSettings.WebGL.template = "PROJECT:CoinChain";
            // CC_DEBUG_BUILD=1: managed stack traces in the browser console (bigger, slower build; for diagnosing only)
            PlayerSettings.WebGL.exceptionSupport = System.Environment.GetEnvironmentVariable("CC_DEBUG_BUILD") == "1"
                ? WebGLExceptionSupport.FullWithStacktrace : WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Low);
            PlayerSettings.defaultWebScreenWidth = 450;
            PlayerSettings.defaultWebScreenHeight = 975;
        }

        public static void BuildWebGL()
        {
            try
            {
                Setup();
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
                    EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL);
                var opts = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = OutDir,
                    target = BuildTarget.WebGL,
                    targetGroup = BuildTargetGroup.WebGL,
                    options = BuildOptions.None,
                };
                var report = BuildPipeline.BuildPlayer(opts);
                var s = report.summary;
                Debug.Log("CoinChain build: " + s.result + " errors=" + s.totalErrors + " warnings=" + s.totalWarnings
                          + " size=" + s.totalSize + " time=" + s.totalTime + " out=" + Path.GetFullPath(OutDir));
                if (s.result != BuildResult.Succeeded) EditorApplication.Exit(1);
            }
            catch (Exception e)
            {
                Debug.LogError("CoinChain build failed: " + e);
                EditorApplication.Exit(1);
            }
        }
    }
}
