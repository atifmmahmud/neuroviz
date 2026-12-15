using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NeuroViz.EditorTools
{
    /// <summary>
    /// One-click WebGL build for albissus.ca/neuroviz <br/>
    ///     NeuroViz > Build > WebGL for albissus.ca builds <see cref="SCENE_PATH"/> with the Albissus WebGL template
    ///     into the albissus.github.io repo's neuroviz folder (next to this repo), ready to commit and push. <br/>
    /// It doesn't change the scene list in Build Settings. It does set the WebGL template, Gzip compression and
    /// decompression fallback in Player Settings, because GitHub Pages needs those
    /// </summary>
    public static class NeuroVizWebGLBuilder
    {
        /// <summary>
        /// The scene that goes in the build
        /// </summary>
        private const string SCENE_PATH = "Assets/Scenes/v2/v2_TEST.unity";

        /// <summary>
        /// WebGL template in Assets/WebGLTemplates
        /// </summary>
        private const string TEMPLATE = "PROJECT:Albissus";

        /// <summary>
        /// Output folder, relative to the Unity project folder (NeuroViz-Unity): D:/Career/Albissus/albissus.github.io/neuroviz
        /// </summary>
        private const string OUTPUT_RELATIVE = "../../albissus.github.io/neuroviz";

        [MenuItem("NeuroViz/Build/WebGL for albissus.ca")]
        public static void Build()
        {
            string projectFolder = Path.GetDirectoryName(Application.dataPath);
            string output = Path.GetFullPath(Path.Combine(projectFolder, OUTPUT_RELATIVE));
            string siteFolder = Path.GetDirectoryName(output);

            if (!Directory.Exists(siteFolder))
            {
                EditorUtility.DisplayDialog("WebGL build", "Couldn't find the albissus.github.io folder at:\n" + siteFolder, "OK");
                return;
            }
            if (!File.Exists(Path.Combine(projectFolder, SCENE_PATH)))
            {
                EditorUtility.DisplayDialog("WebGL build", "Couldn't find the scene " + SCENE_PATH, "OK");
                return;
            }

            // Build from what's saved on disk, so make sure open changes are saved first
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            PlayerSettings.WebGL.template = TEMPLATE;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true; // GitHub Pages can't send the headers compressed files need

            var options = new BuildPlayerOptions
            {
                scenes = new[] { SCENE_PATH },
                locationPathName = output,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            string message = summary.result == BuildResult.Succeeded
                ? $"Build succeeded in {summary.totalTime:mm\\:ss}.\n\nOutput: {output}\nSize: {summary.totalSize / (1024f * 1024f):0.0} MB\n\nCommit and push albissus.github.io to publish it at albissus.ca/neuroviz."
                : $"Build {summary.result} with {summary.totalErrors} error(s). See the Console for details.";

            Debug.Log("[NeuroVizWebGLBuilder] " + message.Replace("\n", " "));
            EditorUtility.DisplayDialog("WebGL build", message, "OK");
        }

        [MenuItem("NeuroViz/Build/WebGL for albissus.ca", true)]
        private static bool ValidateNotPlaying() => !EditorApplication.isPlaying && !BuildPipeline.isBuildingPlayer;
    }
}
