using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NeuroViz
{
    /// <summary>
    /// On-screen guide to the camera and navigation controls (<see cref="CameraController"/>, <see cref="BrainRegionNavigator"/>, <see cref="BrainRegionDragger"/>) <br/>
    ///     Shows a card in the top-right corner listing every control with key "chips" <br/>
    ///     Collapses to a small "? Controls" button; H toggles it from the keyboard <br/>
    ///     Open on the first visit, then remembers if the user closed it (PlayerPrefs) <br/>
    /// The card is built into the scene by NeuroViz > UI > Build Scene UI (or <see cref="BuildUI"/>), so it can be edited in the Inspector. <br/>
    /// If it hasn't been built when the scene starts, it's built at runtime in the parent Canvas (or the first Canvas in the scene)
    /// </summary>
    public class ControlsHelpPanel : MonoBehaviour
    {
        /// <summary>
        /// Open the card when the scene starts (unless the user closed it before and <see cref="rememberClosed"/> is on)
        /// </summary>
        public bool openOnStart = true;

        /// <summary>
        /// Remember between sessions that the user closed the card
        /// </summary>
        public bool rememberClosed = true;

        /// <summary>
        /// Keyboard shortcut that opens/closes the card
        /// </summary>
        public Key toggleKey = Key.H;

        /// <summary>
        /// Seconds for the open/close fade
        /// </summary>
        public float fadeDuration = 0.15f;

        /// <summary>
        /// Distance from the top-right corner of the screen, in canvas pixels
        /// </summary>
        public Vector2 margin = new Vector2(16f, 16f);

        /// <summary>
        /// The card listing the controls (built by <see cref="BuildUI"/>)
        /// </summary>
        [Header("Built UI (NeuroViz > UI > Build Scene UI)")]
        public RectTransform card;

        /// <summary>
        /// Small "? Controls" button shown while the card is closed (built by <see cref="BuildUI"/>)
        /// </summary>
        public Button openButton;

        /// <summary>
        /// "Hide" button in the card's header (built by <see cref="BuildUI"/>)
        /// </summary>
        public Button hideButton;

        /// <summary>
        /// True if the card and its open button are assigned
        /// </summary>
        public bool HasUI => card != null && openButton != null;

        /// <summary>
        /// True while the card is open
        /// </summary>
        public bool IsOpen { get; private set; }

        /// <summary>
        /// PlayerPrefs key for <see cref="rememberClosed"/>
        /// </summary>
        private const string PREFS_KEY_CLOSED = "NeuroViz.ControlsHelp.Closed";

        private static readonly Color PANEL_COLOR = new Color32(0x1A, 0x1D, 0x27, 0xEB);
        private static readonly Color ACCENT_COLOR = new Color32(0x55, 0x58, 0xE6, 0xFF);
        private static readonly Color TEXT_COLOR = new Color32(0xE6, 0xE8, 0xEF, 0xFF);
        private static readonly Color MUTED_COLOR = new Color32(0x8B, 0x91, 0xA6, 0xFF);

        /// <summary>
        /// Background colour of the key chips (TMP &lt;mark&gt; tag, hex with alpha)
        /// </summary>
        private const string CHIP_HEX = "#2E3242FF";

        /// <summary>
        /// Each row: keys (use " + " between keys pressed together) and what they do. A null action makes a section heading
        /// </summary>
        private static readonly (string keys, string action)[] ROWS =
        {
            ("Camera", null),
            ("Right mouse", "Look around"),
            ("Right mouse + W A S D", "Fly"),
            ("Right mouse + Q / E", "Fly down / up"),
            ("Shift", "Move faster"),
            ("Scroll", "Zoom in / out"),
            ("Right mouse + Scroll", "Change fly speed"),
            ("Middle mouse", "Pan"),
            ("Alt + Left drag", "Orbit"),
            ("Alt + Right drag", "Zoom (drag)"),
            ("Arrow keys", "Move without the mouse"),
            ("F", "Frame the selected region"),
            ("Brain", null),
            ("Left click", "Select / go one level deeper"),
            ("Esc", "Go up a level"),
            ("Left drag", "Move a part (when Drag parts is on)"),
            ("Search box", "Type a region name, Enter to go"),
        };

        private CanvasGroup _cardGroup;
        private Coroutine _fadeRoutine;

        private void Start()
        {
            if (!HasUI) BuildUI();
            if (!HasUI) return;

            _cardGroup = card.GetComponent<CanvasGroup>();
            if (_cardGroup == null) _cardGroup = card.gameObject.AddComponent<CanvasGroup>();
            openButton.onClick.AddListener(Open);
            if (hideButton != null) hideButton.onClick.AddListener(Close);

            bool closedBefore = rememberClosed && PlayerPrefs.GetInt(PREFS_KEY_CLOSED, 0) == 1;
            SetOpen(openOnStart && !closedBefore, animate: false);
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || toggleKey == Key.None || BrainRegionSearch.IsTyping) return;
            if (keyboard[toggleKey].wasPressedThisFrame) SetOpen(!IsOpen, animate: true);
        }

        // ------------------------------------------------------------------ public API (UI events)

        /// <summary>
        /// Opens the card (can be called from UI events)
        /// </summary>
        public void Open() => SetOpen(true, animate: true);

        /// <summary>
        /// Closes the card (can be called from UI events)
        /// </summary>
        public void Close() => SetOpen(false, animate: true);

        /// <summary>
        /// Opens or closes the card, showing the small "? Controls" button while it's closed
        /// </summary>
        public void SetOpen(bool open, bool animate)
        {
            IsOpen = open;
            if (rememberClosed)
            {
                PlayerPrefs.SetInt(PREFS_KEY_CLOSED, open ? 0 : 1);
                PlayerPrefs.Save();
            }
            if (card == null || _cardGroup == null) return;

            openButton.gameObject.SetActive(!open);
            if (_fadeRoutine != null) StopCoroutine(_fadeRoutine);

            if (!animate || fadeDuration <= 0f)
            {
                card.gameObject.SetActive(open);
                _cardGroup.alpha = open ? 1f : 0f;
                card.localScale = Vector3.one;
                return;
            }
            _fadeRoutine = StartCoroutine(Fade(open));
        }

        private IEnumerator Fade(bool open)
        {
            card.gameObject.SetActive(true);
            float from = _cardGroup.alpha;
            float to = open ? 1f : 0f;
            float t = 0f;
            while (t < 1f)
            {
                t += Time.unscaledDeltaTime / fadeDuration;
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
                _cardGroup.alpha = Mathf.Lerp(from, to, e);
                // Grow slightly from the corner when opening
                card.localScale = Vector3.one * Mathf.Lerp(0.96f, 1f, open ? e : 1f - e);
                yield return null;
            }
            _cardGroup.alpha = to;
            card.localScale = Vector3.one;
            if (!open) card.gameObject.SetActive(false);
            _fadeRoutine = null;
        }

        // ------------------------------------------------------------------ UI building

        /// <summary>
        /// Builds the card and the "? Controls" button in the parent Canvas (or the first Canvas found) and assigns
        /// <see cref="card"/>, <see cref="openButton"/> and <see cref="hideButton"/>. Works in Edit mode (used by NeuroViz > UI > Build Scene UI)
        /// </summary>
        /// <returns>A full-screen container holding both (it doesn't block clicks itself)</returns>
        public GameObject BuildUI()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null)
            {
                var canvasGO = new GameObject("ControlsHelpCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                canvas = canvasGO.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            }
            RectTransform root = CreateRect("ControlsHelp", canvas.rootCanvas.transform);
            Stretch(root);

            BuildOpenButton(root);
            BuildCard(root);
            openButton.gameObject.SetActive(false); // the card starts open; Start() decides at runtime
            return root.gameObject;
        }

        /// <summary>
        /// Small pill in the top-right corner shown while the card is closed
        /// </summary>
        private void BuildOpenButton(Transform parent)
        {
            RectTransform rect = CreateRect("ControlsHelpButton", parent);
            AnchorTopRight(rect);
            rect.sizeDelta = new Vector2(150f, 36f);

            Image image = rect.gameObject.AddComponent<Image>();
            image.color = Color.white;
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.normalColor = PANEL_COLOR;
            colors.highlightedColor = Color.Lerp(PANEL_COLOR, ACCENT_COLOR, 0.35f);
            colors.pressedColor = ACCENT_COLOR;
            colors.selectedColor = PANEL_COLOR;
            button.colors = colors;

            TextMeshProUGUI label = CreateText("Label", rect, $"<color=#{ColorUtility.ToHtmlStringRGB(ACCENT_COLOR)}><b>?</b></color>  Controls  <color=#{ColorUtility.ToHtmlStringRGB(MUTED_COLOR)}>H</color>", 17f, TEXT_COLOR);
            label.alignment = TextAlignmentOptions.Center;
            Stretch(label.rectTransform);

            openButton = button;
        }

        /// <summary>
        /// The card: header with a hide button, then one row per control
        /// </summary>
        private void BuildCard(Transform parent)
        {
            card = CreateRect("ControlsHelpCard", parent);
            AnchorTopRight(card);
            card.gameObject.AddComponent<Image>().color = PANEL_COLOR; // also blocks clicks from reaching the brain
            card.gameObject.AddComponent<CanvasGroup>();

            VerticalLayoutGroup layout = card.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 18, 14, 16);
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            ContentSizeFitter fitter = card.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            BuildHeader(card);
            foreach ((string keys, string action) in ROWS)
            {
                if (action == null) BuildSection(card, keys);
                else BuildRow(card, keys, action);
            }
        }

        private void BuildHeader(Transform parent)
        {
            RectTransform row = CreateRect("Header", parent);
            HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            TextMeshProUGUI title = CreateText("Title", row, "<b>Controls</b>", 20f, TEXT_COLOR);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform hide = CreateRect("HideButton", row);
            hide.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;
            Image image = hide.gameObject.AddComponent<Image>();
            image.color = Color.white;
            Button button = hide.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.08f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.15f);
            colors.selectedColor = new Color(1f, 1f, 1f, 0f);
            button.colors = colors;
            hideButton = button;

            TextMeshProUGUI label = CreateText("Label", hide, $"Hide  <color=#{ColorUtility.ToHtmlStringRGB(MUTED_COLOR)}>H</color>", 15f, TEXT_COLOR);
            label.alignment = TextAlignmentOptions.Center;
            Stretch(label.rectTransform);
        }

        private void BuildSection(Transform parent, string heading)
        {
            TextMeshProUGUI text = CreateText("Section_" + heading, parent, heading.ToUpperInvariant(), 13f, MUTED_COLOR);
            text.characterSpacing = 6f;
            text.margin = new Vector4(0f, 8f, 0f, 0f);
        }

        private void BuildRow(Transform parent, string keys, string action)
        {
            RectTransform row = CreateRect("Row_" + action, parent);
            HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 14f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            TextMeshProUGUI keysText = CreateText("Keys", row, FormatKeys(keys), 15f, TEXT_COLOR);
            keysText.alignment = TextAlignmentOptions.MidlineRight;
            keysText.gameObject.AddComponent<LayoutElement>().preferredWidth = 230f;

            CreateText("Action", row, action, 15f, TEXT_COLOR); // sizes to its text; the card grows to the widest row
        }

        /// <summary>
        /// Turns "Alt + Left drag" into key chips joined by a muted "+"
        /// </summary>
        private static string FormatKeys(string keys)
        {
            string plus = $" <color=#{ColorUtility.ToHtmlStringRGB(MUTED_COLOR)}>+</color> ";
            string[] parts = keys.Split(new[] { " + " }, System.StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = $"<mark={CHIP_HEX} padding=\"8,8,4,4\">{parts[i]}</mark>";
            }
            return string.Join(plus, parts);
        }

        // ------------------------------------------------------------------ helpers

        private void AnchorTopRight(RectTransform rect)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-margin.x, -margin.y);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static RectTransform CreateRect(string objectName, Transform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static TextMeshProUGUI CreateText(string objectName, Transform parent, string text, float size, Color color)
        {
            RectTransform rect = CreateRect(objectName, parent);
            TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (label.font == null) label.font = TMP_Settings.defaultFontAsset;
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.richText = true;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            return label;
        }
    }
}
