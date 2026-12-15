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

        /// <summary>
        /// Text used when the footer is built (NeuroViz > UI > Build Scene UI, or at runtime if it wasn't). <br/>
        /// Once built, edit the footer's text in the scene instead. Leave empty for no footer
        /// </summary>
        [Header("Footer")]
        public string footerText = "Neuroviz v2, Albissus 2026";

        /// <summary>
        /// Colour used for the footer text and the line above it when the footer is built
        /// </summary>
        public Color footerColor = new Color32(0x8B, 0x91, 0xA6, 0xFF);

        /// <summary>
        /// The footer's text (built by <see cref="BuildFooter"/>)
        /// </summary>
        public TextMeshProUGUI footerLabel;

        /// <summary>
        /// Word in the footer that becomes a clickable link (first match, case ignored). Leave empty for no link
        /// </summary>
        public string footerLinkWord = "Albissus";

        /// <summary>
        /// Web address opened when <see cref="footerLinkWord"/> is clicked
        /// </summary>
        public string footerLinkUrl = "https://albissus.ca";

        /// <summary>
        /// Colour of the link text (it's also underlined)
        /// </summary>
        public Color footerLinkColor = new Color32(0xA3, 0xA6, 0xFF, 0xFF);

        private readonly List<Button> spawnedButtons = new List<Button>();
        private bool isBound;

        private void OnEnable() => Bind();

        // Start runs after every Awake, so the navigator singleton exists by now even if it wasn't assigned
        private void Start()
        {
            Bind();
            if (footerLabel == null) BuildFooter();
            SetUpFooterLink();
        }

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
        /// Turns <see cref="footerLinkWord"/> in the footer into a clickable link to <see cref="footerLinkUrl"/>. <br/>
        /// Done at runtime so the footer text in the scene stays plain and easy to edit
        /// </summary>
        private void SetUpFooterLink()
        {
            if (footerLabel == null || string.IsNullOrEmpty(footerLinkWord) || string.IsNullOrEmpty(footerLinkUrl)) return;

            string text = footerLabel.text;
            if (!text.Contains("<link"))
            {
                int index = text.IndexOf(footerLinkWord, System.StringComparison.OrdinalIgnoreCase);
                if (index < 0) return;
                string word = text.Substring(index, footerLinkWord.Length);
                string color = ColorUtility.ToHtmlStringRGB(footerLinkColor);
                footerLabel.text = text.Substring(0, index)
                    + $"<link=\"{footerLinkUrl}\"><color=#{color}><u>{word}</u></color></link>"
                    + text.Substring(index + footerLinkWord.Length);
            }

            footerLabel.richText = true;
            footerLabel.raycastTarget = true; // needed to receive clicks
            if (!footerLabel.TryGetComponent(out TMPLinkOpener _)) footerLabel.gameObject.AddComponent<TMPLinkOpener>();
        }

        /// <summary>
        /// Adds a "Footer" group (thin divider + <see cref="footerText"/>) as the last item in the panel's layout and assigns <see cref="footerLabel"/>. <br/>
        /// The sub-region list stretches to fill the panel, so this ends up at the bottom. Works in Edit mode (used by NeuroViz > UI > Build Scene UI)
        /// </summary>
        /// <returns>The footer GameObject, or null if <see cref="footerText"/> is empty</returns>
        public GameObject BuildFooter()
        {
            if (string.IsNullOrEmpty(footerText)) return null;

            var footer = new GameObject("Footer", typeof(RectTransform), typeof(VerticalLayoutGroup));
            footer.transform.SetParent(transform, false);
            footer.transform.SetAsLastSibling();
            VerticalLayoutGroup layout = footer.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var divider = new GameObject("Divider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            divider.transform.SetParent(footer.transform, false);
            Image line = divider.GetComponent<Image>();
            line.color = new Color(footerColor.r, footerColor.g, footerColor.b, 0.25f);
            line.raycastTarget = false;
            LayoutElement lineLayout = divider.GetComponent<LayoutElement>();
            lineLayout.minHeight = lineLayout.preferredHeight = 1f;

            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(footer.transform, false);
            TextMeshProUGUI text = label.GetComponent<TextMeshProUGUI>();
            text.font = titleText != null ? titleText.font : TMP_Settings.defaultFontAsset;
            text.text = footerText;
            text.fontSize = 12f;
            text.color = footerColor;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;

            footerLabel = text;
            return footer;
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
