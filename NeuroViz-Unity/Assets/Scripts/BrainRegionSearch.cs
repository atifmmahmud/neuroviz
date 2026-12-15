using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NeuroViz
{
    /// <summary>
    /// Search bar for the brain region panel: type a region name, see ranked suggestions, press Enter to jump to the closest match <br/>
    ///     Up/Down: choose a suggestion, Enter: go to it (the top one by default), Esc: clear <br/>
    ///     Clicking a suggestion also goes to it <br/>
    /// Ranking (best first): exact name, name starts with the query, every word starts a name word, name contains the query,
    /// initials ("stg"), words found in the parent path ("left temporal"), typo-tolerant match (edit distance), description mentions it. <br/>
    /// "left"/"right" (or l/r/lh/rh) in the query prefer that side. Ties go to shorter names higher in the hierarchy. <br/>
    /// The search bar is built into the scene by NeuroViz > UI > Build Scene UI (or <see cref="BuildUI"/>), inside <see cref="container"/>
    /// below the child named <see cref="insertAfterChildName"/>. If it hasn't been built when the scene starts, it's built at runtime instead
    /// </summary>
    public class BrainRegionSearch : MonoBehaviour
    {
        /// <summary>
        /// The navigator whose regions are searched. Defaults to BrainRegionNavigator.Instance
        /// </summary>
        public BrainRegionNavigator navigator;

        /// <summary>
        /// Panel to put the search bar in (should have a Vertical Layout Group). Defaults to this object
        /// </summary>
        [Header("Layout")]
        public RectTransform container;

        /// <summary>
        /// The search bar goes right below the child with this name (first if not found)
        /// </summary>
        public string insertAfterChildName = "NavigationRow";

        /// <summary>
        /// Most suggestions shown at once
        /// </summary>
        [Header("Behaviour")]
        public int maxSuggestions = 6;

        /// <summary>
        /// Move the camera to frame the region that was picked (uses the scene's <see cref="CameraController"/>)
        /// </summary>
        public bool frameCameraOnSelect = true;

        /// <summary>
        /// Placeholder shown in the empty search field
        /// </summary>
        public string placeholderText = "Search brain regions...";

        /// <summary>
        /// The search text field (built by <see cref="BuildUI"/>)
        /// </summary>
        [Header("Built UI (NeuroViz > UI > Build Scene UI)")]
        public TMP_InputField inputField;

        /// <summary>
        /// The suggestion dropdown, hidden until there is text (built by <see cref="BuildUI"/>). Needs a Canvas so it draws on top
        /// </summary>
        public RectTransform suggestionList;

        /// <summary>
        /// One button per suggestion slot, in order. Each needs a TextMeshProUGUI child (built by <see cref="BuildUI"/>)
        /// </summary>
        public List<Button> suggestionRows = new List<Button>();

        /// <summary>
        /// "No matching regions" text in the dropdown (optional, built by <see cref="BuildUI"/>)
        /// </summary>
        public TextMeshProUGUI noMatchesText;

        /// <summary>
        /// True if the field and dropdown are assigned
        /// </summary>
        public bool HasUI => inputField != null && suggestionList != null && suggestionRows.Count > 0;

        /// <summary>
        /// True while a text field is being typed in (this frame or last frame). <br/>
        /// Keyboard shortcuts (Esc/Backspace, F, H, arrows) check this so typing doesn't trigger them
        /// </summary>
        public static bool IsTyping => _typingLastFrame || AnyInputFieldFocused();

        private static bool _typingLastFrame;

        private static readonly Color FIELD_COLOR = new Color32(0x1A, 0x1D, 0x27, 0xFF);
        private static readonly Color LIST_COLOR = new Color32(0x22, 0x25, 0x31, 0xFA);
        private static readonly Color ROW_HIGHLIGHT_COLOR = new Color32(0x55, 0x58, 0xE6, 0x59);
        private static readonly Color ACCENT_COLOR = new Color32(0x55, 0x58, 0xE6, 0xFF);
        private static readonly Color TEXT_COLOR = new Color32(0xE6, 0xE8, 0xEF, 0xFF);
        private static readonly Color MUTED_COLOR = new Color32(0x8B, 0x91, 0xA6, 0xFF);

        private const float FIELD_HEIGHT = 40f;
        private const float ROW_HEIGHT = 34f;

        // Score tiers (higher is better). See ScoreEntry
        private const float SCORE_EXACT = 1000f;
        private const float SCORE_PREFIX = 900f;
        private const float SCORE_ALL_WORDS_PREFIX = 800f;
        private const float SCORE_CONTAINS = 700f;
        private const float SCORE_INITIALS = 650f;
        private const float SCORE_WITH_CONTEXT = 600f;
        private const float SCORE_FUZZY_BASE = 300f;
        private const float SCORE_FUZZY_RANGE = 250f;
        private const float SCORE_DESCRIPTION = 250f;

        /// <summary>
        /// Words left out of initials, e.g. "Opercular part of inferior frontal gyrus" -> "opifg"
        /// </summary>
        private static readonly HashSet<string> STOP_WORDS = new HashSet<string> { "of", "and", "the", "part" };

        private static readonly Regex SIDE_SUFFIX = new Regex(@"\.(l|r)$", RegexOptions.IgnoreCase);

        /// <summary>
        /// A searchable region with its name pre-processed
        /// </summary>
        private class Entry
        {
            public BrainRegion region;
            public string cleanName;        // shown in the UI: "Medial occipitotemporal gyrus (Parahippocampal)"
            public string name;             // normalized: "medial occipitotemporal gyrus parahippocampal"
            public string[] nameWords;
            public string initials;         // "mogp"
            public string side;             // "left", "right" or null
            public HashSet<string> contextWords; // words of every parent region
            public string description;      // normalized
            public string parentName;       // for the suggestion's second line
            public int depth;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<Entry> _results = new List<Entry>();
        private bool _indexBuilt;
        private int _highlighted;

        private Canvas _listCanvas;

        private void Start()
        {
            if (navigator == null) navigator = BrainRegionNavigator.Instance;
            if (!HasUI) BuildUI();
            WireUp();
            HideList();
        }

        /// <summary>
        /// Hooks the field and suggestion rows up to this script (listeners added in code aren't saved in the scene, so this runs on start)
        /// </summary>
        private void WireUp()
        {
            inputField.onValueChanged.AddListener(OnQueryChanged);
            inputField.onEndEdit.AddListener(OnEndEdit);
            inputField.onSubmit.AddListener(OnSubmit);
            inputField.onSelect.AddListener(OnFieldSelected);
            inputField.onDeselect.AddListener(OnFieldDeselected);

            _listCanvas = suggestionList.GetComponent<Canvas>();
            if (_listCanvas == null)
            {
                _listCanvas = suggestionList.gameObject.AddComponent<Canvas>();
                suggestionList.gameObject.AddComponent<GraphicRaycaster>();
            }

            for (int i = 0; i < suggestionRows.Count; i++)
            {
                int index = i;
                Button row = suggestionRows[i];
                if (row == null) continue;
                row.onClick.AddListener(() =>
                {
                    if (index < _results.Count) Select(_results[index].region);
                });

                // Hovering a row highlights it, like the arrow keys
                EventTrigger trigger = row.GetComponent<EventTrigger>();
                if (trigger == null) trigger = row.gameObject.AddComponent<EventTrigger>();
                var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
                enter.callback.AddListener(_ =>
                {
                    _highlighted = index;
                    UpdateRowHighlight();
                });
                trigger.triggers.Add(enter);
            }
        }

        private void Update()
        {
            if (inputField == null || !inputField.isFocused) return;
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            if (keyboard.downArrowKey.wasPressedThisFrame) MoveHighlight(1);
            if (keyboard.upArrowKey.wasPressedThisFrame) MoveHighlight(-1);
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                inputField.text = "";
                HideList();
                inputField.DeactivateInputField();
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            }
        }

        private void LateUpdate() => _typingLastFrame = AnyInputFieldFocused();

        // ------------------------------------------------------------------ public API

        /// <summary>
        /// Re-reads the regions. Call this if the hierarchy changes at runtime
        /// </summary>
        public void RebuildIndex()
        {
            _entries.Clear();
            if (navigator == null || navigator.rootRegion == null) return;

            foreach (BrainRegion region in navigator.rootRegion.GetComponentsInChildren<BrainRegion>(true))
            {
                _entries.Add(CreateEntry(region));
            }
            _indexBuilt = true;
        }

        /// <summary>
        /// Every region matching <paramref name="query"/>, best match first (empty if nothing matches)
        /// </summary>
        public List<BrainRegion> Search(string query, int limit)
        {
            RunSearch(query, limit);
            var regions = new List<BrainRegion>();
            foreach (Entry e in _results) regions.Add(e.region);
            return regions;
        }

        /// <summary>
        /// Focuses <paramref name="region"/> and clears the search
        /// </summary>
        public void Select(BrainRegion region)
        {
            if (region == null || navigator == null) return;
            navigator.FocusRegion(region);

            if (frameCameraOnSelect)
            {
                CameraController cameraController = FindAnyObjectByType<CameraController>();
                if (cameraController != null) cameraController.Frame(region.transform);
            }

            inputField.SetTextWithoutNotify("");
            HideList();
        }

        // ------------------------------------------------------------------ searching

        private void RunSearch(string query, int limit)
        {
            if (!_indexBuilt) RebuildIndex();
            _results.Clear();

            List<string> tokens = Tokenize(query);
            if (tokens.Count == 0) return;

            // Pull out "left"/"right" so they act as a side preference rather than words to match
            string wantedSide = null;
            var content = new List<string>();
            foreach (string t in tokens)
            {
                string side = t == "l" || t == "lh" || t == "left" ? "left"
                    : t == "r" || t == "rh" || t == "right" ? "right"
                    : null;
                if (side != null && wantedSide == null) wantedSide = side;
                else content.Add(t);
            }
            if (content.Count == 0) // the query was only a side word (e.g. "left"): match it as text
            {
                content = tokens;
                wantedSide = null;
            }
            string q = string.Join(" ", content);

            var scored = new List<(Entry entry, float score)>();
            foreach (Entry e in _entries)
            {
                float score = ScoreEntry(e, q, content);
                if (score <= 0f) continue;

                if (wantedSide != null)
                {
                    if (e.side == wantedSide) score += 30f;
                    else if (e.side == null) score -= 10f;
                    else score -= 400f; // opposite side
                }

                // Tie-breaks: shorter names, higher in the hierarchy, groups before single meshes
                score -= 0.5f * Mathf.Max(0, e.name.Length - q.Length);
                score -= 2f * e.depth;
                if (e.region.HasSubRegions) score += 3f;

                scored.Add((e, score));
            }

            scored.Sort((a, b) => b.score.CompareTo(a.score));
            for (int i = 0; i < scored.Count && i < limit; i++) _results.Add(scored[i].entry);
        }

        /// <summary>
        /// How well <paramref name="e"/> matches the query (0 = no match). The first test that passes sets the tier
        /// </summary>
        private static float ScoreEntry(Entry e, string q, List<string> tokens)
        {
            if (e.name == q) return SCORE_EXACT;
            if (e.name.StartsWith(q)) return SCORE_PREFIX;
            if (AllTokensPrefixWords(tokens, e.nameWords, null)) return SCORE_ALL_WORDS_PREFIX;
            if (e.name.Contains(q)) return SCORE_CONTAINS;

            string compact = q.Replace(" ", "");
            if (tokens.Count == 1 && compact.Length >= 2 && e.initials.Length >= 2 && e.initials.StartsWith(compact))
                return SCORE_INITIALS;

            if (AllTokensPrefixWords(tokens, e.nameWords, e.contextWords)) return SCORE_WITH_CONTEXT;

            float fuzzy = FuzzySimilarity(tokens, e.nameWords);
            if (fuzzy > 0f) return SCORE_FUZZY_BASE + SCORE_FUZZY_RANGE * fuzzy;

            if (!string.IsNullOrEmpty(e.description))
            {
                bool all = true;
                foreach (string t in tokens)
                {
                    if (t.Length < 3 || !e.description.Contains(t)) { all = false; break; }
                }
                if (all) return SCORE_DESCRIPTION;
            }
            return 0f;
        }

        /// <summary>
        /// True if every token starts some word of the name, or of the parent path when <paramref name="contextWords"/> is given
        /// (then at least one token must still be in the name)
        /// </summary>
        private static bool AllTokensPrefixWords(List<string> tokens, string[] nameWords, HashSet<string> contextWords)
        {
            bool anyInName = false;
            foreach (string t in tokens)
            {
                bool found = false;
                foreach (string w in nameWords)
                {
                    if (w.StartsWith(t)) { found = true; anyInName = true; break; }
                }
                if (!found && contextWords != null)
                {
                    foreach (string w in contextWords)
                    {
                        if (w.StartsWith(t)) { found = true; break; }
                    }
                }
                if (!found) return false;
            }
            return anyInName;
        }

        /// <summary>
        /// Typo-tolerant match: each token is compared with each name word (and that word's beginning, for half-typed words)
        /// using edit distance. Returns the average similarity (0..1), or 0 if any token is too far off
        /// </summary>
        private static float FuzzySimilarity(List<string> tokens, string[] nameWords)
        {
            float total = 0f;
            foreach (string t in tokens)
            {
                if (t.Length < 3) return 0f; // too short to guess typos reliably
                float best = 0f;
                foreach (string w in nameWords)
                {
                    best = Mathf.Max(best, Similarity(t, w));
                    // Half-typed word: compare with the word's beginning, a letter shorter/longer than the token
                    for (int len = t.Length - 1; len <= t.Length + 1; len++)
                    {
                        if (len > 0 && len < w.Length) best = Mathf.Max(best, Similarity(t, w.Substring(0, len)));
                    }
                }
                if (best < 0.6f) return 0f;
                total += best;
            }
            float average = total / tokens.Count;
            return average >= 0.7f ? average : 0f;
        }

        /// <summary>
        /// 1 - (edit distance / longer length): 1 = identical, 0 = nothing in common
        /// </summary>
        private static float Similarity(string a, string b)
        {
            int maxLength = Mathf.Max(a.Length, b.Length);
            return maxLength == 0 ? 1f : 1f - (float)EditDistance(a, b) / maxLength;
        }

        /// <summary>
        /// Optimal string alignment distance: the number of single-letter inserts, deletes, substitutions
        /// or swaps of two neighbouring letters needed to turn <paramref name="a"/> into <paramref name="b"/>
        /// </summary>
        private static int EditDistance(string a, string b)
        {
            int n = a.Length, m = b.Length;
            var d = new int[n + 1, m + 1];
            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;
            for (int i = 1; i <= n; i++)
            {
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Mathf.Min(Mathf.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                        d[i, j] = Mathf.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
            return d[n, m];
        }

        // ------------------------------------------------------------------ indexing helpers

        private Entry CreateEntry(BrainRegion region)
        {
            string raw = region.DisplayName.Trim();
            string side = null;
            Match suffix = SIDE_SUFFIX.Match(raw);
            if (suffix.Success)
            {
                side = suffix.Groups[1].Value.ToLowerInvariant() == "l" ? "left" : "right";
                raw = raw.Substring(0, suffix.Index);
            }

            var e = new Entry
            {
                region = region,
                cleanName = CleanName(raw),
                side = side,
                contextWords = new HashSet<string>(),
                description = Normalize(region.description ?? ""),
            };
            e.name = Normalize(raw);
            e.nameWords = e.name.Split(' ');

            var initials = new StringBuilder();
            foreach (string w in e.nameWords)
            {
                if (w.Length > 0 && !STOP_WORDS.Contains(w)) initials.Append(w[0]);
            }
            e.initials = initials.ToString();

            // Parent path: context words, depth, and the side if a parent says it (e.g. "Left Hemisphere")
            for (BrainRegion p = region.ParentRegion; p != null; p = p.ParentRegion)
            {
                e.depth++;
                foreach (string w in Tokenize(SIDE_SUFFIX.Replace(p.DisplayName, ""))) e.contextWords.Add(w);
                if (e.side == null)
                {
                    string pn = " " + Normalize(p.DisplayName) + " ";
                    if (pn.Contains(" left ")) e.side = "left";
                    else if (pn.Contains(" right ")) e.side = "right";
                }
                if (p == navigator.rootRegion) break;
            }
            if (region.ParentRegion != null) e.parentName = CleanName(SIDE_SUFFIX.Replace(region.ParentRegion.DisplayName.Trim(), ""));
            return e;
        }

        /// <summary>
        /// Lowercase, punctuation removed, single spaces: "Orbital part of  inferior frontal gyrus" -> "orbital part of inferior frontal gyrus"
        /// </summary>
        private static string Normalize(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool lastSpace = true;
            foreach (char c in s.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                    lastSpace = false;
                }
                else if (!lastSpace && (char.IsWhiteSpace(c) || c == '_' || c == '-' || c == '/' || c == '(' || c == ')' || c == ','))
                {
                    sb.Append(' ');
                    lastSpace = true;
                }
                // other characters (* ' .) are dropped without a space: "heschl's" -> "heschls"
            }
            return sb.ToString().Trim();
        }

        private static List<string> Tokenize(string s)
        {
            var tokens = new List<string>();
            foreach (string t in Normalize(s).Split(' '))
            {
                if (t.Length > 0) tokens.Add(t);
            }
            return tokens;
        }

        /// <summary>
        /// Name for display: no "*" markers or double spaces
        /// </summary>
        private static string CleanName(string s) => Regex.Replace(s.Replace("*", ""), @"\s+", " ").Trim();

        // ------------------------------------------------------------------ suggestions UI

        private void OnQueryChanged(string query)
        {
            RunSearch(query, Mathf.Min(maxSuggestions, suggestionRows.Count));
            _highlighted = 0;
            ShowResults(query);
        }

        private void OnSubmit(string query)
        {
            if (_results.Count > 0) Select(_results[Mathf.Clamp(_highlighted, 0, _results.Count - 1)].region);
        }

        /// <summary>
        /// TMP_InputField stops editing on Esc by itself, so clear the search here too
        /// </summary>
        private void OnEndEdit(string query)
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame) return;
            inputField.SetTextWithoutNotify("");
            HideList();
        }

        private void OnFieldSelected(string query)
        {
            if (!string.IsNullOrWhiteSpace(query)) OnQueryChanged(query);
        }

        private void OnFieldDeselected(string query)
        {
            // Keep the list open if the click that took focus away was on a suggestion (its onClick runs next)
            var mouse = Mouse.current;
            if (mouse != null && suggestionList.gameObject.activeSelf
                && RectTransformUtility.RectangleContainsScreenPoint(suggestionList, mouse.position.ReadValue(), null))
                return;
            HideList();
        }

        private void MoveHighlight(int step)
        {
            if (_results.Count == 0) return;
            _highlighted = (_highlighted + step + _results.Count) % _results.Count;
            UpdateRowHighlight();
        }

        private void ShowResults(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                HideList();
                return;
            }

            suggestionList.gameObject.SetActive(true);
            // Draw above the panel content below the search bar (must be set while active)
            _listCanvas.overrideSorting = true;
            _listCanvas.sortingOrder = 100;

            string q = string.Join(" ", Tokenize(query));
            for (int i = 0; i < suggestionRows.Count; i++)
            {
                bool used = i < _results.Count;
                suggestionRows[i].gameObject.SetActive(used);
                if (!used) continue;
                suggestionRows[i].GetComponentInChildren<TextMeshProUGUI>().text = FormatRow(_results[i], q);
            }
            if (noMatchesText != null) noMatchesText.gameObject.SetActive(_results.Count == 0);
            UpdateRowHighlight();
        }

        /// <summary>
        /// "<b>Superior <mark>temporal</mark> gyrus</b>  Left · Lateral Temporal Cortex"
        /// </summary>
        private static string FormatRow(Entry e, string q)
        {
            string name = e.cleanName;
            int index = q.Length > 0 ? name.ToLowerInvariant().IndexOf(q) : -1;
            if (index >= 0)
            {
                string accent = ColorUtility.ToHtmlStringRGB(ACCENT_COLOR);
                name = name.Substring(0, index) + $"<color=#{accent}>" + name.Substring(index, q.Length) + "</color>" + name.Substring(index + q.Length);
            }

            string context = e.parentName ?? "";
            if (e.side != null && !context.ToLowerInvariant().Contains(e.side))
            {
                string side = e.side == "left" ? "Left" : "Right";
                context = string.IsNullOrEmpty(context) ? side : side + " · " + context;
            }

            string muted = ColorUtility.ToHtmlStringRGB(MUTED_COLOR);
            return $"<b>{name}</b>  <size=80%><color=#{muted}>{context}</color></size>";
        }

        private void UpdateRowHighlight()
        {
            for (int i = 0; i < suggestionRows.Count; i++)
            {
                suggestionRows[i].image.color = i == _highlighted && i < _results.Count ? ROW_HIGHLIGHT_COLOR : new Color(1f, 1f, 1f, 0f);
            }
        }

        private void HideList()
        {
            if (suggestionList != null) suggestionList.gameObject.SetActive(false);
        }

        private static bool AnyInputFieldFocused()
        {
            EventSystem es = EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            return es.currentSelectedGameObject.TryGetComponent(out TMP_InputField field) && field.isFocused;
        }

        // ------------------------------------------------------------------ UI building

        /// <summary>
        /// Builds the search field and suggestion dropdown in <see cref="container"/> and assigns the "Built UI" fields. <br/>
        /// Works in Edit mode (used by NeuroViz > UI > Build Scene UI)
        /// </summary>
        /// <returns>The search bar's root GameObject</returns>
        public GameObject BuildUI()
        {
            if (container == null) container = transform as RectTransform;

            // Root: one row in the panel's layout
            RectTransform root = CreateRect("RegionSearch", container);
            Transform after = container.Find(insertAfterChildName);
            root.SetSiblingIndex(after != null ? after.GetSiblingIndex() + 1 : 0);
            root.sizeDelta = new Vector2(root.sizeDelta.x, FIELD_HEIGHT);
            LayoutElement rootLayout = root.gameObject.AddComponent<LayoutElement>();
            rootLayout.minHeight = rootLayout.preferredHeight = FIELD_HEIGHT;

            // Input field (built inactive so TMP_InputField initialises with its parts in place)
            RectTransform field = CreateRect("SearchField", root);
            field.gameObject.SetActive(false);
            Stretch(field);
            Image fieldImage = field.gameObject.AddComponent<Image>();
            fieldImage.color = FIELD_COLOR;

            RectTransform textArea = CreateRect("Text Area", field);
            Stretch(textArea);
            textArea.offsetMin = new Vector2(12f, 4f);
            textArea.offsetMax = new Vector2(-12f, -4f);
            textArea.gameObject.AddComponent<RectMask2D>();

            TextMeshProUGUI placeholder = CreateText("Placeholder", textArea, placeholderText, 16f, MUTED_COLOR);
            placeholder.fontStyle = FontStyles.Italic;
            placeholder.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(placeholder.rectTransform);

            TextMeshProUGUI text = CreateText("Text", textArea, "", 16f, TEXT_COLOR);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(text.rectTransform);

            inputField = field.gameObject.AddComponent<TMP_InputField>();
            inputField.targetGraphic = fieldImage;
            inputField.textViewport = textArea;
            inputField.textComponent = text;
            inputField.placeholder = placeholder;
            inputField.fontAsset = text.font;
            inputField.pointSize = 16f;
            inputField.lineType = TMP_InputField.LineType.SingleLine;
            inputField.richText = false;
            inputField.restoreOriginalTextOnEscape = false;
            inputField.caretColor = TEXT_COLOR;
            inputField.customCaretColor = true;
            inputField.selectionColor = new Color(ACCENT_COLOR.r, ACCENT_COLOR.g, ACCENT_COLOR.b, 0.45f);
            fieldImage.color = Color.white; // tinted by the colour block below
            ColorBlock colors = inputField.colors;
            colors.normalColor = FIELD_COLOR;
            colors.highlightedColor = Color.Lerp(FIELD_COLOR, Color.white, 0.06f);
            colors.selectedColor = Color.Lerp(FIELD_COLOR, ACCENT_COLOR, 0.18f);
            colors.pressedColor = colors.selectedColor;
            colors.colorMultiplier = 1f;
            inputField.colors = colors;
            field.gameObject.SetActive(true);

            // Suggestion list: hangs below the field, outside the layout, drawn on top
            suggestionList = CreateRect("Suggestions", root);
            suggestionList.anchorMin = new Vector2(0f, 0f);
            suggestionList.anchorMax = new Vector2(1f, 0f);
            suggestionList.pivot = new Vector2(0.5f, 1f);
            suggestionList.anchoredPosition = new Vector2(0f, -4f);
            suggestionList.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            suggestionList.gameObject.AddComponent<Image>().color = LIST_COLOR; // also blocks clicks from reaching the brain
            suggestionList.gameObject.AddComponent<Canvas>();
            suggestionList.gameObject.AddComponent<GraphicRaycaster>();
            VerticalLayoutGroup listLayout = suggestionList.gameObject.AddComponent<VerticalLayoutGroup>();
            listLayout.padding = new RectOffset(4, 4, 4, 4);
            listLayout.spacing = 2f;
            listLayout.childControlWidth = true;
            listLayout.childControlHeight = true;
            listLayout.childForceExpandWidth = true;
            listLayout.childForceExpandHeight = false;
            suggestionList.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            suggestionRows = new List<Button>();
            for (int i = 0; i < Mathf.Max(1, maxSuggestions); i++) suggestionRows.Add(CreateRow(i));

            noMatchesText = CreateText("NoMatches", suggestionList, "No matching regions", 15f, MUTED_COLOR);
            noMatchesText.fontStyle = FontStyles.Italic;
            noMatchesText.margin = new Vector4(10f, 6f, 10f, 6f);

            TextMeshProUGUI hint = CreateText("Hint", suggestionList, "Up/Down to choose  ·  Enter to go  ·  Esc to clear", 12f, MUTED_COLOR);
            hint.margin = new Vector4(10f, 4f, 10f, 2f);

            suggestionList.gameObject.SetActive(false); // shown while typing
            return root.gameObject;
        }

        private Button CreateRow(int index)
        {
            RectTransform row = CreateRect("Suggestion_" + index, suggestionList);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = ROW_HEIGHT;
            Image image = row.gameObject.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0f);
            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None; // highlight is drawn by UpdateRowHighlight
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            row.gameObject.AddComponent<EventTrigger>(); // hover highlight, hooked up in WireUp

            TextMeshProUGUI label = CreateText("Label", row, "", 15f, TEXT_COLOR);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.overflowMode = TextOverflowModes.Ellipsis;
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(10f, 0f);
            label.rectTransform.offsetMax = new Vector2(-10f, 0f);
            return button;
        }

        private static RectTransform CreateRect(string objectName, Transform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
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
