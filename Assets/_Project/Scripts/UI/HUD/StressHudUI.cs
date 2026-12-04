using TMPro;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Stress HUD: a hand-drawn brain that fills with blood from the bottom, cracks and drips as stress rises,
    /// and turns blood-red when the player panics. The percentage stays beside it, always readable.
    /// Layers are built at runtime from the sprites in Resources/UI/HUD.
    /// </summary>
    public sealed class StressHudUI : MonoBehaviour
    {
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private TMP_Text stressText;
        [SerializeField] private RectTransform brainRoot;
        [Tooltip("Legacy cartoon brain fill; hidden by the blood brain.")]
        [SerializeField] private Image brainFill;
        [SerializeField] private Color lowStressColor = new Color32(242, 242, 238, 255);
        [SerializeField] private Color highStressColor = new Color32(224, 71, 58, 255);

        [SerializeField, Range(0f, 0.99f)] private float shakeStart = 0.4f;
        [SerializeField, Min(0f)] private float maxShake = 2f;
        [SerializeField, Min(0f)] private float shakeSpeed = 18f;

        [Header("Blood brain")]
        [SerializeField, Min(40f)] private float brainWidth = 111f;
        [SerializeField, Range(0f, 1f)] private float firstCrackAt = 0.4f;
        [SerializeField, Range(0f, 1f)] private float panicAt = 0.75f;
        [SerializeField, Min(0.1f)] private float bloodRiseSpeed = 1.2f;

        // Sprite space of brain_mask.png (256 x 263): column x, bottom edge of the lobe there, drip sprite, stress threshold.
        private static readonly (float x, float edge, int sprite, float at)[] DripLayout =
        {
            (82f, 262f, 3, 0.12f), (178f, 260f, 1, 0.40f), (205f, 246f, 3, 0.50f),
            (118f, 255f, 3, 0.75f), (160f, 261f, 2, 0.75f), (55f, 248f, 1, 0.85f), (196f, 248f, 0, 0.85f),
        };
        private const float MaskWidth = 256f, MaskHeight = 263f, LiquidHeight = 303f, LiquidSurface = 10f;

        private RectTransform _blood;
        private Image _lines, _crackA, _crackB;
        private Image[] _drips;
        private float _brainHeight, _shownLevel;

        private Vector2 _restPosition;
        private Vector2 _textRestPosition;
        private float _stress;
        private float _shakeTime;
        private Vector2 _shakeOffset;
        private readonly System.Random _shakeRandom = new System.Random();

        private void Awake()
        {
            if (brainRoot == null) brainRoot = transform.Find("BrainRoot") as RectTransform;
            if (brainRoot == null) return;
            if (brainFill == null) brainFill = brainRoot.Find("BrainFill")?.GetComponent<Image>();
            ApplyHorrorLayout();
        }

        /// <summary>
        /// Builds (or refreshes) the blood-brain layers. Safe to call repeatedly: existing layers are reused,
        /// so the Editor can bake it into the scene and Awake simply re-applies it.
        /// </summary>
        public void ApplyHorrorLayout()
        {
            if (brainRoot == null) brainRoot = transform.Find("BrainRoot") as RectTransform;
            if (brainRoot == null) return;

            // Old cartoon layers stay in the scene (for references) but are no longer drawn.
            foreach (string legacyName in new[] { "BrainBackground", "BrainFill" })
                if (brainRoot.Find(legacyName)?.GetComponent<Image>() is Image legacy) legacy.enabled = false;

            var root = (RectTransform)transform;
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = Vector2.zero;
            root.anchoredPosition = new Vector2(39f, 33f);
            root.sizeDelta = new Vector2(300f, 120f);

            _brainHeight = brainWidth * MaskHeight / MaskWidth;
            brainRoot.anchorMin = brainRoot.anchorMax = Vector2.zero;
            brainRoot.pivot = new Vector2(0.5f, 0f);
            brainRoot.anchoredPosition = new Vector2(brainWidth * 0.5f, 0f);
            brainRoot.sizeDelta = new Vector2(brainWidth, _brainHeight);
            brainRoot.localScale = Vector3.one;
            _restPosition = brainRoot.anchoredPosition;

            float k = brainWidth / MaskWidth;
            int order = 0;
            _drips = new Image[DripLayout.Length];
            for (int i = 0; i < DripLayout.Length; i++)
            {
                var (x, edge, sprite, _) = DripLayout[i];
                Image drip = Layer("Drip" + i, brainRoot, "blood_drip_" + sprite, false, ref order);
                Vector2 size = drip.sprite != null ? drip.sprite.rect.size * k : new Vector2(8f, 16f);
                drip.rectTransform.anchorMin = drip.rectTransform.anchorMax = Vector2.zero;
                drip.rectTransform.pivot = new Vector2(0.5f, 1f);
                drip.rectTransform.sizeDelta = size;
                drip.rectTransform.anchoredPosition = new Vector2(x * k, (MaskHeight - edge + 12f) * k);
                drip.type = Image.Type.Filled;
                drip.fillMethod = Image.FillMethod.Vertical;
                drip.fillOrigin = (int)Image.OriginVertical.Top;
                drip.fillAmount = 0f;
                _drips[i] = drip;
            }

            Image mask = Layer("BloodMask", brainRoot, "brain_mask", true, ref order);
            mask.color = new Color32(10, 10, 12, 150);
            if (!mask.TryGetComponent(out Mask clip)) clip = mask.gameObject.AddComponent<Mask>();
            clip.showMaskGraphic = true;

            int inner = 0;
            Image blood = Layer("Blood", mask.transform, "blood_liquid", false, ref inner);
            _blood = blood.rectTransform;
            _blood.anchorMin = new Vector2(0f, 0f);
            _blood.anchorMax = new Vector2(1f, 0f);
            _blood.pivot = new Vector2(0.5f, 1f);
            _blood.sizeDelta = new Vector2(0f, brainWidth * LiquidHeight / MaskWidth);
            _blood.anchoredPosition = new Vector2(0f, _shownLevel * _brainHeight + LiquidSurface * k);

            _crackA = Layer("CracksA", brainRoot, "brain_cracks_1", true, ref order);
            _crackB = Layer("CracksB", brainRoot, "brain_cracks_2", true, ref order);
            _lines = Layer("Lines", brainRoot, "brain_lines_rough", true, ref order);
            _lines.color = HudStyle.Text;
            SetAlpha(_crackA, 0f);
            SetAlpha(_crackB, 0f);

            if (stressText != null)
            {
                RectTransform label = stressText.rectTransform;
                label.SetParent(transform, false);
                label.anchorMin = label.anchorMax = Vector2.zero;
                label.pivot = Vector2.zero;
                label.anchoredPosition = new Vector2(brainWidth + 18f, 6f);
                label.sizeDelta = new Vector2(150f, 48f);
                stressText.alignment = TextAlignmentOptions.BottomLeft;
                stressText.margin = Vector4.zero;
                stressText.enableAutoSizing = false;
                stressText.fontSize = 36f;
                stressText.fontStyle = FontStyles.Normal;
                stressText.raycastTarget = false;
                stressText.color = lowStressColor;
                if (!Application.isPlaying) stressText.text = "0%";
                HudStyle.Outline(stressText);
                _textRestPosition = label.anchoredPosition;
            }
        }

        private static Image Layer(string name, Transform parent, string sprite, bool stretch, ref int siblingIndex)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name, typeof(RectTransform), typeof(Image));
            if (existing == null) go.transform.SetParent(parent, false);
            go.transform.SetSiblingIndex(Mathf.Min(siblingIndex++, parent.childCount - 1));
            var image = go.GetComponent<Image>();
            image.enabled = true;
            image.sprite = HudStyle.Sprite(sprite);
            image.raycastTarget = false;
            if (stretch)
            {
                var rect = image.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            return image;
        }

        private void OnEnable()
        {
            if (stressSystem != null) stressSystem.StressChanged += OnStressChanged;
            _shakeTime = 0f;
            _shakeOffset = Vector2.zero;
            Refresh();
            _shownLevel = _stress;
        }

        private void Start()
        {
            Refresh();
            _shownLevel = _stress;
        }

        private void OnDisable()
        {
            if (stressSystem != null) stressSystem.StressChanged -= OnStressChanged;
            if (brainRoot != null)
            {
                brainRoot.anchoredPosition = _restPosition;
                brainRoot.localScale = Vector3.one;
            }
            if (stressText != null) stressText.rectTransform.anchoredPosition = _textRestPosition;
        }

        private void OnStressChanged(StressChange change) => Refresh();

        private void Refresh()
        {
            _stress = stressSystem != null && stressSystem.IsReady ? Mathf.Clamp01(stressSystem.NormalizedStress) : 0f;
            if (stressText != null)
            {
                stressText.SetText("{0}%", Mathf.RoundToInt(_stress * 100f));
                stressText.color = _stress >= panicAt ? highStressColor : lowStressColor;
            }
        }

        private void Update()
        {
            if (brainRoot == null || _blood == null) return;
            float dt = Time.unscaledDeltaTime;

            _shownLevel = Mathf.MoveTowards(_shownLevel, _stress, bloodRiseSpeed * dt);
            _blood.anchoredPosition = new Vector2(0f, _shownLevel * _brainHeight + LiquidSurface * brainWidth / MaskWidth);

            float panic = Mathf.InverseLerp(panicAt - 0.05f, panicAt + 0.05f, _stress);
            _lines.color = Color.Lerp(HudStyle.Text, HudStyle.BloodLine, panic);
            SetAlpha(_crackA, Mathf.InverseLerp(firstCrackAt, firstCrackAt + 0.08f, _stress) * (1f - panic));
            SetAlpha(_crackB, panic);
            for (int i = 0; i < _drips.Length; i++)
            {
                float target = _stress >= DripLayout[i].at ? 1f : 0f;
                // Blood runs down slowly and dries back up a little faster.
                _drips[i].fillAmount = Mathf.MoveTowards(_drips[i].fillAmount, target, dt * (target > 0f ? 0.6f : 1.2f));
            }

            if (Time.timeScale <= 0f)
            {
                brainRoot.anchoredPosition = _restPosition;
                brainRoot.localScale = Vector3.one;
                if (stressText != null) stressText.rectTransform.anchoredPosition = _textRestPosition;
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
            Vector2 shake = _shakeOffset * (maxShake * intensity);
            brainRoot.anchoredPosition = _restPosition + shake;
            // The percentage trembles with the brain.
            if (stressText != null) stressText.rectTransform.anchoredPosition = _textRestPosition + shake;

            // Panic: the brain throbs with a double heartbeat.
            float beat = Mathf.Repeat(Time.time * Mathf.Lerp(1.1f, 2.2f, _stress), 1f);
            float pulse = Mathf.Exp(-beat * 18f) + 0.6f * Mathf.Exp(-Mathf.Abs(beat - 0.22f) * 18f);
            brainRoot.localScale = Vector3.one * (1f + 0.05f * panic * pulse);
        }

        private static void SetAlpha(Image image, float alpha)
        {
            if (image == null) return;
            Color c = image.color;
            c.a = alpha;
            image.color = c;
        }
    }
}
