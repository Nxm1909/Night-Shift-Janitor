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

        private void Awake()
        {
            // Support the existing hand-authored HUD before Inspector wiring is saved.
            if (brainRoot == null)
                brainRoot = transform.Find("BrainRoot") as RectTransform;

            if (brainRoot != null)
            {
                _restPosition = brainRoot.anchoredPosition;
                if (brainFill == null)
                    brainFill = brainRoot.Find("BrainFill")?.GetComponent<Image>();

                Transform background = brainRoot.Find("BrainBackground");
                if (background != null)
                    background.SetAsFirstSibling();
            }

            if (brainFill != null)
            {
                brainFill.type = Image.Type.Filled;
                brainFill.fillMethod = Image.FillMethod.Vertical;
                brainFill.fillOrigin = (int)Image.OriginVertical.Bottom;
                brainFill.raycastTarget = false;
            }

            if (brainRoot == null)
                Debug.LogWarning("Stress HUD: assign Brain Root to enable shaking.", this);
        }
        private void OnEnable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged += OnStressChanged;
            }

            _shakeTime = 0f;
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
            if (brainRoot == null)
                return;

            if (Time.timeScale <= 0f)
            {
                brainRoot.anchoredPosition = _restPosition;
                return;
            }

            float intensity = Mathf.InverseLerp(shakeStart, 1f, _stress);
            _shakeTime += Time.deltaTime * shakeSpeed;
            Vector2 offset = new Vector2(
                Mathf.Sin(_shakeTime), Mathf.Sin(_shakeTime * 1.37f));
            brainRoot.anchoredPosition = _restPosition + offset * (maxShake * intensity);
        }
    }
}
