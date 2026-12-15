using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NeuroViz
{
    /// <summary>
    /// Lets the user pull brain regions apart with the mouse, then put them back with an animated reset <br/>
    ///     Enabled by a checkbox (<see cref="enableToggle"/>), off by default <br/>
    ///     Left click + drag a region: moves it on a plane facing the camera <br/>
    ///     Left click without dragging: still focuses the region through <see cref="BrainRegionNavigator"/> <br/>
    ///     Reset button: every moved region flies back to where it started <br/>
    /// The region that moves is the one a click would focus (e.g. a lobe while its hemisphere is focused) <br/>
    /// Its panel is built into the scene by NeuroViz > UI > Build Scene UI (or <see cref="BuildUI"/>). <br/>
    /// If no toggle/button is assigned when the scene starts, the panel is built at runtime instead
    /// </summary>
    public class BrainRegionDragger : MonoBehaviour
    {
        /// <summary>
        /// The navigator whose regions are dragged. Defaults to BrainRegionNavigator.Instance
        /// </summary>
        public BrainRegionNavigator navigator;

        /// <summary>
        /// Checkbox that turns dragging on/off (optional, built at runtime if empty and <see cref="createDefaultUI"/> is on)
        /// </summary>
        [Header("UI")]
        public Toggle enableToggle;

        /// <summary>
        /// Button that puts every region back (optional, built at runtime if empty and <see cref="createDefaultUI"/> is on)
        /// </summary>
        public Button resetButton;

        /// <summary>
        /// Build the toggle + reset panel at runtime when the fields above are empty (e.g. the scene UI wasn't built)
        /// </summary>
        public bool createDefaultUI = true;

        /// <summary>
        /// Whether dragging starts enabled
        /// </summary>
        [Header("Dragging")]
        public bool startEnabled = false;

        /// <summary>
        /// Pixels the mouse must move before a press becomes a drag (below this it's a click)
        /// </summary>
        public float dragThresholdPixels = 6f;

        /// <summary>
        /// Animate everything back together when dragging is switched off
        /// </summary>
        public bool resetWhenDisabled = true;

        /// <summary>
        /// Seconds each region takes to fly back
        /// </summary>
        [Header("Reset animation")]
        public float resetDuration = 0.6f;

        /// <summary>
        /// Delay between regions starting to fly back (the furthest goes first)
        /// </summary>
        public float resetStagger = 0.04f;

        /// <summary>
        /// Longest the staggering can add in total, so many moved parts don't take forever
        /// </summary>
        public float maxTotalStagger = 0.5f;

        /// <summary>
        /// Overshoot of the ease-out-back curve (0 = no overshoot)
        /// </summary>
        public float resetOvershoot = 1.2f;

        /// <summary>
        /// True while dragging is switched on
        /// </summary>
        public bool DragEnabled { get; private set; }

        /// <summary>
        /// True while the reset animation is playing
        /// </summary>
        public bool IsResetting => _resetRoutine != null;

        /// <summary>
        /// True if any region has been moved from its starting place
        /// </summary>
        public bool HasMovedRegions
        {
            get
            {
                foreach (KeyValuePair<Transform, Vector3> pair in _originalLocalPositions)
                {
                    if (pair.Key != null && (pair.Key.localPosition - pair.Value).sqrMagnitude > 1e-10f) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// True if a toggle or reset button is assigned (built into the scene or set up by hand)
        /// </summary>
        public bool HasUI => enableToggle != null || resetButton != null;

        // Singleton implementation
        public static BrainRegionDragger Instance { get; private set; }

        /// <summary>
        /// Starting local position of every transform that has been dragged at least once
        /// </summary>
        private readonly Dictionary<Transform, Vector3> _originalLocalPositions = new Dictionary<Transform, Vector3>();

        private bool _pressActive;
        private bool _dragging;
        private Vector2 _pressScreenPosition;
        private Transform _dragTarget;
        private Plane _dragPlane;
        private Vector3 _grabOffset;
        private Coroutine _resetRoutine;

        private static readonly Color PANEL_COLOR = new Color32(0x1A, 0x1D, 0x27, 0xE6);
        private static readonly Color BOX_COLOR = new Color32(0x2A, 0x2E, 0x3B, 0xFF);
        private static readonly Color ACCENT_COLOR = new Color32(0x55, 0x58, 0xE6, 0xFF);
        private static readonly Color TEXT_COLOR = new Color32(0xE6, 0xE8, 0xEF, 0xFF);

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            if (navigator == null) navigator = BrainRegionNavigator.Instance;
            if (createDefaultUI && !HasUI) BuildUI();

            if (enableToggle != null)
            {
                enableToggle.SetIsOnWithoutNotify(startEnabled);
                enableToggle.onValueChanged.AddListener(SetDragEnabled);
            }
            if (resetButton != null) resetButton.onClick.AddListener(ResetPositions);

            SetDragEnabled(startEnabled);
        }

        private void Update()
        {
            if (!DragEnabled || navigator == null) return;
            var mouse = Mouse.current;
            if (mouse == null) return;

            if (mouse.leftButton.wasPressedThisFrame) OnPress(mouse.position.ReadValue());

            if (!_pressActive) return;

            Vector2 mousePosition = mouse.position.ReadValue();
            if (mouse.leftButton.isPressed)
            {
                if (!_dragging && _dragTarget != null && !IsResetting
                    && (mousePosition - _pressScreenPosition).sqrMagnitude > dragThresholdPixels * dragThresholdPixels)
                {
                    BeginDrag();
                }
                if (_dragging) UpdateDrag(mousePosition);
            }
            else
            {
                OnRelease();
            }
        }

        // ------------------------------------------------------------------ public API (UI events)

        /// <summary>
        /// Switches dragging on/off. Hooked to <see cref="enableToggle"/>, can also be called from UI events
        /// </summary>
        public void SetDragEnabled(bool isEnabled)
        {
            DragEnabled = isEnabled;
            if (!isEnabled)
            {
                CancelPress();
                if (resetWhenDisabled && HasMovedRegions) ResetPositions();
            }
            if (resetButton != null) resetButton.interactable = isEnabled;
            if (enableToggle != null) enableToggle.SetIsOnWithoutNotify(isEnabled);
        }

        /// <summary>
        /// Animates every moved region back to where it started
        /// </summary>
        public void ResetPositions()
        {
            CancelPress();
            if (_resetRoutine != null) StopCoroutine(_resetRoutine);
            _resetRoutine = StartCoroutine(ResetRoutine());
        }

        /// <summary>
        /// Puts every moved region back immediately, without animation
        /// </summary>
        public void ResetPositionsInstant()
        {
            CancelPress();
            if (_resetRoutine != null)
            {
                StopCoroutine(_resetRoutine);
                _resetRoutine = null;
            }
            foreach (KeyValuePair<Transform, Vector3> pair in _originalLocalPositions)
            {
                if (pair.Key != null) pair.Key.localPosition = pair.Value;
            }
            Physics.SyncTransforms();
        }

        // ------------------------------------------------------------------ dragging

        private void OnPress(Vector2 screenPosition)
        {
            CancelPress();
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return; // clicking UI
            var keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)) return; // Alt + click orbits the camera

            _pressActive = true;
            _pressScreenPosition = screenPosition;

            Camera cam = GetCamera();
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(screenPosition);
            if (!Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, navigator.raycastMask)) return;

            BrainRegion hitRegion = hit.collider.GetComponentInParent<BrainRegion>();
            BrainRegion target = GetDragTarget(hitRegion);
            if (target == null) return;

            _dragTarget = target.transform;
            _dragPlane = new Plane(-cam.transform.forward, hit.point);
            _grabOffset = _dragTarget.position - hit.point;
        }

        private void BeginDrag()
        {
            _dragging = true;
            if (!_originalLocalPositions.ContainsKey(_dragTarget))
            {
                _originalLocalPositions[_dragTarget] = _dragTarget.localPosition;
            }
        }

        private void UpdateDrag(Vector2 screenPosition)
        {
            Camera cam = GetCamera();
            if (cam == null || _dragTarget == null) return;

            Ray ray = cam.ScreenPointToRay(screenPosition);
            if (_dragPlane.Raycast(ray, out float enter))
            {
                _dragTarget.position = ray.GetPoint(enter) + _grabOffset;
            }
        }

        private void OnRelease()
        {
            bool wasDragging = _dragging;
            Vector2 pressPosition = _pressScreenPosition;
            CancelPress();

            if (wasDragging)
            {
                Physics.SyncTransforms(); // so the next click hits the region where it now is
            }
            else
            {
                // A plain click: let the navigator focus as usual (it skips its own clicks while dragging is on)
                navigator.HandleClick(pressPosition);
            }
        }

        private void CancelPress()
        {
            _pressActive = false;
            _dragging = false;
            _dragTarget = null;
        }

        /// <summary>
        /// The region a click on <paramref name="hitRegion"/> would focus, or the focused region itself when it's a leaf being clicked
        /// </summary>
        private BrainRegion GetDragTarget(BrainRegion hitRegion)
        {
            if (hitRegion == null || navigator.rootRegion == null || !hitRegion.IsDescendantOf(navigator.rootRegion)) return null;

            BrainRegion target = navigator.ResolveClickTarget(hitRegion);
            if (target == null && hitRegion == navigator.CurrentFocus) target = hitRegion;
            if (target == navigator.rootRegion) return null; // don't drag the whole brain
            return target;
        }

        private Camera GetCamera() => navigator.raycastCamera != null ? navigator.raycastCamera : Camera.main;

        // ------------------------------------------------------------------ reset animation

        private IEnumerator ResetRoutine()
        {
            // Furthest-moved regions go first
            var moved = new List<KeyValuePair<Transform, Vector3>>();
            foreach (KeyValuePair<Transform, Vector3> pair in _originalLocalPositions)
            {
                if (pair.Key != null && (pair.Key.localPosition - pair.Value).sqrMagnitude > 1e-10f) moved.Add(pair);
            }
            moved.Sort((a, b) =>
                (b.Key.localPosition - b.Value).sqrMagnitude.CompareTo((a.Key.localPosition - a.Value).sqrMagnitude));

            var starts = new Vector3[moved.Count];
            for (int i = 0; i < moved.Count; i++) starts[i] = moved[i].Key.localPosition;

            float stagger = moved.Count > 1 ? Mathf.Min(resetStagger, maxTotalStagger / (moved.Count - 1)) : 0f;
            float total = resetDuration + stagger * Mathf.Max(0, moved.Count - 1);
            float elapsed = 0f;

            while (elapsed < total)
            {
                elapsed += Time.unscaledDeltaTime;
                for (int i = 0; i < moved.Count; i++)
                {
                    if (moved[i].Key == null) continue;
                    float t = Mathf.Clamp01((elapsed - i * stagger) / resetDuration);
                    moved[i].Key.localPosition = Vector3.LerpUnclamped(starts[i], moved[i].Value, EaseOutBack(t));
                }
                yield return null;
            }

            foreach (KeyValuePair<Transform, Vector3> pair in moved)
            {
                if (pair.Key != null) pair.Key.localPosition = pair.Value;
            }
            Physics.SyncTransforms();
            _resetRoutine = null;
        }

        /// <summary>
        /// Eases out with a small overshoot past the target before settling
        /// </summary>
        private float EaseOutBack(float t)
        {
            float c1 = resetOvershoot;
            float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        // ------------------------------------------------------------------ default UI

        /// <summary>
        /// Builds a bottom-right panel with a "Drag parts" checkbox and a Reset button in the first Canvas found, <br/>
        /// and assigns <see cref="enableToggle"/> and <see cref="resetButton"/>. Works in Edit mode (used by NeuroViz > UI > Build Scene UI)
        /// </summary>
        /// <returns>The panel's root GameObject</returns>
        public GameObject BuildUI()
        {
            Canvas canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null)
            {
                var canvasGO = new GameObject("DragControlsCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                canvas = canvasGO.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            }
            canvas = canvas.rootCanvas; // not a nested canvas such as the search suggestions

            // Panel
            RectTransform panel = CreateRect("DragControls", canvas.transform);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1f, 0f);
            panel.anchoredPosition = new Vector2(-16f, 16f);
            panel.sizeDelta = new Vector2(280f, 48f);
            panel.gameObject.AddComponent<Image>().color = PANEL_COLOR;

            // Toggle: box + checkmark + label
            RectTransform toggleRect = CreateRect("DragToggle", panel);
            toggleRect.anchorMin = new Vector2(0f, 0f);
            toggleRect.anchorMax = new Vector2(0f, 1f);
            toggleRect.pivot = new Vector2(0f, 0.5f);
            toggleRect.anchoredPosition = new Vector2(12f, 0f);
            toggleRect.sizeDelta = new Vector2(150f, 0f);
            Toggle toggle = toggleRect.gameObject.AddComponent<Toggle>();

            RectTransform box = CreateRect("Box", toggleRect);
            box.anchorMin = box.anchorMax = box.pivot = new Vector2(0f, 0.5f);
            box.sizeDelta = new Vector2(22f, 22f);
            Image boxImage = box.gameObject.AddComponent<Image>();
            boxImage.color = BOX_COLOR;

            RectTransform check = CreateRect("Checkmark", box);
            check.anchorMin = check.anchorMax = check.pivot = new Vector2(0.5f, 0.5f);
            check.sizeDelta = new Vector2(12f, 12f);
            Image checkImage = check.gameObject.AddComponent<Image>();
            checkImage.color = ACCENT_COLOR;

            toggle.targetGraphic = boxImage;
            toggle.graphic = checkImage;

            TextMeshProUGUI toggleLabel = CreateLabel("Label", toggleRect, "Drag parts", TextAlignmentOptions.MidlineLeft);
            RectTransform labelRect = toggleLabel.rectTransform;
            labelRect.anchorMin = new Vector2(0f, 0f);
            labelRect.anchorMax = new Vector2(1f, 1f);
            labelRect.offsetMin = new Vector2(32f, 0f);
            labelRect.offsetMax = Vector2.zero;

            // Reset button
            RectTransform buttonRect = CreateRect("ResetButton", panel);
            buttonRect.anchorMin = buttonRect.anchorMax = buttonRect.pivot = new Vector2(1f, 0.5f);
            buttonRect.anchoredPosition = new Vector2(-8f, 0f);
            buttonRect.sizeDelta = new Vector2(96f, 32f);
            Image buttonImage = buttonRect.gameObject.AddComponent<Image>();
            buttonImage.color = Color.white;
            Button button = buttonRect.gameObject.AddComponent<Button>();
            button.targetGraphic = buttonImage;
            ColorBlock colors = button.colors;
            colors.normalColor = ACCENT_COLOR;
            colors.highlightedColor = Color.Lerp(ACCENT_COLOR, Color.white, 0.15f);
            colors.pressedColor = Color.Lerp(ACCENT_COLOR, Color.black, 0.2f);
            colors.selectedColor = ACCENT_COLOR;
            colors.disabledColor = BOX_COLOR;
            button.colors = colors;

            TextMeshProUGUI buttonLabel = CreateLabel("Label", buttonRect, "Reset", TextAlignmentOptions.Center);
            buttonLabel.rectTransform.anchorMin = Vector2.zero;
            buttonLabel.rectTransform.anchorMax = Vector2.one;
            buttonLabel.rectTransform.offsetMin = buttonLabel.rectTransform.offsetMax = Vector2.zero;

            toggle.SetIsOnWithoutNotify(startEnabled);
            button.interactable = startEnabled;
            enableToggle = toggle;
            resetButton = button;
            return panel.gameObject;
        }

        private static RectTransform CreateRect(string objectName, Transform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static TextMeshProUGUI CreateLabel(string objectName, Transform parent, string text, TextAlignmentOptions alignment)
        {
            RectTransform rect = CreateRect(objectName, parent);
            TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (label.font == null) label.font = TMP_Settings.defaultFontAsset;
            label.text = text;
            label.fontSize = 18f;
            label.color = TEXT_COLOR;
            label.alignment = alignment;
            label.raycastTarget = false;
            return label;
        }
    }
}
