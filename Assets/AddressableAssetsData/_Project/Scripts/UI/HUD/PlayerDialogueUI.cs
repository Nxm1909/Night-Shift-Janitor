using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NightShiftJanitor.Localization;

namespace NightShiftJanitor.UI
{
    /// <summary>Short player thoughts shown above the hotbar without blocking controls.</summary>
    public sealed class PlayerDialogueUI : MonoBehaviour
    {
        private CanvasGroup _group;
        private TextMeshProUGUI _text;
        private Coroutine _sequence;
        private string _currentLine = string.Empty;

        private void LateUpdate()
        {
            if (_text == null) return;
            _text.text = _currentLine switch
            {
                "gì vậy nhỉ?" => GameLocalization.Pair(_currentLine, "What was that?"),
                "mình nên bật đèn lên để kiểm tra" => GameLocalization.Pair(_currentLine, "I should turn on the lights and check."),
                _ => GameLocalization.Text(_currentLine)
            };
        }

        public static PlayerDialogueUI Show(params string[] lines)
        {
            var dialogue = FindAnyObjectByType<PlayerDialogueUI>();
            if (dialogue == null)
            {
                var root = new GameObject("Player Dialogue", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 50;
                var scaler = root.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.matchWidthOrHeight = 0.5f;
                dialogue = root.AddComponent<PlayerDialogueUI>();
            }
            dialogue.Clear();
            dialogue._sequence = dialogue.StartCoroutine(dialogue.Play(lines));
            return dialogue;
        }

        private void Awake()
        {
            var panel = new GameObject("Dialogue Frame", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            panel.transform.SetParent(transform, false);
            var rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0);
            rect.anchoredPosition = new Vector2(0, 220);
            rect.sizeDelta = new Vector2(860, 104);
            var image = panel.GetComponent<Image>();
            image.color = new Color(0.025f, 0.025f, 0.035f, 0.8f);
            image.raycastTarget = false;
            _group = panel.GetComponent<CanvasGroup>();
            _group.alpha = 0;
            _group.interactable = false;
            _group.blocksRaycasts = false;
            var label = new GameObject("Player Thought", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(panel.transform, false);
            var labelRect = label.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(24, 14);
            labelRect.offsetMax = new Vector2(-24, -14);
            _text = label.GetComponent<TextMeshProUGUI>();
            _text.font = TMP_Settings.defaultFontAsset;
            _text.fontSize = 32;
            _text.color = Color.white;
            _text.alignment = TextAlignmentOptions.Center;
            _text.raycastTarget = false;
        }

        private IEnumerator Play(string[] lines)
        {
            foreach (string line in lines)
            {
                _currentLine = line;
                LateUpdate();
                _group.alpha = 1;
                yield return new WaitForSeconds(2f);
            }
            _group.alpha = 0;
            _text.text = string.Empty;
            _currentLine = string.Empty;
            _sequence = null;
        }

        public void Clear()
        {
            if (_sequence != null) StopCoroutine(_sequence);
            _sequence = null;
            _currentLine = string.Empty;
            if (_group != null) _group.alpha = 0;
            if (_text != null) _text.text = string.Empty;
        }

        private void OnDisable() => Clear();
    }
}
