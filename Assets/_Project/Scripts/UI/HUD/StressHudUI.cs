using TMPro;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    public sealed class StressHudUI : MonoBehaviour
    {
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private TMP_Text stressText;
        [SerializeField] private RectTransform brainRoot;
        [SerializeField] private Image brainFill;
        [SerializeField] private Color lowStressColor = Color.white;
        [SerializeField] private Color highStressColor = new Color(1f, 0.15f, 0.15f);

        [SerializeField, Range(0f, 0.99f)] private float shakeStart = 0.3f;
        [SerializeField, Min(0f)] private float maxShake = 2f;
        [SerializeField, Min(0f)] private float shakeSpeed = 18f;

        private Vector2 _restPosition;
        private float _stress;
        private float _shakeTime;
        private Vector2 _shakeOffset;
        private readonly System.Random _shakeRandom = new System.Random();

        private void Awake()
        {

            // Support the existing hand-authored HUD before Inspector wiring is saved.
            if (brainRoot == null)
                brainRoot = transform.Find("BrainRoot") as RectTransform;

            if (brainRoot != null)
            {
                if (brainFill == null)
                    brainFill = brainRoot.Find("BrainFill")?.GetComponent<Image>();

                Transform background = brainRoot.Find("BrainBackground");
                if (background != null)
                    background.SetAsFirstSibling();
            }

            if (brainRoot != null && stressText != null && brainFill != null)
            {
                RectTransform label = stressText.rectTransform;
                label.SetParent(brainFill.transform, false);
                label.anchorMin = Vector2.zero;
                label.anchorMax = Vector2.one;
                label.offsetMin = label.offsetMax = Vector2.zero;
                stressText.alignment = TextAlignmentOptions.Center;
                stressText.margin = Vector4.zero;
                stressText.enableAutoSizing = false;
                stressText.fontSize = 44;
                stressText.raycastTarget = false;
                _restPosition = brainRoot.anchoredPosition;
            }

            if (stressText != null)
            {
                stressText.outlineColor = Color.black;
                stressText.outlineWidth = .27f;
                stressText.fontStyle |= FontStyles.Bold;
            }

            if (brainFill != null)
            {
                brainFill.type = Image.Type.Filled;
                brainFill.fillMethod = Image.FillMethod.Vertical;
                brainFill.fillOrigin = (int)Image.OriginVertical.Bottom;
                brainFill.raycastTarget = false;
            }
        }

        private void OnEnable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged += OnStressChanged;
            }

            _shakeTime = 0f;
            _shakeOffset = Vector2.zero;
            Refresh();
        }

        private void Start()
        {
            Refresh();
        }

        private void OnDisable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged -= OnStressChanged;
            }

            if (brainRoot != null)
                brainRoot.anchoredPosition = _restPosition;
        }

        private void OnStressChanged(StressChange change)
        {
            Refresh();
        }

        private void Refresh()
        {
            _stress = stressSystem != null && stressSystem.IsReady
            ? Mathf.Clamp01(stressSystem.NormalizedStress)
            : 0f;

            if (brainFill != null)
                brainFill.fillAmount = _stress;

            if (stressText != null)
            {
                stressText.SetText("{0}%", Mathf.RoundToInt(_stress * 100f));
                stressText.color = Color.Lerp(lowStressColor, highStressColor, _stress);
            }
        }

        private void Update()
        {
            if (stressText == null || brainRoot == null)
                return;

            if (Time.timeScale <= 0f)
            {
                brainRoot.anchoredPosition = _restPosition;
                return;
            }

            float intensity = Mathf.InverseLerp(shakeStart, 1f, _stress);
            _shakeTime += Time.deltaTime * shakeSpeed;
            if (_shakeTime >= 1f)
            {
                _shakeTime %= 1f;
                _shakeOffset = new Vector2(
                    (float)(_shakeRandom.NextDouble() * 2.0 - 1.0),
                    (float)(_shakeRandom.NextDouble() * 2.0 - 1.0));
            }

            brainRoot.anchoredPosition = _restPosition + _shakeOffset * (maxShake * intensity);
        }
    }
}
