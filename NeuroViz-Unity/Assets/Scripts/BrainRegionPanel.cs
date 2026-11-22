using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NeuroViz
{
    /// <summary>
    /// UI for <see cref="BrainRegionNavigator"/>: shows the focused region's name, path and description, <br/>
    /// a back button, a button per sub-region with a colour dot matching the model, and view-mode toggles
    /// </summary>
    public class BrainRegionPanel : MonoBehaviour
    {
        /// <summary>
        /// The navigator to display. Defaults to BrainRegionNavigator.Instance
        /// </summary>
        public BrainRegionNavigator navigator;

        /// <summary>
        /// Shows the focused region's name
        /// </summary>
        public TextMeshProUGUI titleText;

        /// <summary>
        /// Shows the path, e.g. "Brain > Cerebrum > Left Hemisphere" (optional)
        /// </summary>
        public TextMeshProUGUI breadcrumbText;

        /// <summary>
        /// Shows the focused region's description (optional)
        /// </summary>
        public TextMeshProUGUI descriptionText;

        /// <summary>
        /// Goes up one level. Disabled at the root (optional)
        /// </summary>
        public Button backButton;

        /// <summary>
        /// Parent for the sub-region buttons, ideally with a Vertical Layout Group (optional)
        /// </summary>
        public Transform subRegionListContainer;

        /// <summary>
        /// Template button for a sub-region. Needs a TextMeshProUGUI in its children for the label, <br/>
        /// and a child Image named <see cref="swatchChildName"/> that is tinted with the region's model colour
        /// </summary>
        public Button subRegionButtonPrefab;

        /// <summary>
        /// Name of the colour dot Image inside the sub-region button
        /// </summary>
        public string swatchChildName = "Swatch";

        /// <summary>
        /// Colour of the "&gt;" shown after sub-regions that can be drilled into
        /// </summary>
        public Color chevronColor = new Color32(0x8B, 0x91, 0xA6, 0xFF);

        /// <summary>
        /// Segments of the view-mode control, in <see cref="BrainRegionNavigator.OutsideFocusMode"/> order (Dim, Hide, Show) (optional) <br/>
        /// Each works like a radio button: the active one is filled with <see cref="activeToggleColor"/>. <br/>
        /// Optional children: a TextMeshProUGUI label, and an Image named <see cref="indicatorChildName"/>
        /// (the radio dot) with a child Image named <see cref="indicatorHoleChildName"/> that turns it into a ring when inactive
        /// </summary>
        public Button[] viewModeButtons;

        /// <summary>
        /// Background of the active view-mode segment
        /// </summary>
        public Color activeToggleColor = new Color32(0x55, 0x58, 0xE6, 0xFF);

        /// <summary>
        /// Background of inactive view-mode segments (same as the control's track so they blend in)
        /// </summary>
        public Color inactiveToggleColor = new Color32(0x1A, 0x1D, 0x27, 0xFF);

        /// <summary>
        /// Label and radio-dot colour of the active segment
        /// </summary>
        public Color activeToggleTextColor = Color.white;

        /// <summary>
        /// Label and radio-ring colour of inactive segments
        /// </summary>
        public Color inactiveToggleTextColor = new Color32(0xA3, 0xA9, 0xBC, 0xFF);

        /// <summary>
        /// Name of the radio dot Image inside each view-mode segment
        /// </summary>
        public string indicatorChildName = "Indicator";

        /// <summary>
        /// Name of the Image inside the radio dot that makes it a ring when the segment is inactive
        /// </summary>
        public string indicatorHoleChildName = "Hole";

        /// <summary>
        /// Explains the current view mode under the control (optional)
        /// </summary>
        public TextMeshProUGUI viewModeDescriptionText;

        /// <summary>
        /// Text for <see cref="viewModeDescriptionText"/>, in OutsideFocusMode order
        /// </summary>
        public string[] viewModeDescriptions =
        {
            "Other regions are greyed out for context.",
            "Only the selected region is shown.",
            "All regions keep their normal look.",
        };

        /// <summary>
        /// Text shown in the description area when a region has no description
        /// </summary>
        public string emptyDescriptionText = "";

        private readonly List<Button> spawnedButtons = new List<Button>();
        private bool isBound;

        private void OnEnable() => Bind();

        // Start runs after every Awake, so the navigator singleton exists by now even if it wasn't assigned
        private void Start() => Bind();

        private void OnDisable()
        {
            if (!isBound) return;
            navigator.onFocusChanged.RemoveListener(Refresh);
            navigator.OutsideFocusModeChanged -= UpdateViewModeButtons;
            if (backButton != null) backButton.onClick.RemoveListener(navigator.GoUp);
            isBound = false;
        }

        /// <summary>
        /// Subscribes to the navigator and shows its current state
        /// </summary>
        private void Bind()
        {
            if (isBound) return;
            if (navigator == null) navigator = BrainRegionNavigator.Instance;
            if (navigator == null) return;

            navigator.onFocusChanged.AddListener(Refresh);
            navigator.OutsideFocusModeChanged += UpdateViewModeButtons;
            if (backButton != null) backButton.onClick.AddListener(navigator.GoUp);
            isBound = true;

            UpdateViewModeButtons(navigator.outsideFocusMode);
            if (navigator.CurrentFocus != null) Refresh(navigator.CurrentFocus);
        }

        /// <summary>
        /// Updates all UI elements for <paramref name="region"/>
        /// </summary>
        public void Refresh(BrainRegion region)
        {
            if (region == null) return;

            if (titleText != null) titleText.text = region.DisplayName;
            if (breadcrumbText != null) breadcrumbText.text = region.GetPath(" > ", navigator.rootRegion);
            if (descriptionText != null)
            {
                descriptionText.text = string.IsNullOrEmpty(region.description) ? emptyDescriptionText : region.description;
            }
            if (backButton != null) backButton.interactable = region != navigator.rootRegion && region.ParentRegion != null;

            RebuildSubRegionButtons(region);
        }

        /// <summary>
        /// Creates one button per sub-region of <paramref name="region"/>, each with a colour dot matching the model
        /// </summary>
        private void RebuildSubRegionButtons(BrainRegion region)
        {
            foreach (Button b in spawnedButtons)
            {
                if (b != null) Destroy(b.gameObject);
            }
            spawnedButtons.Clear();

            if (subRegionListContainer == null || subRegionButtonPrefab == null) return;

            string chevron = $"  <color=#{ColorUtility.ToHtmlStringRGB(chevronColor)}>></color>";
            IReadOnlyList<BrainRegion> subs = region.SubRegions;
            for (int i = 0; i < subs.Count; i++)
            {
                BrainRegion sub = subs[i];
                Button button = Instantiate(subRegionButtonPrefab, subRegionListContainer);
                button.gameObject.SetActive(true);
                button.name = "SubRegion_" + sub.DisplayName;

                TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null) label.text = sub.HasSubRegions ? sub.DisplayName + chevron : sub.DisplayName;

                Transform swatch = button.transform.Find(swatchChildName);
                if (swatch != null && swatch.TryGetComponent(out Image swatchImage))
                {
                    swatchImage.color = navigator.GetSubRegionColor(sub, i);
                }

                button.onClick.AddListener(() => navigator.FocusRegion(sub));
                spawnedButtons.Add(button);
            }
        }

        /// <summary>
        /// Highlights the view-mode button that matches <paramref name="mode"/>
        /// </summary>
        private void UpdateViewModeButtons(BrainRegionNavigator.OutsideFocusMode mode)
        {
            int index = (int)mode;
            if (viewModeButtons != null)
            {
                for (int i = 0; i < viewModeButtons.Length; i++)
                {
                    Button segment = viewModeButtons[i];
                    if (segment == null) continue;
                    bool isActive = i == index;
                    Color foreground = isActive ? activeToggleTextColor : inactiveToggleTextColor;

                    SetButtonColors(segment, isActive ? activeToggleColor : inactiveToggleColor);

                    TextMeshProUGUI label = segment.GetComponentInChildren<TextMeshProUGUI>(true);
                    if (label != null)
                    {
                        label.color = foreground;
                        label.fontStyle = isActive ? FontStyles.Bold : FontStyles.Normal;
                    }

                    // Radio dot: filled when active, ring when inactive
                    Transform indicator = segment.transform.Find(indicatorChildName);
                    if (indicator != null)
                    {
                        if (indicator.TryGetComponent(out Image dot)) dot.color = foreground;
                        Transform hole = indicator.Find(indicatorHoleChildName);
                        if (hole != null)
                        {
                            hole.gameObject.SetActive(!isActive);
                            if (hole.TryGetComponent(out Image holeImage)) holeImage.color = inactiveToggleColor;
                        }
                    }
                }
            }

            if (viewModeDescriptionText != null && viewModeDescriptions != null && index >= 0 && index < viewModeDescriptions.Length)
            {
                viewModeDescriptionText.text = viewModeDescriptions[index];
            }
        }

        /// <summary>
        /// Sets a button's state colours from one base colour (hover/press get lighter, which suits a dark theme)
        /// </summary>
        public static void SetButtonColors(Button button, Color baseColor)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = baseColor;
            colors.selectedColor = baseColor;
            colors.highlightedColor = Color.Lerp(baseColor, Color.white, 0.08f);
            colors.pressedColor = Color.Lerp(baseColor, Color.white, 0.16f);
            colors.disabledColor = new Color(baseColor.r, baseColor.g, baseColor.b, 0.4f);
            colors.colorMultiplier = 1f;
            button.colors = colors;
            if (button.image != null) button.image.color = Color.white;
        }
    }
}
