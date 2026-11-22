using System.Collections.Generic;
using UnityEngine;

namespace NeuroViz
{
    /// <summary>
    /// A node in the brain region hierarchy (e.g. Cerebrum > Left Hemisphere > Temporal Lobe > Auditory Cortex) <br/>
    /// Put on empty group GameObjects and on mesh GameObjects. The sub-regions of a region are the nearest
    /// <see cref="BrainRegion"/> components below it in the Transform hierarchy. <br/>
    /// Normally added and filled in by the editor tool: NeuroViz > Brain Hierarchy > Organize Selected Brain
    /// </summary>
    [DisallowMultipleComponent]
    public class BrainRegion : MonoBehaviour
    {
        /// <summary>
        /// The name shown in the UI. Falls back to the GameObject name when empty
        /// </summary>
        public string displayName;

        /// <summary>
        /// A short description of what this region does, shown in the UI
        /// </summary>
        [TextArea(2, 6)]
        public string description;

        /// <summary>
        /// If true, <see cref="customColor"/> is used when this region is shown as a sub-region, instead of the navigator palette
        /// </summary>
        public bool useCustomColor;

        /// <summary>
        /// The colour to use when <see cref="useCustomColor"/> is true
        /// </summary>
        public Color customColor = Color.white;

        /// <summary>
        /// The name to display: <see cref="displayName"/> or the GameObject name
        /// </summary>
        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;

        /// <summary>
        /// The region directly above this one, or null at the top
        /// </summary>
        public BrainRegion ParentRegion { get; private set; }

        /// <summary>
        /// The regions directly below this one
        /// </summary>
        public IReadOnlyList<BrainRegion> SubRegions => subRegions;

        /// <summary>
        /// True if this region can be drilled into
        /// </summary>
        public bool HasSubRegions => subRegions.Count > 0;

        /// <summary>
        /// The renderer on this GameObject itself (null for empty groups)
        /// </summary>
        public Renderer OwnRenderer { get; private set; }

        /// <summary>
        /// The collider on this GameObject itself (null for empty groups)
        /// </summary>
        public Collider OwnCollider { get; private set; }

        private readonly List<BrainRegion> subRegions = new List<BrainRegion>();
        private Renderer[] allRenderers;

        /// <summary>
        /// Re-reads parent, sub-regions and components from the current Transform hierarchy <br/>
        /// Called by <see cref="BrainRegionNavigator"/> on start (Awake doesn't run on inactive objects, so we don't rely on it)
        /// </summary>
        public void RefreshLinks()
        {
            ParentRegion = transform.parent != null ? transform.parent.GetComponentInParent<BrainRegion>(true) : null;
            subRegions.Clear();
            CollectSubRegions(transform, subRegions);
            OwnRenderer = GetComponent<Renderer>();
            OwnCollider = GetComponent<Collider>();
            allRenderers = null;
        }

        /// <summary>
        /// Every renderer in this region, including those of all nested sub-regions
        /// </summary>
        public Renderer[] GetAllRenderers()
        {
            if (allRenderers == null) allRenderers = GetComponentsInChildren<Renderer>(true);
            return allRenderers;
        }

        /// <summary>
        /// True if this region is <paramref name="other"/> or is nested somewhere inside it
        /// </summary>
        public bool IsDescendantOf(BrainRegion other)
        {
            for (BrainRegion r = this; r != null; r = r.ParentRegion)
            {
                if (r == other) return true;
            }
            return false;
        }

        /// <summary>
        /// The path from the top region down to this one, e.g. "Brain > Cerebrum > Left Hemisphere"
        /// </summary>
        /// <param name="separator">Text placed between region names</param>
        /// <param name="stopAt">Optional region to start the path from (inclusive)</param>
        public string GetPath(string separator = " > ", BrainRegion stopAt = null)
        {
            var names = new List<string>();
            for (BrainRegion r = this; r != null; r = r.ParentRegion)
            {
                names.Add(r.DisplayName);
                if (r == stopAt) break;
            }
            names.Reverse();
            return string.Join(separator, names);
        }

        /// <summary>
        /// Adds the nearest BrainRegion descendants of <paramref name="t"/>, skipping GameObjects that have none
        /// </summary>
        private static void CollectSubRegions(Transform t, List<BrainRegion> list)
        {
            foreach (Transform child in t)
            {
                BrainRegion region = child.GetComponent<BrainRegion>();
                if (region != null) list.Add(region);
                else CollectSubRegions(child, list);
            }
        }
    }
}
