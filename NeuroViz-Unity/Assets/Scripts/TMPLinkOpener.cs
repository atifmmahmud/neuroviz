using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace NeuroViz
{
    /// <summary>
    /// Opens web links written in a TextMeshPro text with &lt;link="https://..."&gt;...&lt;/link&gt; when they're clicked <br/>
    /// The text needs Raycast Target on. Only http/https links are opened
    /// </summary>
    [RequireComponent(typeof(TMP_Text))]
    public class TMPLinkOpener : MonoBehaviour, IPointerDownHandler
    {
        private TMP_Text _text;

        private void Awake() => _text = GetComponent<TMP_Text>();

        /// <summary>
        /// Uses pointer down rather than click: in WebGL builds Unity opens the URL on the following mouse-up,
        /// which keeps it inside the same click so the browser doesn't block the new tab
        /// </summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            int index = TMP_TextUtilities.FindIntersectingLink(_text, eventData.position, eventData.pressEventCamera);
            if (index < 0) return;

            string url = _text.textInfo.linkInfo[index].GetLinkID();
            if (url.StartsWith("https://") || url.StartsWith("http://")) Application.OpenURL(url);
        }
    }
}
