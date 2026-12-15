using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NeuroViz.EditorTools
{
    /// <summary>
    /// Builds the code-generated UI into the open scene as real GameObjects, so it can be seen and edited in Edit mode: <br/>
    ///     <see cref="BrainRegionDragger"/>: "Drag parts" checkbox + Reset button <br/>
    ///     <see cref="ControlsHelpPanel"/>: controls card + "? Controls" button <br/>
    ///     <see cref="BrainRegionSearch"/>: search field + suggestion dropdown <br/>
    ///     <see cref="BrainRegionPanel"/>: footer <br/>
    ///     <see cref="FullscreenButton"/>: fullscreen button in the bottom-right corner <br/>
    /// NeuroViz > UI > Build Scene UI only builds what's missing, so edits to existing UI are kept. <br/>
    /// NeuroViz > UI > Rebuild Scene UI deletes the generated UI and builds it again from the code defaults. <br/>
    /// Both are undoable in one step. Save the scene afterwards to keep the result
    /// </summary>
    public static class SceneUIBuilder
    {
        private const string UNDO_NAME = "Build Scene UI";

        [MenuItem("NeuroViz/UI/Build Scene UI")]
        public static void BuildMissing() => Build(rebuild: false);

        [MenuItem("NeuroViz/UI/Rebuild Scene UI")]
        public static void Rebuild()
        {
            bool confirmed = EditorUtility.DisplayDialog(
                "Rebuild Scene UI",
                "This deletes the generated UI (Drag parts panel, Controls card, search bar, footer, fullscreen button) and builds it again from the code defaults.\n\n" +
                "Any changes you made to those objects in the editor will be lost (you can still undo).",
                "Rebuild", "Cancel");
            if (confirmed) Build(rebuild: true);
        }

        [MenuItem("NeuroViz/UI/Build Scene UI", true)]
        [MenuItem("NeuroViz/UI/Rebuild Scene UI", true)]
        private static bool ValidateNotPlaying() => !EditorApplication.isPlaying;

        private static void Build(bool rebuild)
        {
            Undo.SetCurrentGroupName(UNDO_NAME);
            int undoGroup = Undo.GetCurrentGroup();

            var built = new List<string>();
            var skipped = new List<string>();

            foreach (BrainRegionDragger dragger in FindAll<BrainRegionDragger>())
            {
                if (dragger.HasUI && !rebuild) { skipped.Add("Drag parts panel"); continue; }
                Undo.RecordObject(dragger, UNDO_NAME);
                if (rebuild)
                {
                    Transform panelRoot = dragger.enableToggle != null ? dragger.enableToggle.transform.parent
                        : dragger.resetButton != null ? dragger.resetButton.transform.parent : null;
                    DestroyGenerated(panelRoot, "DragControls");
                    dragger.enableToggle = null;
                    dragger.resetButton = null;
                }
                RegisterBuilt(dragger, dragger.BuildUI(), "Drag parts panel", built);
            }

            foreach (ControlsHelpPanel help in FindAll<ControlsHelpPanel>())
            {
                if (help.HasUI && !rebuild) { skipped.Add("Controls card"); continue; }
                Undo.RecordObject(help, UNDO_NAME);
                if (rebuild)
                {
                    DestroyGenerated(help.card != null ? help.card.parent : null, "ControlsHelp");
                    help.card = null;
                    help.openButton = null;
                    help.hideButton = null;
                }
                RegisterBuilt(help, help.BuildUI(), "Controls card", built);
            }

            foreach (BrainRegionSearch search in FindAll<BrainRegionSearch>())
            {
                if (search.HasUI && !rebuild) { skipped.Add("Search bar"); continue; }
                Undo.RecordObject(search, UNDO_NAME);
                if (rebuild)
                {
                    DestroyGenerated(search.inputField != null ? search.inputField.transform.parent : null, "RegionSearch");
                    search.inputField = null;
                    search.suggestionList = null;
                    search.suggestionRows.Clear();
                    search.noMatchesText = null;
                }
                RegisterBuilt(search, search.BuildUI(), "Search bar", built);
            }

            foreach (BrainRegionPanel panel in FindAll<BrainRegionPanel>())
            {
                if (panel.footerLabel != null && !rebuild) { skipped.Add("Footer"); continue; }
                Undo.RecordObject(panel, UNDO_NAME);
                if (rebuild)
                {
                    DestroyGenerated(panel.footerLabel != null ? panel.footerLabel.transform.parent : null, "Footer");
                    panel.footerLabel = null;
                }
                RegisterBuilt(panel, panel.BuildFooter(), "Footer", built);
            }

            FullscreenButton[] fullscreenButtons = FindAll<FullscreenButton>();
            if (rebuild)
            {
                foreach (FullscreenButton fs in fullscreenButtons)
                {
                    if (fs != null && fs.name == FullscreenButton.OBJECT_NAME) Undo.DestroyObjectImmediate(fs.gameObject);
                }
                fullscreenButtons = FindAll<FullscreenButton>();
            }
            if (fullscreenButtons.Length > 0)
            {
                skipped.Add("Fullscreen button");
            }
            else
            {
                Canvas canvas = FindMainCanvas();
                if (canvas != null)
                {
                    GameObject button = FullscreenButton.Build(canvas);
                    Undo.RegisterCreatedObjectUndo(button, UNDO_NAME);
                    SetLayerRecursively(button.transform, canvas.gameObject.layer);
                    built.Add("Fullscreen button");
                }
            }

            Undo.CollapseUndoOperations(undoGroup);
            if (built.Count > 0) EditorSceneManager.MarkAllScenesDirty();

            string message =
                (built.Count > 0 ? "Built: " + string.Join(", ", built) + "." : "Nothing new to build.") +
                (skipped.Count > 0 ? "\nAlready in the scene (kept): " + string.Join(", ", skipped) + "." : "") +
                (built.Count > 0 ? "\n\nSave the scene to keep it." : "");
            Debug.Log("[SceneUIBuilder] " + message.Replace("\n", " "));
            EditorUtility.DisplayDialog("Build Scene UI", message, "OK");
        }

        /// <summary>
        /// The screen-space canvas the other UI lives in (the Controls card's canvas, else the first overlay canvas)
        /// </summary>
        private static Canvas FindMainCanvas()
        {
            foreach (ControlsHelpPanel help in FindAll<ControlsHelpPanel>())
            {
                Canvas c = help.GetComponentInParent<Canvas>(true);
                if (c != null) return c.rootCanvas;
            }
            foreach (Canvas c in FindAll<Canvas>())
            {
                if (c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay) return c;
            }
            return null;
        }

        private static T[] FindAll<T>() where T : Object =>
            Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        /// <summary>
        /// Registers a freshly built UI root for undo, puts it on its parent's layer (UI) and marks the component changed
        /// </summary>
        private static void RegisterBuilt(Component owner, GameObject root, string label, List<string> built)
        {
            if (root == null) return;
            Undo.RegisterCreatedObjectUndo(root, UNDO_NAME);
            if (root.transform.parent != null) SetLayerRecursively(root.transform, root.transform.parent.gameObject.layer);
            EditorUtility.SetDirty(owner);
            built.Add(label);
        }

        /// <summary>
        /// Deletes a generated UI root, but only if it has the expected name (so hand-built UI that was assigned instead is never deleted)
        /// </summary>
        private static void DestroyGenerated(Transform root, string expectedName)
        {
            if (root == null || root.name != expectedName) return;
            Undo.DestroyObjectImmediate(root.gameObject);
        }

        private static void SetLayerRecursively(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform child in t) SetLayerRecursively(child, layer);
        }
    }
}
