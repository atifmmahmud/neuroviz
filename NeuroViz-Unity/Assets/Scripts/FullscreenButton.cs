using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NeuroViz
{
    /// <summary>
    /// A button that switches fullscreen on and off (in WebGL builds it makes the game canvas fill the screen) <br/>
    /// Built into the scene by NeuroViz > UI > Build Scene UI (see <see cref="Build"/>). Its label follows the current state
    /// </summary>
    public class FullscreenButton : MonoBehaviour, IPointerDownHandler
    {
        /// <summary>
        /// The text on the button (optional)
        /// </summary>
        public TextMeshProUGUI label;

        /// <summary>
        /// Label while windowed
        /// </summary>
        public string enterText = "Fullscreen";

        /// <summary>
        /// Label while fullscreen
        /// </summary>
        public string exitText = "Exit fullscreen";

        /// <summary>
        /// Name of the GameObject <see cref="Build"/> creates (used to find and replace it)
        /// </summary>
        public const string OBJECT_NAME = "FullscreenButton";

        private static readonly Color PANEL_COLOR = new Color32(0x1A, 0x1D, 0x27, 0xE6);
        private static readonly Color ACCENT_COLOR = new Color32(0x55, 0x58, 0xE6, 0xFF);
        private static readonly Color TEXT_COLOR = new Color32(0xE6, 0xE8, 0xEF, 0xFF);

        private bool _wasFullscreen;

        private void Start() => UpdateLabel();

        private void Update()
        {
            if (Screen.fullScreen != _wasFullscreen) UpdateLabel();
        }

        /// <summary>
        /// Uses pointer down rather than click: browsers only allow fullscreen inside a user input event, and Unity
        /// makes the request on the following mouse-up, which keeps it inside this same click
        /// </summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Toggle();
        }

        /// <summary>
        /// Switches between fullscreen and windowed
        /// </summary>
        public void Toggle() => Screen.fullScreen = !Screen.fullScreen;

        private void UpdateLabel()
        {
            _wasFullscreen = Screen.fullScreen;
            if (label != null) label.text = _wasFullscreen ? exitText : enterText;
        }

        /// <summary>
        /// Creates the button in the bottom-right corner of <paramref name="canvas"/>, just above the Drag parts panel. Works in Edit mode
        /// </summary>
        /// <returns>The new button's GameObject</returns>
        public static GameObject Build(Canvas canvas)
        {
            var go = new GameObject(OBJECT_NAME, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(canvas.rootCanvas.transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-16f, 72f); // the Drag parts panel is 48 high at 16 from the bottom
            rect.sizeDelta = new Vector2(150f, 36f);

            Image image = go.GetComponent<Image>();
            image.color = Color.white;
            Button button = go.GetComponent<Button>(); // only for the hover/press colours; clicks are handled by OnPointerDown
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            ColorBlock colors = button.colors;
            colors.normalColor = PANEL_COLOR;
            colors.highlightedColor = Color.Lerp(PANEL_COLOR, ACCENT_COLOR, 0.35f);
            colors.pressedColor = ACCENT_COLOR;
            colors.selectedColor = PANEL_COLOR;
            button.colors = colors;

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(go.transform, false);
            var labelRect = (RectTransform)labelGo.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
            TextMeshProUGUI text = labelGo.GetComponent<TextMeshProUGUI>();
            if (text.font == null) text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = 16f;
            text.color = TEXT_COLOR;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;

            FullscreenButton fullscreen = go.AddComponent<FullscreenButton>();
            fullscreen.label = text;
            text.text = fullscreen.enterText;
            return go;
        }
    }
}
