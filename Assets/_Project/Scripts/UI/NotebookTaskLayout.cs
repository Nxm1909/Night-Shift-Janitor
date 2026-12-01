using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>Places every text baseline on the notebook's printed ruling, including wrapped translations.</summary>
    [DisallowMultipleComponent]
    public sealed class NotebookTaskLayout : MonoBehaviour
    {
        [SerializeField] private RectTransform page;
        private int _signature;
        private readonly List<TMP_Text> _labels = new();

        private void OnEnable() { _signature = 0; Canvas.willRenderCanvases += Arrange; }
        private void OnDisable() => Canvas.willRenderCanvases -= Arrange;

        private void Arrange()
        {
            if (page == null || page.rect.height <= 0) return;
            _labels.Clear();
            int signature = page.rect.size.GetHashCode();
            foreach (Transform child in transform)
            {
                var text = child.GetComponent<TMP_Text>();
                if (text == null || !child.gameObject.activeInHierarchy) continue;
                _labels.Add(text);
                signature = unchecked(signature * 31 + text.GetInstanceID());
                signature = unchecked(signature * 31 + text.text.GetHashCode());
            }
            if (signature == _signature) return;
            _signature = signature;
            float step = page.rect.height * 44f / 768f;
            float baseline = page.rect.height * 176f / 768f;
            foreach (TMP_Text text in _labels)
            {
                var rect = text.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
                rect.pivot = new Vector2(0, 1);
                rect.sizeDelta = new Vector2(page.rect.width - 140, 400);
                text.alignment = TextAlignmentOptions.TopLeft;
                text.margin = Vector4.zero;
                text.raycastTarget = false;
                text.enableAutoSizing = false;
                text.fontSize = 36;
                text.lineSpacing = 0;
                text.ForceMeshUpdate();
                if (text.textInfo.lineCount > 1)
                {
                    float original = text.textInfo.lineInfo[0].baseline - text.textInfo.lineInfo[1].baseline;
                    text.lineSpacing = 1;
                    text.ForceMeshUpdate();
                    float delta = text.textInfo.lineInfo[0].baseline - text.textInfo.lineInfo[1].baseline - original;
                    text.lineSpacing = Mathf.Abs(delta) > .001f ? (step - original) / delta : 0;
                    text.ForceMeshUpdate();
                }
                float first = text.textInfo.lineInfo[0].baseline;
                rect.anchoredPosition = new Vector2(80, -baseline - first);
                baseline += step * Mathf.Max(1, text.textInfo.lineCount);
            }
        }
    }
}
