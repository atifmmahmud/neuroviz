using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NeuroViz.EditorTools
{
    /// <summary>
    /// Editor tool that reorganizes the brain model's meshes into the anatomical hierarchy defined in
    /// Assets/Data/BrainRegionHierarchy.txt, then adds <see cref="BrainRegion"/> components and MeshColliders <br/>
    /// Usage: select the brain root GameObject (e.g. FBX_CentralNervousSystem), then NeuroViz > Brain Hierarchy > Organize Selected Brain <br/>
    /// Safe to run again after editing the outline. Everything is undoable as one step (Ctrl+Z)
    /// </summary>
    public static class BrainHierarchyOrganizer
    {
        private const string DefaultOutlinePath = "Assets/Data/BrainRegionHierarchy.txt";
        private const string OutlineAssetName = "BrainRegionHierarchy";
        private const string UnsortedGroupName = "Unsorted";
        private const string UndoName = "Organize Brain Hierarchy";
        private const string RootDisplayName = "Brain";
        private const string RootDescription = "The whole central nervous system model. Click a region to explore its parts.";

        /// <summary>
        /// One line of the outline file: either a group (empty GameObject) or an existing mesh
        /// </summary>
        private class OutlineNode
        {
            public string Name;
            public string Description;
            public bool IsMesh;
            public int LineNumber;
            public readonly List<OutlineNode> Children = new List<OutlineNode>();
        }

        [MenuItem("NeuroViz/Brain Hierarchy/Organize Selected Brain")]
        private static void OrganizeSelectedBrain()
        {
            Transform root = Selection.activeTransform;
            if (root == null)
            {
                EditorUtility.DisplayDialog(UndoName, "Select the brain root GameObject in the Hierarchy first (e.g. FBX_CentralNervousSystem).", "OK");
                return;
            }

            TextAsset outlineAsset = FindOutlineAsset();
            if (outlineAsset == null)
            {
                EditorUtility.DisplayDialog(UndoName, $"Couldn't find the outline file '{DefaultOutlinePath}'.", "OK");
                return;
            }

            var log = new StringBuilder();
            List<OutlineNode> outline = Parse(outlineAsset.text, log);
            if (outline.Count == 0)
            {
                EditorUtility.DisplayDialog(UndoName, "The outline file is empty or couldn't be parsed. See the Console.", "OK");
                Debug.LogError(log.ToString());
                return;
            }

            Undo.SetCurrentGroupName(UndoName);
            int undoGroup = Undo.GetCurrentGroup();

            Organize(root, outline, log);
            SetupRegions(root, outline);
            EnsureNavigator(root);

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);

            Debug.Log($"[NeuroViz] Organized brain hierarchy under '{root.name}' using {AssetDatabase.GetAssetPath(outlineAsset)}.\n{log}", root);
        }

        [MenuItem("NeuroViz/Brain Hierarchy/Organize Selected Brain", true)]
        private static bool OrganizeSelectedBrainValidate()
        {
            return Selection.activeTransform != null && !EditorUtility.IsPersistent(Selection.activeTransform);
        }

        // ---------------------------------------------------------------- Parsing

        /// <summary>
        /// Parses the indented outline. "Name :: Description" = group, "- Name" = mesh, "#" = comment
        /// </summary>
        private static List<OutlineNode> Parse(string text, StringBuilder log)
        {
            var roots = new List<OutlineNode>();
            var stack = new List<(int indent, OutlineNode node)>();
            string[] lines = text.Replace("\r", "").Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i].Replace("\t", "  ");
                string content = raw.Trim();
                if (content.Length == 0 || content.StartsWith("#")) continue;

                int indent = raw.Length - raw.TrimStart(' ').Length;
                var node = new OutlineNode { LineNumber = i + 1 };

                if (content.StartsWith("-"))
                {
                    node.IsMesh = true;
                    node.Name = Normalize(content.Substring(1));
                }
                else
                {
                    int split = content.IndexOf("::", System.StringComparison.Ordinal);
                    node.Name = (split >= 0 ? content.Substring(0, split) : content).Trim();
                    node.Description = split >= 0 ? content.Substring(split + 2).Trim() : "";
                }

                while (stack.Count > 0 && stack[stack.Count - 1].indent >= indent) stack.RemoveAt(stack.Count - 1);

                if (stack.Count == 0)
                {
                    roots.Add(node);
                }
                else
                {
                    OutlineNode parent = stack[stack.Count - 1].node;
                    if (parent.IsMesh && !node.IsMesh)
                    {
                        log.AppendLine($"Line {node.LineNumber}: group '{node.Name}' can't be inside mesh '{parent.Name}', skipped.");
                        continue;
                    }
                    parent.Children.Add(node);
                }
                stack.Add((indent, node));
            }
            return roots;
        }

        // ---------------------------------------------------------------- Reorganizing

        /// <summary>
        /// Creates/reuses the group GameObjects and moves meshes into them
        /// </summary>
        private static void Organize(Transform root, List<OutlineNode> outline, StringBuilder log)
        {
            // Index every mesh under the root by its normalized name
            var meshIndex = new Dictionary<string, Transform>();
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                string key = Normalize(mf.name);
                if (meshIndex.ContainsKey(key)) log.AppendLine($"Duplicate mesh name '{key}', only the first one will be placed.");
                else meshIndex[key] = mf.transform;
            }

            var placed = new HashSet<Transform>();
            var claimedGroups = new HashSet<Transform>();
            var missing = new List<string>();

            Undo.RegisterChildrenOrderUndo(root, UndoName);
            foreach (OutlineNode node in outline)
            {
                PlaceNode(node, root, root, meshIndex, placed, claimedGroups, missing);
            }

            // Meshes not in the outline (and not carried along inside a placed mesh) go to "Unsorted"
            List<Transform> leftovers = meshIndex.Values.Where(t => !placed.Contains(t) && !HasPlacedAncestor(t, root, placed)).ToList();
            if (leftovers.Count > 0)
            {
                Transform unsorted = FindOrCreateGroup(UnsortedGroupName, root, root, claimedGroups);
                foreach (Transform t in leftovers) Undo.SetTransformParent(t, unsorted, UndoName);
                log.AppendLine($"{leftovers.Count} mesh(es) not in the outline were moved to '{UnsortedGroupName}': {string.Join(", ", leftovers.Select(t => t.name))}");
            }

            // Remove now-empty leftover groups directly under the root (e.g. the old "Others" group)
            foreach (Transform child in root.Cast<Transform>().ToList())
            {
                if (claimedGroups.Contains(child) || child.childCount > 0) continue;
                if (child.GetComponents<Component>().Length > 1) continue; // has more than a Transform
                log.AppendLine($"Removed empty group '{child.name}'.");
                Undo.DestroyObjectImmediate(child.gameObject);
            }

            if (missing.Count > 0) log.AppendLine($"{missing.Count} mesh name(s) in the outline weren't found: {string.Join(", ", missing)}");
            log.AppendLine($"Placed {placed.Count} of {meshIndex.Count} meshes.");
        }

        /// <summary>
        /// Places one outline node (and its children) under <paramref name="parent"/>, in outline order
        /// </summary>
        private static void PlaceNode(OutlineNode node, Transform parent, Transform root, Dictionary<string, Transform> meshIndex,
            HashSet<Transform> placed, HashSet<Transform> claimedGroups, List<string> missing)
        {
            Transform target;
            if (node.IsMesh)
            {
                if (!meshIndex.TryGetValue(node.Name, out target))
                {
                    missing.Add(node.Name);
                    return;
                }
                if (target.parent != parent) Undo.SetTransformParent(target, parent, UndoName);
                placed.Add(target);
            }
            else
            {
                target = FindOrCreateGroup(node.Name, parent, root, claimedGroups);
            }

            target.SetAsLastSibling(); // keeps outline order

            if (node.Children.Count > 0) Undo.RegisterChildrenOrderUndo(target, UndoName);
            foreach (OutlineNode child in node.Children)
            {
                PlaceNode(child, target, root, meshIndex, placed, claimedGroups, missing);
            }
        }

        /// <summary>
        /// Finds a group (a GameObject without a mesh) named <paramref name="name"/> under <paramref name="parent"/>, <br/>
        /// or reuses one with that name directly under the root (e.g. a "Cerebrum" group you made by hand), or creates it
        /// </summary>
        private static Transform FindOrCreateGroup(string name, Transform parent, Transform root, HashSet<Transform> claimedGroups)
        {
            Transform found = FindUnclaimedGroup(parent, name, claimedGroups);
            if (found == null && parent != root)
            {
                found = FindUnclaimedGroup(root, name, claimedGroups);
                if (found != null) Undo.SetTransformParent(found, parent, UndoName);
            }

            if (found == null)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                Undo.RegisterCreatedObjectUndo(go, UndoName);
                found = go.transform;
            }

            claimedGroups.Add(found);
            return found;
        }

        private static Transform FindUnclaimedGroup(Transform parent, string name, HashSet<Transform> claimedGroups)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name && child.GetComponent<MeshFilter>() == null && !claimedGroups.Contains(child)) return child;
            }
            return null;
        }

        private static bool HasPlacedAncestor(Transform t, Transform root, HashSet<Transform> placed)
        {
            for (Transform p = t.parent; p != null && p != root; p = p.parent)
            {
                if (placed.Contains(p)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- Components

        /// <summary>
        /// Adds/updates BrainRegion components on the root, all groups and all meshes, and MeshColliders on meshes <br/>
        /// Group names and descriptions come from the outline (the outline is the source of truth)
        /// </summary>
        private static void SetupRegions(Transform root, List<OutlineNode> outline)
        {
            BrainRegion rootRegion = GetOrAddRegion(root.gameObject);
            SetRegionText(rootRegion, RootDisplayName, string.IsNullOrEmpty(rootRegion.description) ? RootDescription : rootRegion.description);

            var groupNodes = new Dictionary<Transform, OutlineNode>();
            CollectGroupTransforms(root, outline, groupNodes);
            foreach (KeyValuePair<Transform, OutlineNode> pair in groupNodes)
            {
                SetRegionText(GetOrAddRegion(pair.Key.gameObject), pair.Value.Name, pair.Value.Description);
            }

            Transform unsorted = root.Find(UnsortedGroupName);
            if (unsorted != null)
            {
                SetRegionText(GetOrAddRegion(unsorted.gameObject), UnsortedGroupName, "Meshes not yet assigned to a region.");
            }

            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                BrainRegion region = GetOrAddRegion(mf.gameObject);
                if (string.IsNullOrEmpty(region.displayName)) SetRegionText(region, PrettifyMeshName(mf.name), region.description);

                if (mf.GetComponent<Collider>() == null && mf.sharedMesh != null)
                {
                    MeshCollider mc = Undo.AddComponent<MeshCollider>(mf.gameObject);
                    mc.sharedMesh = mf.sharedMesh;
                }
            }
        }

        /// <summary>
        /// Walks the outline alongside the scene and maps each group node to its GameObject
        /// </summary>
        private static void CollectGroupTransforms(Transform parent, List<OutlineNode> nodes, Dictionary<Transform, OutlineNode> result)
        {
            foreach (OutlineNode node in nodes)
            {
                if (node.IsMesh) continue;
                foreach (Transform child in parent)
                {
                    if (child.name != node.Name || child.GetComponent<MeshFilter>() != null || result.ContainsKey(child)) continue;
                    result[child] = node;
                    CollectGroupTransforms(child, node.Children, result);
                    break;
                }
            }
        }

        private static BrainRegion GetOrAddRegion(GameObject go)
        {
            BrainRegion region = go.GetComponent<BrainRegion>();
            return region != null ? region : Undo.AddComponent<BrainRegion>(go);
        }

        private static void SetRegionText(BrainRegion region, string displayName, string description)
        {
            if (region.displayName == displayName && region.description == description) return;
            Undo.RecordObject(region, UndoName);
            region.displayName = displayName;
            region.description = description;
            EditorUtility.SetDirty(region);
        }

        /// <summary>
        /// Adds a BrainRegionNavigator to the scene if there isn't one, pointing at the root
        /// </summary>
        private static void EnsureNavigator(Transform root)
        {
            BrainRegionNavigator navigator = Object.FindFirstObjectByType<BrainRegionNavigator>(FindObjectsInactive.Include);
            if (navigator == null)
            {
                var go = new GameObject("BrainRegionNavigator");
                Undo.RegisterCreatedObjectUndo(go, UndoName);
                navigator = Undo.AddComponent<BrainRegionNavigator>(go);
            }
            if (navigator.rootRegion == null)
            {
                Undo.RecordObject(navigator, UndoName);
                navigator.rootRegion = root.GetComponent<BrainRegion>();
                EditorUtility.SetDirty(navigator);
            }
        }

        // ---------------------------------------------------------------- Names

        private static TextAsset FindOutlineAsset()
        {
            TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(DefaultOutlinePath);
            if (asset != null) return asset;
            string guid = AssetDatabase.FindAssets(OutlineAssetName + " t:TextAsset").FirstOrDefault();
            return guid == null ? null : AssetDatabase.LoadAssetAtPath<TextAsset>(AssetDatabase.GUIDToAssetPath(guid));
        }

        /// <summary>
        /// Trims and collapses whitespace so names match despite stray spaces in the model
        /// </summary>
        private static string Normalize(string s)
        {
            return Regex.Replace(s.Trim().Trim('\'', '"').Trim(), @"\s+", " ");
        }

        /// <summary>
        /// Turns Z-Anatomy names into readable labels, e.g. "Precentral sulcus (inferior part)*.l" -> "Precentral sulcus (inferior part) (left)"
        /// </summary>
        public static string PrettifyMeshName(string meshName)
        {
            string n = Normalize(meshName);
            string side = "";
            if (n.EndsWith(".l")) { side = " (left)"; n = n.Substring(0, n.Length - 2); }
            else if (n.EndsWith(".r")) { side = " (right)"; n = n.Substring(0, n.Length - 2); }

            switch (n)
            {
                case "Lat_Fis-ant-Horizont": n = "Lateral fissure (anterior horizontal ramus)"; break;
                case "Lat_Fis-ant-Vertical": n = "Lateral fissure (anterior ascending ramus)"; break;
                case "Lat_Fis-post": n = "Lateral fissure (posterior ramus)"; break;
                case "Sulcus interm_prim-Jensen": n = "Intermediate sulcus of Jensen"; break;
            }

            n = Normalize(n.Replace("*", "").Replace("_", " "));
            if (n.Length > 0) n = char.ToUpper(n[0]) + n.Substring(1);
            return n + side;
        }
    }
}
