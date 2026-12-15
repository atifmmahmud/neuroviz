using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace NeuroViz
{
    /// <summary>
    /// Lets the user drill down through the <see cref="BrainRegion"/> hierarchy <br/>
    ///     Left click a region: focus it and colour its sub-regions (e.g. click Left Hemisphere to see its lobes) <br/>
    ///     Clicking a region outside the current focus jumps to it (e.g. Temporal Lobe -> click Occipital Lobe) <br/>
    ///     Escape / Backspace: go up one level <br/>
    /// UI can call <see cref="GoUp"/>, <see cref="ResetToRoot"/> and <see cref="FocusRegion"/>, and listen to <see cref="onFocusChanged"/>
    /// </summary>
    public class BrainRegionNavigator : MonoBehaviour
    {
        /// <summary>
        /// How regions outside the current focus are shown
        /// </summary>
        public enum OutsideFocusMode
        {
            Dim = 0,
            Hide = 1,
            Normal = 2,
        }

        /// <summary>
        /// The top of the hierarchy (the brain root object)
        /// </summary>
        public BrainRegion rootRegion;

        /// <summary>
        /// Camera used for click raycasts. Defaults to Camera.main
        /// </summary>
        public Camera raycastCamera;

        /// <summary>
        /// Layers that can be clicked
        /// </summary>
        public LayerMask raycastMask = ~0;

        /// <summary>
        /// If false, mouse/keyboard input is ignored (e.g. if another script or XR input calls <see cref="HandleClick"/>)
        /// </summary>
        public bool handleMouseInput = true;

        /// <summary>
        /// How regions outside the current focus are shown
        /// </summary>
        public OutsideFocusMode outsideFocusMode = OutsideFocusMode.Dim;

        /// <summary>
        /// Tint for regions outside the focus when <see cref="outsideFocusMode"/> is Dim
        /// </summary>
        public Color dimColor = new Color(0.42f, 0.44f, 0.50f, 1f); // #6B7080 cool gray

        /// <summary>
        /// How see-through dimmed regions are (1 = solid, 0 = invisible). Below 1, dimmed renderers temporarily use
        /// a transparent copy of their material (one copy per source material, shared by every renderer using it)
        /// </summary>
        [Range(0f, 1f)]
        public float dimOpacity = 0.35f;

        /// <summary>
        /// If true, dimmed regions still write depth, so overlapping dimmed meshes don't show through each other
        /// (a cleaner "ghost shell"). The focused region is opaque and drawn first, so it's always visible through them
        /// </summary>
        public bool dimWritesDepth = true;

        /// <summary>
        /// Tint for the focused region when it has no sub-regions (a leaf)
        /// </summary>
        public Color selectedColor = new Color(1f, 0.82f, 0.4f, 1f); // #FFD166 warm highlight

        /// <summary>
        /// Colours given to the sub-regions of the focused region, in order
        /// </summary>
        /// <remarks>
        /// Validated for a dark background (OKLCH lightness/chroma band, contrast >= 3:1). Adjacent slots stay
        /// distinguishable under protan/deutan colour blindness, and any pair among the first 7 does too
        /// (CVD dE >= 8, normal-vision dE >= 15), which covers the 7 lobes of a hemisphere.
        /// Keep the order: changing it breaks that guarantee.
        /// </remarks>
        public Color[] subRegionPalette =
        {
            new Color32(0x29, 0x9B, 0xBF, 0xFF), // cerulean
            new Color32(0xBE, 0x26, 0x0B, 0xFF), // vermilion
            new Color32(0x8D, 0x3C, 0xB6, 0xFF), // violet
            new Color32(0xA5, 0x8C, 0x0D, 0xFF), // ochre
            new Color32(0xC4, 0x70, 0x8B, 0xFF), // rose
            new Color32(0x7B, 0x7A, 0xFD, 0xFF), // periwinkle
            new Color32(0x17, 0x7C, 0x52, 0xFF), // emerald
            new Color32(0xBE, 0x3B, 0x92, 0xFF), // magenta
        };

        /// <summary>
        /// Invoked with the new focus whenever it changes (including on start)
        /// </summary>
        public UnityEvent<BrainRegion> onFocusChanged = new UnityEvent<BrainRegion>();

        /// <summary>
        /// Raised when <see cref="outsideFocusMode"/> changes through <see cref="SetOutsideFocusMode"/> (e.g. to update UI toggles)
        /// </summary>
        public event System.Action<OutsideFocusMode> OutsideFocusModeChanged;

        /// <summary>
        /// The region currently focused
        /// </summary>
        public BrainRegion CurrentFocus { get; private set; }

        // Singleton implementation
        public static BrainRegionNavigator Instance { get; private set; }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"); // URP
        private static readonly int ColorId = Shader.PropertyToID("_Color");         // Built-in

        private MaterialPropertyBlock propertyBlock;
        private Renderer[] allRenderers = new Renderer[0];
        private readonly Dictionary<Renderer, bool> originalRendererEnabled = new Dictionary<Renderer, bool>();
        private readonly Dictionary<Collider, bool> originalColliderEnabled = new Dictionary<Collider, bool>();
        private readonly Dictionary<Renderer, Collider> rendererColliders = new Dictionary<Renderer, Collider>();

        /// <summary>
        /// Each renderer's own materials, restored when it stops being dimmed
        /// </summary>
        private readonly Dictionary<Renderer, Material[]> originalMaterials = new Dictionary<Renderer, Material[]>();

        /// <summary>
        /// Renderers currently using transparent copies
        /// </summary>
        private readonly HashSet<Renderer> transparentRenderers = new HashSet<Renderer>();

        /// <summary>
        /// Transparent copy of each source material, made on first use
        /// </summary>
        private readonly Dictionary<Material, Material> transparentCopies = new Dictionary<Material, Material>();

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            propertyBlock = new MaterialPropertyBlock();
        }

        private void Start()
        {
            if (rootRegion == null)
            {
                Debug.LogError("[BrainRegionNavigator] No root region assigned.", this);
                enabled = false;
                return;
            }
            Initialize();
            FocusRegion(rootRegion);
        }

        private void Update()
        {
            if (!handleMouseInput) return;

            var keyboard = Keyboard.current;
            if (keyboard != null && !BrainRegionSearch.IsTyping && (keyboard.escapeKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame))
            {
                GoUp();
            }

            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return; // clicking UI
            if (keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)) return; // Alt + click orbits the camera
            if (BrainRegionDragger.Instance != null && BrainRegionDragger.Instance.DragEnabled) return; // the dragger forwards plain clicks on release
            HandleClick(mouse.position.ReadValue());
        }

        /// <summary>
        /// Caches regions, renderers and colliders. Call again if the hierarchy changes at runtime
        /// </summary>
        public void Initialize()
        {
            RestoreMaterials(); // so we never record a transparent copy as a renderer's original

            foreach (BrainRegion region in rootRegion.GetComponentsInChildren<BrainRegion>(true))
            {
                region.RefreshLinks();
            }

            allRenderers = rootRegion.GetComponentsInChildren<Renderer>(true);
            originalMaterials.Clear();
            foreach (Renderer r in allRenderers) originalMaterials[r] = r.sharedMaterials;
            originalRendererEnabled.Clear();
            rendererColliders.Clear();
            foreach (Renderer r in allRenderers)
            {
                originalRendererEnabled[r] = r.enabled;
                Collider c = r.GetComponent<Collider>();
                if (c != null) rendererColliders[r] = c;
            }

            originalColliderEnabled.Clear();
            foreach (Collider c in rootRegion.GetComponentsInChildren<Collider>(true))
            {
                originalColliderEnabled[c] = c.enabled;
            }
        }

        /// <summary>
        /// Raycasts from a screen position and focuses the region that was clicked, at the right level
        /// </summary>
        /// <param name="screenPosition">Pointer position in screen pixels</param>
        public void HandleClick(Vector2 screenPosition)
        {
            Camera cam = raycastCamera != null ? raycastCamera : Camera.main;
            if (cam == null || CurrentFocus == null) return;

            Ray ray = cam.ScreenPointToRay(screenPosition);
            if (!Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, raycastMask)) return;

            HandleRegionHit(hit.collider.GetComponentInParent<BrainRegion>());
        }

        /// <summary>
        /// Focuses the right region for a hit on <paramref name="hitRegion"/> (usually a mesh deep in the hierarchy) <br/>
        /// Useful for XR ray interactors or other input sources
        /// </summary>
        public void HandleRegionHit(BrainRegion hitRegion)
        {
            if (hitRegion == null || !hitRegion.IsDescendantOf(rootRegion)) return;

            BrainRegion target = ResolveClickTarget(hitRegion);
            if (target != null) FocusRegion(target);
        }

        /// <summary>
        /// Picks which region a click on <paramref name="hitRegion"/> should focus: <br/>
        /// find the lowest region containing both the current focus and the hit, then take its child on the way to the hit. <br/>
        /// So inside the focus you go one level deeper, and outside it you jump to the matching sibling region
        /// </summary>
        public BrainRegion ResolveClickTarget(BrainRegion hitRegion)
        {
            BrainRegion commonAncestor = CurrentFocus;
            while (commonAncestor != null && !hitRegion.IsDescendantOf(commonAncestor))
            {
                commonAncestor = commonAncestor.ParentRegion;
            }
            if (commonAncestor == null || hitRegion == commonAncestor) return null;

            BrainRegion target = hitRegion;
            while (target.ParentRegion != commonAncestor)
            {
                target = target.ParentRegion;
            }
            return target;
        }

        /// <summary>
        /// Focuses a region: shows its sub-regions in distinct colours and dims/hides everything else
        /// </summary>
        public void FocusRegion(BrainRegion region)
        {
            if (region == null) return;
            CurrentFocus = region;
            ApplyVisuals();
            onFocusChanged.Invoke(region);
        }

        /// <summary>
        /// Goes up one level (does nothing at the root)
        /// </summary>
        public void GoUp()
        {
            if (CurrentFocus == null || CurrentFocus == rootRegion || CurrentFocus.ParentRegion == null) return;
            FocusRegion(CurrentFocus.ParentRegion);
        }

        /// <summary>
        /// Goes back to the whole brain
        /// </summary>
        public void ResetToRoot()
        {
            FocusRegion(rootRegion);
        }

        /// <summary>
        /// Sets <see cref="outsideFocusMode"/> from a UI element (Unity button/dropdown events can't pass enums) <br/>
        ///     0 = Dim, 1 = Hide, 2 = Normal
        /// </summary>
        public void SetOutsideFocusMode(int mode)
        {
            outsideFocusMode = (OutsideFocusMode)mode;
            ApplyVisuals();
            OutsideFocusModeChanged?.Invoke(outsideFocusMode);
        }

        /// <summary>
        /// The colour used for the sub-region at <paramref name="index"/> of the current focus
        /// </summary>
        public Color GetSubRegionColor(BrainRegion subRegion, int index)
        {
            if (subRegion != null && subRegion.useCustomColor) return subRegion.customColor;
            if (subRegionPalette == null || subRegionPalette.Length == 0) return Color.white;
            return subRegionPalette[index % subRegionPalette.Length];
        }

        /// <summary>
        /// Resets every renderer, then applies the colours and visibility for <see cref="CurrentFocus"/>
        /// </summary>
        private void ApplyVisuals()
        {
            if (CurrentFocus == null) return;

            // Reset to original look
            RestoreMaterials();
            foreach (Renderer r in allRenderers)
            {
                if (r == null) continue;
                r.SetPropertyBlock(null);
                r.enabled = originalRendererEnabled[r];
            }
            foreach (KeyValuePair<Collider, bool> pair in originalColliderEnabled)
            {
                if (pair.Key != null) pair.Key.enabled = pair.Value;
            }

            // Everything outside the focus
            Transform focusTransform = CurrentFocus.transform;
            if (outsideFocusMode != OutsideFocusMode.Normal)
            {
                foreach (Renderer r in allRenderers)
                {
                    if (r == null || r.transform.IsChildOf(focusTransform)) continue;
                    if (outsideFocusMode == OutsideFocusMode.Dim)
                    {
                        MakeTransparent(r);
                        Tint(r, new Color(dimColor.r, dimColor.g, dimColor.b, dimOpacity));
                    }
                    else
                    {
                        r.enabled = false;
                        if (rendererColliders.TryGetValue(r, out Collider c)) c.enabled = false;
                    }
                }
            }

            if (CurrentFocus.HasSubRegions)
            {
                // Colour each sub-region so the user can see how this region is divided
                IReadOnlyList<BrainRegion> subs = CurrentFocus.SubRegions;
                for (int i = 0; i < subs.Count; i++)
                {
                    Color color = GetSubRegionColor(subs[i], i);
                    foreach (Renderer r in subs[i].GetAllRenderers()) Tint(r, color);
                }

                // A mesh with nested parts (e.g. Lentiform nucleus > Putamen) hides its own mesh so the parts can be seen and clicked
                if (CurrentFocus.OwnRenderer != null) CurrentFocus.OwnRenderer.enabled = false;
                if (CurrentFocus.OwnCollider != null) CurrentFocus.OwnCollider.enabled = false;
            }
            else
            {
                foreach (Renderer r in CurrentFocus.GetAllRenderers()) Tint(r, selectedColor);
            }
        }

        /// <summary>
        /// Tints a renderer without creating material instances
        /// </summary>
        /// <summary>
        /// Swaps <paramref name="r"/> to transparent copies of its materials (only when <see cref="dimOpacity"/> is below 1)
        /// </summary>
        private void MakeTransparent(Renderer r)
        {
            if (dimOpacity >= 0.999f || !originalMaterials.TryGetValue(r, out Material[] mats)) return;

            var copies = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++) copies[i] = GetTransparentCopy(mats[i]);
            r.sharedMaterials = copies;
            transparentRenderers.Add(r);
        }

        /// <summary>
        /// Puts back the original materials on every renderer that was made transparent
        /// </summary>
        private void RestoreMaterials()
        {
            foreach (Renderer r in transparentRenderers)
            {
                if (r != null && originalMaterials.TryGetValue(r, out Material[] mats)) r.sharedMaterials = mats;
            }
            transparentRenderers.Clear();
        }

        /// <summary>
        /// A transparent version of <paramref name="source"/> (URP Lit / Simple Lit / Unlit). Other shaders are returned unchanged
        /// </summary>
        private Material GetTransparentCopy(Material source)
        {
            if (source == null) return null;
            if (transparentCopies.TryGetValue(source, out Material copy)) return copy;
            if (!source.HasProperty("_Surface")) return source; // not a URP surface shader: stays solid grey

            copy = new Material(source) { name = source.name + " (Dimmed)" };
            copy.SetFloat("_Surface", 1f); // Transparent
            copy.SetFloat("_Blend", 0f);   // Alpha
            copy.SetFloat("_AlphaClip", 0f);
            copy.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            copy.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (copy.HasProperty("_SrcBlendAlpha")) copy.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (copy.HasProperty("_DstBlendAlpha")) copy.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            copy.SetFloat("_ZWrite", dimWritesDepth ? 1f : 0f);
            copy.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            copy.DisableKeyword("_ALPHATEST_ON");
            copy.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            copy.SetOverrideTag("RenderType", "Transparent");
            // After normal transparent objects, so a focused region that already uses a transparent material is drawn before the ghosts around it
            copy.renderQueue = (int)RenderQueue.Transparent + 50;
            copy.SetShaderPassEnabled("ShadowCaster", false); // ghosts shouldn't darken what's inside them

            transparentCopies[source] = copy;
            return copy;
        }

        private void OnDestroy()
        {
            RestoreMaterials();
            foreach (Material copy in transparentCopies.Values)
            {
                if (copy != null) Destroy(copy);
            }
            transparentCopies.Clear();
        }

        private void Tint(Renderer r, Color color)
        {
            propertyBlock.Clear();
            propertyBlock.SetColor(BaseColorId, color);
            propertyBlock.SetColor(ColorId, color);
            r.SetPropertyBlock(propertyBlock);
        }
    }
}
