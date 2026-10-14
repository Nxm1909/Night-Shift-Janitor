using System;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>Presentation assets shared by the authored menu prefab and runtime-created menu content.</summary>
    public sealed class MenuScreenView : MonoBehaviour
    {
        [Serializable]
        public sealed class ButtonSprites
        {
            public Sprite normal;
            public Sprite hover;
            public Sprite pressed;
            public Sprite disabled;
        }

        [Header("Typography and background")]
        [SerializeField] private Font menuFont;
        [SerializeField] private RectTransform designRoot;
        [SerializeField] private MenuBackgroundPresenter backgroundPresenter;
        [SerializeField] private Sprite loadBackground;
        [SerializeField] private Sprite settingsBackground;
        [SerializeField] private Sprite pauseSurface;
        [SerializeField] private Sprite pauseFrame;
        [SerializeField] private Sprite dialogSurface;
        [SerializeField] private Sprite[] pauseTape = new Sprite[4];

        [Header("Button families")]
        [SerializeField] private ButtonSprites wideButton;
        [SerializeField] private ButtonSprites insetButton;
        [SerializeField] private ButtonSprites compactButton;
        [SerializeField] private Button wideButtonPrefab;
        [SerializeField] private Button insetButtonPrefab;
        [SerializeField] private Button compactButtonPrefab;
        [SerializeField] private Sprite wideFocusOutline;
        [SerializeField] private Sprite compactFocusOutline;

        [Header("Save cards")]
        [SerializeField] private SaveSlotCardView saveSlotTemplate;
        [SerializeField] private Sprite saveCardNormal;
        [SerializeField] private Sprite saveCardHover;
        [SerializeField] private Sprite saveCardSelected;
        [SerializeField] private Sprite saveCardDisabled;
        [SerializeField] private Sprite saveCardFolderTab;

        [Header("Settings controls")]
        [SerializeField] private Sprite sliderTrack;
        [SerializeField] private Sprite sliderFill;
        [SerializeField] private Sprite sliderHandleNormal;
        [SerializeField] private Sprite sliderHandleHover;
        [SerializeField] private Sprite sliderHandlePressed;
        [SerializeField] private Sprite sliderTick;
        [SerializeField] private Sprite valueField;
        [SerializeField] private Sprite dropdownNormal;
        [SerializeField] private Sprite dropdownHover;
        [SerializeField] private Sprite dropdownOpen;
        [SerializeField] private Sprite dropdownDisabled;
        [SerializeField] private Sprite dropdownArrowDown;
        [SerializeField] private Sprite dropdownArrowUp;
        [SerializeField] private Sprite dropdownList;
        [SerializeField] private Sprite dropdownItemHover;
        [SerializeField] private Sprite dropdownItemSelected;
        [SerializeField] private Sprite scrollbarTrack;
        [SerializeField] private Sprite scrollbarThumb;

        public Font MenuFont => menuFont;
        public RectTransform DesignRoot => designRoot;
        public MenuBackgroundPresenter BackgroundPresenter => backgroundPresenter;
        public Sprite LoadBackground => loadBackground;
        public Sprite SettingsBackground => settingsBackground;
        public Sprite PauseSurface => pauseSurface;
        public Sprite PauseFrame => pauseFrame;
        public Sprite DialogSurface => dialogSurface;
        public Sprite[] PauseTape => pauseTape;
        public ButtonSprites WideButton => wideButton;
        public ButtonSprites InsetButton => insetButton;
        public ButtonSprites CompactButton => compactButton;
        public Button WideButtonPrefab => wideButtonPrefab;
        public Button InsetButtonPrefab => insetButtonPrefab;
        public Button CompactButtonPrefab => compactButtonPrefab;
        public Sprite WideFocusOutline => wideFocusOutline;
        public Sprite CompactFocusOutline => compactFocusOutline;
        public SaveSlotCardView SaveSlotTemplate => saveSlotTemplate;
        public Sprite SaveCardNormal => saveCardNormal;
        public Sprite SaveCardHover => saveCardHover;
        public Sprite SaveCardSelected => saveCardSelected;
        public Sprite SaveCardDisabled => saveCardDisabled;
        public Sprite SaveCardFolderTab => saveCardFolderTab;
        public Sprite SliderTrack => sliderTrack;
        public Sprite SliderFill => sliderFill;
        public Sprite SliderHandleNormal => sliderHandleNormal;
        public Sprite SliderHandleHover => sliderHandleHover;
        public Sprite SliderHandlePressed => sliderHandlePressed;
        public Sprite SliderTick => sliderTick;
        public Sprite ValueField => valueField;
        public Sprite DropdownNormal => dropdownNormal;
        public Sprite DropdownHover => dropdownHover;
        public Sprite DropdownOpen => dropdownOpen;
        public Sprite DropdownDisabled => dropdownDisabled;
        public Sprite DropdownArrowDown => dropdownArrowDown;
        public Sprite DropdownArrowUp => dropdownArrowUp;
        public Sprite DropdownList => dropdownList;
        public Sprite DropdownItemHover => dropdownItemHover;
        public Sprite DropdownItemSelected => dropdownItemSelected;
        public Sprite ScrollbarTrack => scrollbarTrack;
        public Sprite ScrollbarThumb => scrollbarThumb;

        private RectTransform _rootRect;
        private Dropdown[] _dropdowns;
        private Image[] _dropdownArrows;

        private void Awake()
        {
            _rootRect = transform as RectTransform;
            _dropdowns = GetComponentsInChildren<Dropdown>(true);
            _dropdownArrows = new Image[_dropdowns.Length];
            for (int i = 0; i < _dropdowns.Length; i++)
            {
                Transform arrow = _dropdowns[i].transform.Find("Arrow");
                _dropdownArrows[i] = arrow != null ? arrow.GetComponent<Image>() : null;
            }
        }

        private void OnEnable()
        {
            Canvas.willRenderCanvases += FitDesignRoot;
            FitDesignRoot();
        }

        private void OnDisable()
        {
            Canvas.willRenderCanvases -= FitDesignRoot;
        }

        private void FitDesignRoot()
        {
            if (designRoot == null) return;
            if (_rootRect == null) _rootRect = transform as RectTransform;
            if (_rootRect == null) return;

            Rect bounds = _rootRect.rect;
            if (bounds.width <= 0f || bounds.height <= 0f) return;
            float scale = Mathf.Min(bounds.width / 1920f, bounds.height / 1080f);
            designRoot.anchorMin = designRoot.anchorMax = new Vector2(.5f, .5f);
            designRoot.pivot = new Vector2(.5f, .5f);
            designRoot.sizeDelta = new Vector2(1920f, 1080f);
            designRoot.anchoredPosition = Vector2.zero;
            designRoot.localScale = Vector3.one * scale;
        }

        private void LateUpdate()
        {
            if (_dropdowns == null) return;
            for (int i = 0; i < _dropdowns.Length; i++)
            {
                if (_dropdownArrows[i] == null) continue;
                Transform list = _dropdowns[i].transform.Find("Dropdown List");
                bool open = list != null && list.gameObject.activeInHierarchy;
                Sprite arrow = open ? dropdownArrowUp : dropdownArrowDown;
                if (arrow != null && _dropdownArrows[i].sprite != arrow) _dropdownArrows[i].sprite = arrow;
            }
        }

        public Transform FindTransform(string path)
        {
            Transform found = transform.Find(path);
            if (found == null && designRoot != null) found = designRoot.Find(path);
            if (found != null || path.IndexOf('/') >= 0) return found;
            Transform[] descendants = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < descendants.Length; i++)
                if (descendants[i].name == path) return descendants[i];
            return null;
        }

        public T Find<T>(string path) where T : Component
        {
            Transform found = FindTransform(path);
            return found != null ? found.GetComponent<T>() : null;
        }
    }
}
