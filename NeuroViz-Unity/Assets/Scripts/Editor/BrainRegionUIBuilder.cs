using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace NeuroViz.EditorTools
{
    /// <summary>
    /// Editor tool that builds the brain region UI (Canvas + <see cref="BrainRegionPanel"/>) in the open scene and wires it
    /// to the scene's <see cref="BrainRegionNavigator"/> <br/>
    /// Usage: NeuroViz > Brain Hierarchy > Create Region UI. Re-running replaces the existing UI. Undoable in one step
    /// </summary>
    public static class BrainRegionUIBuilder
    {
        private const string UndoName = "Create Brain Region UI";
        private const string CanvasName = "BrainRegionUI";

        // Dark theme: blue-tinted near-black surfaces, three text levels, one indigo accent (all text >= 4.5:1)
        private static readonly Color PanelColor = new Color32(0x0E, 0x10, 0x16, 0xF0);
        private static readonly Color ButtonColor = new Color32(0x1A, 0x1D, 0x27, 0xFF);
        private static readonly Color AccentColor = new Color32(0x55, 0x58, 0xE6, 0xFF);
        private static readonly Color TextColor = new Color32(0xEC, 0xEE, 0xF4, 0xFF);
        private static readonly Color SecondaryTextColor = new Color32(0xA3, 0xA9, 0xBC, 0xFF);
        private static readonly Color MutedTextColor = new Color32(0x8B, 0x91, 0xA6, 0xFF);

        private const float NavRowHeight = 22f; // Back / Reset to whole brain row

        private static Sprite roundedSprite;
        private static Sprite circleSprite;

        [MenuItem("NeuroViz/Brain Hierarchy/Create Region UI")]
        private static void CreateRegionUI()
        {
            BrainRegionNavigator navigator = Object.FindFirstObjectByType<BrainRegionNavigator>(FindObjectsInactive.Include);
            if (navigator == null)
            {
                EditorUtility.DisplayDialog(UndoName, "No BrainRegionNavigator in the scene. Run 'Organize Selected Brain' on the brain root first.", "OK");
                return;
            }

            roundedSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            circleSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");

            Undo.SetCurrentGroupName(UndoName);
            int undoGroup = Undo.GetCurrentGroup();

            GameObject existing = GameObject.Find(CanvasName);
            if (existing != null) Undo.DestroyObjectImmediate(existing);

            EnsureEventSystem();
            GameObject canvas = CreateCanvas();
            BrainRegionPanel panel = CreatePanel(canvas.transform, navigator);

            Undo.RegisterCreatedObjectUndo(canvas, UndoName);
            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(canvas.scene);
            Selection.activeGameObject = panel.gameObject;

            Debug.Log("[NeuroViz] Created brain region UI and wired it to the BrainRegionNavigator.", panel);
        }

        // ---------------------------------------------------------------- Scene objects

        /// <summary>
        /// Adds an EventSystem with the Input System UI module (the project uses the new Input System only)
        /// </summary>
        private static void EnsureEventSystem()
        {
            EventSystem eventSystem = Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (eventSystem == null)
            {
                var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                Undo.RegisterCreatedObjectUndo(go, UndoName);
                return;
            }

            // Swap out a legacy module, which throws errors when only the Input System is enabled
            StandaloneInputModule legacy = eventSystem.GetComponent<StandaloneInputModule>();
            if (legacy != null) Undo.DestroyObjectImmediate(legacy);
            if (eventSystem.GetComponent<InputSystemUIInputModule>() == null)
            {
                Undo.AddComponent<InputSystemUIInputModule>(eventSystem.gameObject);
            }
        }

        private static GameObject CreateCanvas()
        {
            var go = new GameObject(CanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            CanvasScaler scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            return go;
        }

        /// <summary>
        /// Builds the side panel: navigation row, breadcrumb, title, description, sub-region list and view-mode row
        /// </summary>
        private static BrainRegionPanel CreatePanel(Transform canvas, BrainRegionNavigator navigator)
        {
            // Panel docked to the left edge
            GameObject panelGo = CreateUIObject("BrainRegionPanel", canvas);
            RectTransform panelRect = panelGo.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0, 0);
            panelRect.anchorMax = new Vector2(0, 1);
            panelRect.pivot = new Vector2(0, 0.5f);
            panelRect.sizeDelta = new Vector2(340, -40);
            panelRect.anchoredPosition = new Vector2(20, 0);
            AddImage(panelGo, PanelColor);

            VerticalLayoutGroup layout = panelGo.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(16, 16, 16, 16);
            layout.spacing = 8;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            // Navigation row: Back + Whole brain
            GameObject navRow = CreateRow("NavigationRow", panelGo.transform, NavRowHeight);
            LayoutElement navLayout = navRow.GetComponent<LayoutElement>();
            navLayout.minHeight = NavRowHeight; // pin the row so the panel's layout group can't stretch it
            navLayout.flexibleHeight = 0;
            navRow.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = false;
            Button backButton = CreateButton("BackButton", navRow.transform, "< Back", ButtonColor, TextColor, 13);
            LayoutElement backLayout = backButton.gameObject.AddComponent<LayoutElement>();
            backLayout.preferredWidth = 76;
            backLayout.flexibleWidth = 0;
            backLayout.minHeight = backLayout.preferredHeight = NavRowHeight;
            Button homeButton = CreateButton("HomeButton", navRow.transform, "Reset to whole brain", ButtonColor, TextColor, 13);
            LayoutElement homeLayout = homeButton.gameObject.AddComponent<LayoutElement>();
            homeLayout.flexibleWidth = 1;
            homeLayout.minHeight = homeLayout.preferredHeight = NavRowHeight;
            UnityEventTools.AddVoidPersistentListener(homeButton.onClick, navigator.ResetToRoot);

            TextMeshProUGUI breadcrumb = CreateText("Breadcrumb", panelGo.transform, "Brain", 13, MutedTextColor, FontStyles.Normal);
            TextMeshProUGUI title = CreateText("Title", panelGo.transform, "Brain", 26, TextColor, FontStyles.Bold);
            TextMeshProUGUI description = CreateText("Description", panelGo.transform, "Click a region to explore its parts.", 15, SecondaryTextColor, FontStyles.Normal);

            CreateText("SubRegionsHeader", panelGo.transform, "SUB-REGIONS", 12, MutedTextColor, FontStyles.Bold);

            // Scrollable list of sub-region buttons
            Transform listContent = CreateScrollList(panelGo.transform);
            Button template = CreateButton("SubRegionButtonTemplate", listContent, "Sub-region", ButtonColor, TextColor, 15);
            template.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.MidlineLeft;
            template.GetComponentInChildren<TextMeshProUGUI>().margin = new Vector4(30, 0, 10, 0);
            template.gameObject.AddComponent<LayoutElement>().preferredHeight = 30;
            CreateSwatch(template.transform);
            template.gameObject.SetActive(false);

            // View mode row: how regions outside the focus are shown
            CreateText("ViewModeHeader", panelGo.transform, "OTHER REGIONS", 12, MutedTextColor, FontStyles.Bold);
            Button[] modeButtons = CreateViewModeControl(panelGo.transform, navigator);
            TextMeshProUGUI modeDescription = CreateText("ViewModeDescription", panelGo.transform,
                "Other regions are greyed out for context.", 12, SecondaryTextColor, FontStyles.Normal);

            CreateText("Hint", panelGo.transform, "", 12, MutedTextColor, FontStyles.Italic);

            // Wire the panel (the back button is hooked up by BrainRegionPanel at runtime)
            BrainRegionPanel panel = panelGo.AddComponent<BrainRegionPanel>();
            panel.navigator = navigator;
            panel.titleText = title;
            panel.breadcrumbText = breadcrumb;
            panel.descriptionText = description;
            panel.backButton = backButton;
            panel.subRegionListContainer = listContent;
            panel.subRegionButtonPrefab = template;
            panel.viewModeButtons = modeButtons;
            panel.viewModeDescriptionText = modeDescription;
            panel.activeToggleColor = AccentColor;
            panel.inactiveToggleColor = ButtonColor;
            panel.activeToggleTextColor = Color.white;
            panel.inactiveToggleTextColor = SecondaryTextColor;
            panel.chevronColor = MutedTextColor;
            return panel;
        }

        // ---------------------------------------------------------------- Helpers

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.layer = LayerMask.NameToLayer("UI");
            return go;
        }

        private static Image AddImage(GameObject go, Color color)
        {
            Image image = go.AddComponent<Image>();
            image.sprite = roundedSprite;
            image.type = Image.Type.Sliced;
            image.color = color;
            return image;
        }

        private static GameObject CreateRow(string name, Transform parent, float height)
        {
            GameObject row = CreateUIObject(name, parent);
            HorizontalLayoutGroup h = row.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            row.AddComponent<LayoutElement>().preferredHeight = height;
            return row;
        }

        private static TextMeshProUGUI CreateText(string name, Transform parent, string text, float size, Color color, FontStyles style)
        {
            GameObject go = CreateUIObject(name, parent);
            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Button CreateButton(string name, Transform parent, string label, Color background, Color textColor, float fontSize)
        {
            GameObject go = CreateUIObject(name, parent);
            Image image = AddImage(go, Color.white);
            Button button = go.AddComponent<Button>();
            button.targetGraphic = image;
            BrainRegionPanel.SetButtonColors(button, background); // state colours carry the background

            TextMeshProUGUI text = CreateText("Label", go.transform, label, fontSize, textColor, FontStyles.Normal);
            text.alignment = TextAlignmentOptions.Center;
            RectTransform textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;
            return button;
        }

        /// <summary>
        /// Builds the "Other regions" segmented control: a track holding three radio-style segments (Dimmed / Hidden / Visible) <br/>
        /// Each segment has a radio dot (Indicator) whose Hole makes it a ring when inactive; BrainRegionPanel styles the active one
        /// </summary>
        private static Button[] CreateViewModeControl(Transform parent, BrainRegionNavigator navigator)
        {
            GameObject track = CreateRow("ViewModeControl", parent, 30);
            LayoutElement trackLayout = track.GetComponent<LayoutElement>();
            trackLayout.minHeight = 30;
            trackLayout.flexibleHeight = 0;
            AddImage(track, ButtonColor);
            HorizontalLayoutGroup h = track.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(3, 3, 3, 3);
            h.spacing = 2;

            string[] labels = { "Dimmed", "Hidden", "Visible" }; // matches BrainRegionNavigator.OutsideFocusMode order
            var buttons = new Button[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                bool isActive = i == (int)navigator.outsideFocusMode;
                Button segment = CreateButton(labels[i] + "Option", track.transform, labels[i],
                    isActive ? AccentColor : ButtonColor, isActive ? Color.white : SecondaryTextColor, 13);
                TextMeshProUGUI label = segment.GetComponentInChildren<TextMeshProUGUI>();
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.margin = new Vector4(26, 0, 4, 0);
                label.fontStyle = isActive ? FontStyles.Bold : FontStyles.Normal;

                GameObject indicator = CreateUIObject("Indicator", segment.transform);
                RectTransform indicatorRect = indicator.GetComponent<RectTransform>();
                indicatorRect.anchorMin = indicatorRect.anchorMax = new Vector2(0, 0.5f);
                indicatorRect.anchoredPosition = new Vector2(14, 0);
                indicatorRect.sizeDelta = new Vector2(10, 10);
                Image dot = indicator.AddComponent<Image>();
                dot.sprite = circleSprite;
                dot.raycastTarget = false;
                dot.color = isActive ? Color.white : SecondaryTextColor;

                GameObject hole = CreateUIObject("Hole", indicator.transform);
                RectTransform holeRect = hole.GetComponent<RectTransform>();
                holeRect.sizeDelta = new Vector2(6, 6);
                Image holeImage = hole.AddComponent<Image>();
                holeImage.sprite = circleSprite;
                holeImage.raycastTarget = false;
                holeImage.color = ButtonColor;
                hole.SetActive(!isActive);

                UnityEventTools.AddIntPersistentListener(segment.onClick, navigator.SetOutsideFocusMode, i);
                buttons[i] = segment;
            }
            return buttons;
        }

        /// <summary>
        /// Adds the circular colour dot (tinted at runtime with the region's model colour) at the left of a button
        /// </summary>
        private static void CreateSwatch(Transform button)
        {
            GameObject swatch = CreateUIObject("Swatch", button);
            RectTransform rect = swatch.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0, 0.5f);
            rect.anchoredPosition = new Vector2(16, 0);
            rect.sizeDelta = new Vector2(10, 10);
            Image image = swatch.AddComponent<Image>();
            image.sprite = circleSprite;
            image.raycastTarget = false;
        }

        /// <summary>
        /// Creates a vertical scroll view that fills the remaining panel height, and returns its content transform
        /// </summary>
        private static Transform CreateScrollList(Transform parent)
        {
            GameObject scrollGo = CreateUIObject("SubRegionList", parent);
            scrollGo.AddComponent<LayoutElement>().flexibleHeight = 1;
            ScrollRect scroll = scrollGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;

            GameObject viewport = CreateUIObject("Viewport", scrollGo.transform);
            RectTransform viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            viewport.AddComponent<RectMask2D>();
            Image viewportImage = viewport.AddComponent<Image>(); // catches scroll-wheel events over gaps
            viewportImage.color = new Color(0, 0, 0, 0);

            GameObject content = CreateUIObject("Content", viewport.transform);
            RectTransform contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0, 1);
            contentRect.anchorMax = new Vector2(1, 1);
            contentRect.pivot = new Vector2(0.5f, 1);
            contentRect.sizeDelta = Vector2.zero;

            VerticalLayoutGroup v = content.AddComponent<VerticalLayoutGroup>();
            v.spacing = 4;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            content.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            return content.transform;
        }
    }
}
