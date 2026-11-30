using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NightShiftJanitor.Localization;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;

namespace NightShiftJanitor.UI
{
    /// <summary>Short player thoughts shown above the hotbar without blocking controls.</summary>
    public sealed class PlayerDialogueUI : MonoBehaviour
    {
        private static PlayerDialogueUI _gameplayDialogue;
        private CanvasGroup _group;
        private TextMeshProUGUI _text;
        private Image _blackout;
        private Coroutine _sequence;
        private string _currentLine = string.Empty;
        private Transform[] _lookTargets;
        private Vector3[] _lookPoints;
        private bool[] _usesLookPoints;
        private IInteractable _secondLineInteractable;
        private System.Action _onSecondFocusComplete;
        private System.Action _onComplete;

        public bool IsPlaying => _sequence != null;

        private void LateUpdate()
        {
            if (_text == null) return;
            _text.text = _currentLine switch
            {
                "gì thế nhỉ" => GameLocalization.Pair(_currentLine, "What was that?"),
                "mình cần bật đèn..." => GameLocalization.Pair(_currentLine, "I need to turn on the lights..."),
                _ => GameLocalization.Text(_currentLine)
            };
        }

        public static PlayerDialogueUI Show(params string[] lines)
            => ShowSequence(null, lines);

        public static PlayerDialogueUI ShowForSeconds(float seconds, params string[] lines)
            => ShowSequence(null, null, null, lines, lineSeconds: seconds);

        public static PlayerDialogueUI ShowBlackout(float seconds, float fadeSeconds, System.Action onCovered, string line)
            => ShowSequence(null, null, null, new[] { line }, lineSeconds: seconds, blackout: true,
                blackoutFadeSeconds: fadeSeconds, onBlackoutCovered: onCovered);

        public static PlayerDialogueUI ShowWithCameraTargets(Transform first, Transform second, params string[] lines)
            => ShowSequence(new[] { first, second }, null, null, lines);

        public static PlayerDialogueUI ShowWithCameraTargets(Transform first, Vector3 secondPoint, params string[] lines)
            => ShowSequence(new[] { first, (Transform)null }, new[] { Vector3.zero, secondPoint }, new[] { false, true }, lines);

        public static PlayerDialogueUI ShowWithCameraTargets(
            Vector3 firstPoint,
            Vector3 secondPoint,
            IInteractable secondLineInteractable,
            System.Action onSecondFocusComplete,
            System.Action onComplete,
            params string[] lines)
            => ShowSequence(
                new Transform[2],
                new[] { firstPoint, secondPoint },
                new[] { true, true },
                lines,
                secondLineInteractable,
                onSecondFocusComplete: onSecondFocusComplete,
                onComplete: onComplete);

        private static PlayerDialogueUI ShowSequence(Transform[] targets, string[] lines)
            => ShowSequence(targets, null, null, lines);

        private static PlayerDialogueUI ShowSequence(
            Transform[] targets,
            Vector3[] points,
            bool[] usesPoints,
            string[] lines,
            IInteractable secondLineInteractable = null,
            float lineSeconds = 2f,
            bool blackout = false,
            System.Action onSecondFocusComplete = null,
            System.Action onComplete = null,
            float blackoutFadeSeconds = 0f,
            System.Action onBlackoutCovered = null)
        {
            if (_gameplayDialogue == null) _gameplayDialogue = CreateOverlay("Player Dialogue", 50);
            var dialogue = _gameplayDialogue;
            dialogue.Clear();
            if (blackout) dialogue.SetBlackout(true);
            dialogue._lookTargets = targets;
            dialogue._lookPoints = points;
            dialogue._usesLookPoints = usesPoints;
            dialogue._secondLineInteractable = secondLineInteractable;
            dialogue._onSecondFocusComplete = onSecondFocusComplete;
            dialogue._onComplete = onComplete;
            dialogue._sequence = dialogue.StartCoroutine(dialogue.Play(lines, lineSeconds, blackoutFadeSeconds,
                onBlackoutCovered));
            return dialogue;
        }

        private static PlayerDialogueUI CreateOverlay(string name, int sortingOrder)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            return root.AddComponent<PlayerDialogueUI>();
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
            image.color = new Color(0.055f, 0.05f, 0.045f, 0.32f);
            image.sprite = Resources.Load<Sprite>("UI/Worn Glass");
            if (image.sprite != null) image.color = Color.white;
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
            _text.fontSize = 36;
            _text.color = Color.white;
            _text.alignment = TextAlignmentOptions.Center;
            _text.raycastTarget = false;
        }

        private IEnumerator Play(string[] lines, float lineSeconds, float blackoutFadeSeconds,
            System.Action onBlackoutCovered)
        {
            if (blackoutFadeSeconds > 0f)
            {
                _blackout.color = Color.clear;
                yield return FadeBlackout(0f, 1f, blackoutFadeSeconds, fadeText: false);
                onBlackoutCovered?.Invoke();
            }
            for (int i = 0; i < lines.Length; i++)
            {
                if (i == 1 && _secondLineInteractable != null)
                    FindAnyObjectByType<PlayerInteraction>()?.SetTemporaryTarget(_secondLineInteractable);

                if (_lookTargets != null && i < _lookTargets.Length)
                {
                    if (_usesLookPoints != null && i < _usesLookPoints.Length && _usesLookPoints[i])
                    {
                        var look = PlayerLook.Instance;
                        var onFocusComplete = i == 1 ? _onSecondFocusComplete : null;
                        if (look != null)
                            look.FocusOn(_lookPoints[i], 0.55f, interruptible: false, onComplete: onFocusComplete);
                        else
                            onFocusComplete?.Invoke();
                    }
                    else
                        PlayerLook.Instance?.FocusOn(_lookTargets[i], 0.45f);
                }
                string line = lines[i];
                _currentLine = line;
                LateUpdate();
                _group.alpha = 1;
                yield return new WaitForSeconds(lineSeconds);
            }
            if (blackoutFadeSeconds > 0f)
                yield return FadeBlackout(1f, 0f, blackoutFadeSeconds, fadeText: true);
            _sequence = null;
            Clear();
        }

        private IEnumerator FadeBlackout(float start, float end, float seconds, bool fadeText)
        {
            float elapsed = 0f;
            while (elapsed < seconds)
            {
                float alpha = Mathf.SmoothStep(start, end, elapsed / seconds);
                _blackout.color = new Color(0f, 0f, 0f, alpha);
                if (fadeText) _group.alpha = alpha;
                yield return null;
                elapsed += Time.deltaTime;
            }

            _blackout.color = new Color(0f, 0f, 0f, end);
            if (fadeText) _group.alpha = end;
        }

        public void Clear()
        {
            if (_sequence != null) StopCoroutine(_sequence);
            _sequence = null;
            _currentLine = string.Empty;
            _lookTargets = null;
            _lookPoints = null;
            _usesLookPoints = null;
            if (_secondLineInteractable != null)
                FindAnyObjectByType<PlayerInteraction>()?.ClearTemporaryTarget(_secondLineInteractable);
            _secondLineInteractable = null;
            SetBlackout(false);
            if (_group != null) _group.alpha = 0;
            if (_text != null) _text.text = string.Empty;
            _onSecondFocusComplete = null;
            var onComplete = _onComplete;
            _onComplete = null;
            onComplete?.Invoke();
        }

        private void SetBlackout(bool visible)
        {
            if (_blackout == null)
            {
                if (!visible) return;
                var background = new GameObject("Dialogue Blackout", typeof(RectTransform), typeof(Image));
                _blackout = background.GetComponent<Image>();
                _blackout.color = Color.black;
                _blackout.raycastTarget = false;
                var rect = _blackout.rectTransform;
                rect.SetParent(transform, false);
                rect.SetAsFirstSibling();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }

            _blackout.gameObject.SetActive(visible);
            _blackout.color = Color.black;
            var frame = (RectTransform)_group.transform;
            frame.anchorMin = frame.anchorMax = new Vector2(0.5f, visible ? 0.5f : 0f);
            frame.anchoredPosition = visible ? Vector2.zero : new Vector2(0, 220);
            frame.sizeDelta = visible ? new Vector2(1440, 230) : new Vector2(860, 104);
            _text.fontSize = visible ? 52f : 36f;
            frame.GetComponent<Image>().enabled = !visible;
        }

        private void OnDisable() => Clear();
    }
}
