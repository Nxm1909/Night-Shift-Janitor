using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace NightShiftJanitor.UI
{
    /// <summary>Builds the title, load, settings and pause screens for the single gameplay scene.</summary>
    public sealed partial class MenuScreenController : MonoBehaviour
    {
        private enum SettingsPage { None = -1, Controls, Audio, Display, Gameplay }
        private static readonly Color Background = new Color32(8, 13, 17, 255);
        private static readonly Color PanelColor = new Color32(10, 16, 20, 255);
        private static readonly Color ButtonColor = new Color32(19, 28, 33, 255);
        private static readonly Color Gold = Color.white;
        private static readonly Color PrimaryText = Color.white;
        private static readonly Color SecondaryText = Color.white;
        private static readonly Color ErrorText = new Color32(220, 111, 100, 255);

        private DayBootstrapper _bootstrapper;
        private MenuScreenView _menuViewPrefab;
        private MenuScreenView _view;
        private Font _menuFont;
        private Font _headingFont;
        private GameObject _canvasRoot;
        private RectTransform _designRoot;
        private GameObject _titleBackground;
        private GameObject _mainPanel;
        private GameObject _loadPanel;
        private GameObject _settingsPanel;
        private GameObject _pausePanel;
        private GameObject _pauseCard;
        private HorrorPauseView _horrorPause;
        private GameObject _gameOverPanel;
        private string _gameOverHint;
        private GameObject _dialog;
        private Text _status;
        private Text _availability;
        private string _selectedSaveId;
        private Button _loadButton;
        private Button _loadBackButton;
        private Button _settingsBackButton;
        private Button _mainNewGameButton;
        private Button _pauseResumeButton;
        private Button _saveButton;
        private GameObject _focusBeforeDialog;
        private Selectable _pointerHoverSelectable;
        private readonly Dictionary<Button, string> _loadCardIds = new Dictionary<Button, string>();
        private bool _settingsFromPause;
        private bool _settingsEditing;
        private float _committedSensitivity;
        private float _committedVolume;
        private int _committedLanguage;
        private Dropdown _resolutionDropdown;
        private Dropdown _languageDropdown;
        private Slider _sensitivitySlider;
        private InputField _sensitivityInput;
        private Slider _soundSlider;
        private SettingsPage _settingsPage = SettingsPage.None;
        private readonly Button[] _settingsTabs = new Button[4];
        private readonly GameObject[] _settingsPages = new GameObject[4];
        private readonly Image[] _settingsTabIndicators = new Image[4];
        private int _draftLanguage;
        private float _draftSensitivity;
        private float _draftVolume;
        private float _draftBrightness;
        private float _committedBrightness;
        // Gameplay switch (Gameplay page): the Snatcher.
        private bool _draftSnatcher = true;
        private bool _committedSnatcher = true;
        private Button _snatcherToggle;
        private Text _snatcherLabel;
        private Slider _brightnessSlider;
        private readonly List<Canvas> _settingsHiddenHUD = new();
        private readonly List<bool> _settingsHUDStates = new();
        private int _draftResolution;
        private int _previousWidth;
        private int _previousHeight;
        private Coroutine _resolutionTimer;
        private bool _resolutionConfirmationPending;
        private readonly List<Resolution> _resolutions = new List<Resolution>();
        private AudioClip _menuAmbientClip;
        private AudioClip _buttonHoverClip;
        private AudioClip _buttonClickClip;
        private AudioSource _menuMusicSource;
        private AudioSource _menuButtonSource;

        public void ConfigureViewPrefab(MenuScreenView prefab) => _menuViewPrefab = prefab;

        public void ConfigureAudio(AudioClip ambient, AudioClip hover, AudioClip click,
            AudioSource musicSource, AudioSource buttonSource)
        {
            _menuAmbientClip = ambient;
            _buttonHoverClip = hover;
            _buttonClickClip = click;
            _menuMusicSource = musicSource;
            _menuButtonSource = buttonSource;

            if (_menuMusicSource != null)
            {
                _menuMusicSource.Stop();
                _menuMusicSource.clip = ambient;
                _menuMusicSource.playOnAwake = false;
                _menuMusicSource.loop = false;
                // Spatial blend is owned by the bootstrapper: the song plays from the elevator speaker.
                _menuMusicSource.ignoreListenerPause = true;
            }
            if (_menuButtonSource != null)
            {
                _menuButtonSource.playOnAwake = false;
                _menuButtonSource.spatialBlend = 0f;
                _menuButtonSource.ignoreListenerPause = true;
            }
        }

        public void Initialize(DayBootstrapper bootstrapper)
        {
            NightShiftJanitor.Localization.GameLocalization.SetLanguage(PlayerPrefs.GetInt("NSJ.Settings.Language", 0));
            NightShiftJanitor.Localization.GameLocalization.Changed += RefreshLanguage;
            _bootstrapper = bootstrapper;
            AudioListener.volume = Mathf.Clamp01(PlayerPrefs.GetFloat("NSJ.Settings.Volume", 100f) / 100f);
            ApplySavedResolution();
            Build();
            if (PlayerInputs.Instance != null)
                PlayerInputs.Instance.OnCancelPressed += HandleCancel;
            ShowMain();
            if (!DayBootstrapper.StartGameplayOnNextLoad && _menuMusicSource != null && _menuAmbientClip != null)
            {
                bool started = _bootstrapper != null && _bootstrapper.StartMenuMusicTimeline();
                if (!started) _menuMusicSource.Play();
            }
        }

        public void SetGameplayVisible(bool visible)
        {
            if (visible)
            {
                if (_bootstrapper != null) _bootstrapper.StopMenuMusicTimeline();
                else if (_menuMusicSource != null) _menuMusicSource.Stop();
            }
            else if (_menuMusicSource != null && _menuAmbientClip != null)
            {
                bool started = _bootstrapper != null && _bootstrapper.StartMenuMusicTimeline();
                if (!started) _menuMusicSource.Play();
            }
            _view?.BackgroundPresenter?.SetMenuVisible(false);
            _bootstrapper?.SetMenuAtmosphereVisible(false);
            if (_titleBackground != null) _titleBackground.SetActive(!visible);
            if (_mainPanel != null) _mainPanel.SetActive(false);
            if (_loadPanel != null) _loadPanel.SetActive(false);
            if (_settingsPanel != null) _settingsPanel.SetActive(false);
            if (_pausePanel != null) _pausePanel.SetActive(false);
            if (_gameOverPanel != null) _gameOverPanel.SetActive(false);
            if (_status != null) _status.gameObject.SetActive(!visible);
        }

        private void OnDestroy()
        {
            HideHUDForSettings(false);
            NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshLanguage;
            _bootstrapper?.StopMenuMusicTimeline();
            if (_menuMusicSource != null) _menuMusicSource.Stop();
            if (PlayerInputs.Instance != null)
                PlayerInputs.Instance.OnCancelPressed -= HandleCancel;
            if (_resolutionTimer != null)
                StopCoroutine(_resolutionTimer);
            if (_resolutionConfirmationPending)
                RevertResolution();
        }

        private int Language => NightShiftJanitor.Localization.GameLocalization.Language;
        private string L(string vietnamese, string english) => NightShiftJanitor.Localization.GameLocalization.Pair(vietnamese, english);

        private void RefreshLanguage()
        {
            // Never reopen the title screen when changing language during gameplay.
            if (_canvasRoot == null) return;
            bool load = _loadPanel != null && _loadPanel.activeSelf;
            bool gameOver = _gameOverPanel != null && _gameOverPanel.activeSelf;
            bool visible = load || gameOver || (_mainPanel != null && _mainPanel.activeSelf) ||
                (_pausePanel != null && _pausePanel.activeSelf) || (_settingsPanel != null && _settingsPanel.activeSelf);
            if (!visible) { BuildHiddenLanguage(); return; }
            RebuildKeepingMode();
            if (load) OpenLoad();
            if (gameOver) ShowGameOver(_gameOverHint);
        }

        private void BuildHiddenLanguage()
        {
            _canvasRoot.SetActive(false);
            Destroy(_canvasRoot);
            _gameOverPanel = null;
            Build();
            SetGameplayVisible(true);
        }

        private void Build()
        {
            FinishSettingsTransition();
            if (_menuViewPrefab == null)
            {
                const string message = "MenuScreenController needs a MenuScreenView prefab. Assign it on DayBootstrapper.";
                Debug.LogError("[MenuScreenController] " + message, this);
                throw new InvalidOperationException(message);
            }

            _view = Instantiate(_menuViewPrefab, transform, false);
            _view.BackgroundPresenter?.SetLiveBackground(_bootstrapper != null && _bootstrapper.HasLiveMenuCamera);
            _canvasRoot = _view.gameObject;
            _menuFont = _view.MenuFont;
            Text logo = _view.Find<Text>("Logo");
            _headingFont = logo != null ? logo.font : _menuFont;
            foreach (var label in _view.GetComponentsInChildren<Text>(true))
            {
                if (label != logo) StyleMenuLabel(label);
            }
            if (logo != null)
            {
                logo.fontSize = 103;
                logo.fontStyle = FontStyle.Bold;
                logo.lineSpacing = 0.91f;
                logo.horizontalOverflow = HorizontalWrapMode.Overflow;
                logo.color = Color.white;
                if (logo.TryGetComponent<Outline>(out var outline)) outline.enabled = false;
                logo.gameObject.AddComponent<MenuTitleLettering>();
            }
            _pointerHoverSelectable = null;
            _designRoot = _view.DesignRoot;
            _titleBackground = FindObject("BackgroundRoot");
            _mainPanel = FindObject("MainPanel");
            _loadPanel = FindObject("LoadGamePanel");
            _settingsPanel = FindObject("SettingsPanel");
            _settingsPages[0] = FindObject("SettingsPanel/ControlsPage");
            _settingsPages[1] = FindObject("SettingsPanel/AudioPage");
            _settingsPages[2] = FindObject("SettingsPanel/DisplayPage");
            _settingsTabs[0] = FindButton("SettingsTabControls");
            _settingsTabs[1] = FindButton("SettingsTabAudio");
            _settingsTabs[2] = FindButton("SettingsTabDisplay");
            for (int i = 0; i < _settingsTabs.Length; i++)
                if (_settingsTabs[i] != null)
                    _settingsTabIndicators[i] = _settingsTabs[i].transform.Find("ActiveRule")?.GetComponent<Image>();
            _pausePanel = FindObject("PauseMenu");
            _pauseCard = FindObject("PausePanel");
            _gameOverPanel = FindObject("GameOverMenu");
            _status = _view.Find<Text>("Status");
            _availability = _view.Find<Text>("PauseMenu/PausePanel/SaveAvailability");
            _mainNewGameButton = FindButton("MainNewGame");
            _loadButton = FindButton("LoadSelected");
            _loadBackButton = FindButton("LoadBack");
            _settingsBackButton = FindButton("SettingsBack");
            _pauseResumeButton = FindButton("PauseResume");
            _saveButton = FindButton("PauseSave");
            _resolutionDropdown = FindDropdown("ResolutionDropdown");
            _languageDropdown = FindDropdown("LanguageDropdown");
            _sensitivitySlider = FindSlider("SensitivitySlider");
            _sensitivityInput = _view.Find<InputField>("SettingsPanel/ControlsPage/SensitivityValue");
            _soundSlider = FindSlider("VolumeSlider");
            _brightnessSlider = FindSlider("BrightnessSlider");

            if (_titleBackground == null || _designRoot == null || _mainPanel == null || _loadPanel == null || _settingsPanel == null ||
                _pausePanel == null || _pauseCard == null || _gameOverPanel == null || _status == null ||
                _mainNewGameButton == null || _loadButton == null || _loadBackButton == null ||
                _settingsBackButton == null || _pauseResumeButton == null || _saveButton == null ||
                _settingsTabs[0] == null || _settingsTabs[1] == null || _settingsTabs[2] == null ||
                _settingsPages[0] == null || _settingsPages[1] == null || _settingsPages[2] == null ||
                _resolutionDropdown == null || _languageDropdown == null || _sensitivitySlider == null ||
                _sensitivityInput == null || _soundSlider == null)
                throw new InvalidOperationException("MenuScreenView prefab is missing a required named control.");

            BindStaticButtons();
            BindSettingsControls();
            EnsureGameplayToggles();
            LayoutSettings();
            LayoutMainMenuButtons();
            RefreshLocalizedTexts();
            _horrorPause = new HorrorPauseView(_pausePanel, _pauseCard, _availability,
                _pauseResumeButton, FindButton("PauseSettings"), _saveButton, FindButton("PauseReturn"));
            _horrorPause.Apply();
            StyleHorrorLoadPanel();
            foreach (var button in _mainPanel.GetComponentsInChildren<Button>(true))
                HorrorMenuCursor.Attach(button, 40f);
            SelectSettingsPage(_settingsPage);
            _view.BackgroundPresenter?.SetMenuVisible(false);
        }

#if UNITY_EDITOR
        public GameObject BuildLayoutForPrefabGeneration()
        {
            BuildLayout();
            return _canvasRoot;
        }
#endif

        private GameObject FindObject(string name)
        {
            Transform found = _view.FindTransform(name);
            return found != null ? found.gameObject : null;
        }

        private Button FindButton(string name)
        {
            Transform found = _view.FindTransform(name);
            return found != null ? found.GetComponent<Button>() : null;
        }

        private Slider FindSlider(string name)
        {
            Transform found = _view.FindTransform(name);
            return found != null ? found.GetComponent<Slider>() : null;
        }

        private Dropdown FindDropdown(string name)
        {
            Transform found = _view.FindTransform(name);
            return found != null ? found.GetComponent<Dropdown>() : null;
        }

        private void BindStaticButtons()
        {
            BindButton(FindButton("MainNewGame"), BeginNewGame);
            BindButton(FindButton("MainLoad"), OpenLoad);
            BindButton(FindButton("MainSettings"), () => OpenSettings(false));
            BindButton(FindButton("MainQuit"), ConfirmQuit);
            BindButton(_loadButton, LoadSelected);
            BindButton(_loadBackButton, ShowMain);
            BindButton(FindButton("SettingsDefaults"), ResetSettings);
            BindButton(FindButton("SettingsApply"), ApplySettings);
            BindButton(_settingsBackButton, CloseSettings);
            BindButton(FindButton("SettingsTabControls"), () => SelectSettingsPage(SettingsPage.Controls));
            BindButton(FindButton("SettingsTabAudio"), () => SelectSettingsPage(SettingsPage.Audio));
            BindButton(FindButton("SettingsTabDisplay"), () => SelectSettingsPage(SettingsPage.Display));
            BindButton(_pauseResumeButton, Resume);
            BindButton(FindButton("PauseSettings"), () => OpenSettings(true));
            BindButton(_saveButton, SaveAndQuit);
            BindButton(FindButton("PauseReturn"), ConfirmReturn);
            BindButton(FindButton("GameOverReturn"), () => _bootstrapper?.ReturnToMenu());
        }

        private void RefreshLocalizedTexts()
        {
            SetText("BackgroundRoot/Atmosphere", L("CA ĐÊM  •  KHU VỰC 04", "NIGHT SHIFT  •  SECTOR 04"));
            SetText("BackgroundRoot/Tagline", L("Một ca trực bình thường.\nCho đến khi nó không còn bình thường.", "A routine shift.\nUntil it isn't."));
            SetButtonLabel("MainNewGame", L("Trò chơi mới", "New Game"));
            SetButtonLabel("MainLoad", L("Tải trò chơi", "Load Game"));
            SetButtonLabel("MainSettings", L("Cài đặt", "Settings"));
            SetButtonLabel("MainQuit", L("Thoát trò chơi", "Quit Game"));
            MatchMainMenuLabelSizes();
            SetText("LoadGamePanel/Header", L("TẢI TRÒ CHƠI", "LOAD GAME"));
            SetButtonLabel("LoadSelected", L("Phát băng đã chọn", "Play Selected Tape"));
            SetButtonLabel("LoadBack", L("Quay lại", "Back"));
            SetText("SettingsPanel/Header", L("CÀI ĐẶT", "SETTINGS"));
            SetButtonLabel("SettingsTabControls", L("Điều khiển", "Controls"));
            SetButtonLabel("SettingsTabAudio", L("Âm thanh", "Audio"));
            SetButtonLabel("SettingsTabDisplay", L("Hiển thị", "Display"));
            SetText("SettingsPanel/ControlsPage/ControlsSection", L("CHUỘT", "MOUSE"));
            SetText("SettingsPanel/ControlsPage/SensitivityLabel", L("Độ nhạy", "Sensitivity"));
            SetText("SettingsPanel/ControlsPage/SensitivityRange", "0.01 – 10");
            SetText("SettingsPanel/AudioPage/AudioSection", L("BỘ TRỘN", "MIXER"));
            SetText("SettingsPanel/AudioPage/SoundLabel", L("Âm lượng tổng", "Master volume"));
            SetText("SettingsPanel/DisplayPage/DisplaySection", L("MÀN HÌNH", "SCREEN"));
            SetText("SettingsPanel/DisplayPage/ResolutionLabel", L("Độ phân giải", "Resolution"));
            SetText("SettingsPanel/DisplayPage/LanguageLabel", L("Ngôn ngữ", "Language"));
            SetText("SettingsPanel/DisplayPage/GraphicsLabel", L("Đồ họa  •  Mua với 200 đô", "Graphics  •  Buy for $200"));
            SetText("SettingsPanel/DisplayPage/BrightnessLabel", L("\u0110\u1ed9 s\u00e1ng", "Brightness"));
            SetText("SettingsPanel/AudioPage/AudioNote", L("MỨC ÂM LƯỢNG ĐƯỢC LƯU KHI ÁP DỤNG", "VOLUME IS SAVED WHEN APPLIED"));
            SetButtonLabel("SettingsDefaults", L("Mặc định", "Defaults"));
            SetButtonLabel("SettingsApply", L("Áp dụng", "Apply"));
            SetButtonLabel("SettingsBack", L("Quay lại", "Back"));
            SetText("PauseMenu/PausePanel/Header", L("TẠM DỪNG", "PAUSED"));
            SetButtonLabel("PauseResume", L("Tiếp tục", "Resume"));
            SetButtonLabel("PauseSettings", L("Cài đặt", "Settings"));
            SetButtonLabel("PauseSave", L("Lưu và về menu", "Save & Quit to Menu"));
            SetButtonLabel("PauseReturn", L("Về menu không lưu", "Quit Without Saving"));
            SetText("GameOverMenu/GameOverTitle", L("CA TRỰC KẾT THÚC", "SHIFT OVER"));
            SetText("GameOverMenu/GameOverMessage", string.Empty);
            SetButtonLabel("GameOverReturn", L("Trở về menu", "Return to Menu"));
            RefreshRetryButton();
            RefreshGameplayToggles();
        }

        // ── Gameplay switches (Settings > Controls) ─────────────────────────────

        /// <summary>Older MenuScreenView prefabs lack this row; add it under the mouse sensitivity row.</summary>
        private void EnsureGameplayToggles()
        {
            Transform page = _settingsPages[0] != null ? _settingsPages[0].transform : null;
            if (page == null) return;
            _snatcherToggle = page.Find("SnatcherToggle")?.GetComponent<Button>();
            _snatcherLabel = page.Find("SnatcherLabel")?.GetComponent<Text>();
            if (_snatcherToggle == null || _snatcherLabel == null)
            {
                // AddButton already wired the click sound; only the action is missing.
                BuildGameplayToggles(page);
                _snatcherToggle.onClick.AddListener(ToggleSnatcher);
            }
            else
            {
                BindButton(_snatcherToggle, ToggleSnatcher);
            }
            RefreshGameplayToggles();
        }

        private void BuildGameplayToggles(Transform page)
        {
            foreach (string stale in new[] { "SnatcherToggle", "SnatcherLabel" })
            {
                Transform old = page.Find(stale);
                if (old != null) Destroy(old.gameObject);
            }
            _snatcherLabel = AddText(page, "SnatcherLabel", string.Empty, 26, SecondaryText,
                new Vector2(0, 0), new Vector2(.64f, .12f), TextAnchor.MiddleLeft);
            _snatcherToggle = AddButton(page, string.Empty, new Vector2(.68f, .005f), new Vector2(.98f, .115f),
                Vector2.zero, Vector2.zero, null);
            _snatcherToggle.name = "SnatcherToggle";
            Text label = _snatcherToggle.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.alignment = TextAnchor.MiddleCenter;
                label.fontSize = 40;
            }
        }

        private void RefreshGameplayToggles()
        {
            bool snatcher = _settingsEditing ? _draftSnatcher : NightShiftJanitor.Gameplay.GameplayOptions.SnatcherEnabled;
            if (_snatcherLabel != null)
                _snatcherLabel.text = L("Snatcher đi săn", "Snatcher hunts");
            SetToggleLabel(_snatcherToggle, snatcher);
        }

        private void SetToggleLabel(Button toggle, bool on)
        {
            Text label = toggle != null ? toggle.GetComponentInChildren<Text>(true) : null;
            if (label != null) label.text = on ? L("BẬT", "ON") : L("TẮT", "OFF");
        }

        private void ToggleSnatcher()
        {
            _settingsEditing = true;
            _draftSnatcher = !_draftSnatcher;
            RefreshGameplayToggles();
        }

        private void SetText(string path, string value)
        {
            Text text = _view != null ? _view.Find<Text>(path) : null;
            if (text != null) text.text = value;
        }

        private void SetButtonLabel(string name, string value)
        {
            Button button = FindButton(name);
            Text label = button != null ? button.GetComponentInChildren<Text>(true) : null;
            if (label != null)
            {
                label.text = value.ToUpperInvariant();
                FitButtonLabel(label);
            }
        }

        private static void FitButtonLabel(Text label)
        {
            float width = label.rectTransform.rect.width - 8f;
            if (width <= 0f) return;

            var settings = label.GetGenerationSettings(Vector2.zero);
            settings.horizontalOverflow = HorizontalWrapMode.Overflow;
            settings.resizeTextForBestFit = false;
            float preferred = label.cachedTextGeneratorForLayout.GetPreferredWidth(label.text, settings) / label.pixelsPerUnit;
            if (preferred > width) label.fontSize = Mathf.Max(1, Mathf.FloorToInt(label.fontSize * width / preferred));
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
        }

        private void LayoutMainMenuButtons()
        {
            // Fixed size (no best fit) so every row matches and the ▶ cursor can sit right beside the glyph run.
            const int labelSize = 56;
            const float rowHeight = 72f;
            const float rowPitch = 82f;
            const float rowWidth = 540f;
            string[] names = { "MainNewGame", "MainLoad", "MainSettings", "MainQuit" };
            for (int i = 0; i < names.Length; i++)
            {
                Button button = FindButton(names[i]);
                if (button == null) continue;
                var rect = (RectTransform)button.transform;
                rect.sizeDelta = new Vector2(rowWidth, rowHeight);
                rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -i * rowPitch);
                Text label = button.GetComponentInChildren<Text>(true);
                if (label == null) continue;
                label.resizeTextForBestFit = false;
                label.fontSize = labelSize;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                if (i == 0 && rect.parent is RectTransform group)
                    group.sizeDelta = new Vector2(rowWidth, rowPitch * (names.Length - 1) + rowHeight);
            }
        }

        private void MatchMainMenuLabelSizes()
        {
            var labels = _mainPanel.GetComponentsInChildren<Button>(true)
                .Select(button => button.GetComponentInChildren<Text>(true))
                .Where(label => label != null)
                .ToArray();
            if (labels.Length == 0) return;

            int size = labels.Min(label => label.fontSize);
            foreach (var label in labels) label.fontSize = size;
        }

        private void BindSettingsControls()
        {
            TrackPointerControl(_sensitivitySlider);
            TrackPointerControl(_soundSlider);
            TrackPointerControl(_brightnessSlider);
            TrackPointerControl(_resolutionDropdown);
            TrackPointerControl(_languageDropdown);
            ConfigureSliderVisual(_sensitivitySlider);
            ConfigureSliderVisual(_soundSlider);
            ConfigureSliderVisual(_brightnessSlider);
            BindBrightness();
            _sensitivitySlider.SetValueWithoutNotify(_settingsEditing ? _draftSensitivity :
                PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity", 1f));
            _sensitivityInput.SetTextWithoutNotify(_sensitivitySlider.value.ToString("0.###", CultureInfo.InvariantCulture));
            _soundSlider.SetValueWithoutNotify(_settingsEditing ? _draftVolume :
                PlayerPrefs.GetFloat("NSJ.Settings.Volume", 100f));
            _sensitivitySlider.onValueChanged.AddListener(SetDraftSensitivity);
            _sensitivityInput.onEndEdit.AddListener(value =>
            {
                if (!_settingsEditing) return;
                if (float.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    && !float.IsNaN(number) && !float.IsInfinity(number))
                    SetDraftSensitivity(number);
                else _sensitivityInput.SetTextWithoutNotify(_draftSensitivity.ToString("0.###", CultureInfo.InvariantCulture));
            });
            _soundSlider.onValueChanged.AddListener(value =>
            {
                if (!_settingsEditing) return;
                _draftVolume = value;
                AudioListener.volume = value / 100f;
            });
            PopulateResolutions(_resolutionDropdown);
            _languageDropdown.options = new List<Dropdown.OptionData>
            {
                new Dropdown.OptionData("Tiếng Việt"), new Dropdown.OptionData("English")
            };
            _languageDropdown.SetValueWithoutNotify(_settingsEditing ? _draftLanguage : Language);
            _languageDropdown.onValueChanged.AddListener(value =>
            {
                _draftLanguage = value;
                _settingsEditing = true;
                NightShiftJanitor.Localization.GameLocalization.SetLanguage(value);
            });
        }

        private void BindBrightness()
        {
            if (_brightnessSlider == null) return;
            _brightnessSlider.interactable = true;
            _brightnessSlider.SetValueWithoutNotify(_settingsEditing ? _draftBrightness : DisplayBrightness.Current);
            _brightnessSlider.onValueChanged.AddListener(value =>
            {
                if (!_settingsEditing) return;
                _draftBrightness = value;
                DisplayBrightness.Set(value);
            });
        }

        private void ConfigureSliderVisual(Slider slider)
        {
            if (slider == null || _view == null) return;
            Image handle = slider.targetGraphic as Image;
            if (handle == null) return;
            handle.sprite = null;
            handle.type = Image.Type.Simple;
            handle.color = new Color32(218, 222, 218, 255);
        }

        private static void AddPointerEvent(EventTrigger trigger, EventTriggerType type, Action<BaseEventData> callback)
        {
            EventTrigger.Entry entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener(data => callback?.Invoke(data));
            trigger.triggers.Add(entry);
        }

        private void BindButton(Button button, Action onClick)
        {
            if (button == null) return;
            TrackPointerControl(button);
            button.onClick.AddListener(() =>
            {
                if (_menuButtonSource != null && _buttonClickClip != null)
                    _menuButtonSource.PlayOneShot(_buttonClickClip);
            });
            button.onClick.AddListener(() => onClick?.Invoke());

        }

        private void TrackPointerControl(Selectable selectable)
        {
            if (selectable == null) return;
            EventTrigger trigger = selectable.GetComponent<EventTrigger>();
            if (trigger == null) trigger = selectable.gameObject.AddComponent<EventTrigger>();

            if (!HasPointerEvent(trigger, EventTriggerType.PointerEnter))
                AddPointerEvent(trigger, EventTriggerType.PointerEnter, eventData =>
                {
                    if (!selectable.IsActive() || !selectable.IsInteractable()) return;
                    _pointerHoverSelectable = selectable;
                    EventSystem eventSystem = EventSystem.current;
                    if (eventSystem != null && eventSystem.currentSelectedGameObject != selectable.gameObject)
                        eventSystem.SetSelectedGameObject(selectable.gameObject, eventData);
                    if (selectable is Button && _menuButtonSource != null && _buttonHoverClip != null)
                        _menuButtonSource.PlayOneShot(_buttonHoverClip);
                });

            if (!HasPointerEvent(trigger, EventTriggerType.PointerExit))
                AddPointerEvent(trigger, EventTriggerType.PointerExit, _ =>
                {
                    if (_pointerHoverSelectable == selectable) _pointerHoverSelectable = null;
                });

            if (!HasPointerEvent(trigger, EventTriggerType.Move))
                AddPointerEvent(trigger, EventTriggerType.Move, HandleUiNavigationMove);
        }

        private static bool HasPointerEvent(EventTrigger trigger, EventTriggerType type)
        {
            if (trigger == null || trigger.triggers == null) return false;
            for (int i = 0; i < trigger.triggers.Count; i++)
                if (trigger.triggers[i] != null && trigger.triggers[i].eventID == type) return true;
            return false;
        }

        private void HandleUiNavigationMove(BaseEventData eventData)
        {
            if (!(eventData is AxisEventData axis) || axis.moveVector.sqrMagnitude < .01f ||
                _pointerHoverSelectable == null)
                return;

            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                _pointerHoverSelectable = null;
                return;
            }

            PointerEventData pointer = new PointerEventData(eventSystem);
            ExecuteEvents.Execute(_pointerHoverSelectable.gameObject, pointer, ExecuteEvents.pointerExitHandler);
            _pointerHoverSelectable = null;
        }

        private void BuildLayout()
        {
            _canvasRoot = new GameObject("MenuScreenUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = _canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            GameObject background = Rect("BackgroundRoot", _canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Background);
            _titleBackground = background;
            GameObject design = Rect("DesignRoot", _canvasRoot.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f),
                Vector2.zero, new Vector2(1920, 1080), Color.clear);
            _designRoot = RectTransformOf(design);
            design.GetComponent<Image>().enabled = false;
            design.GetComponent<Image>().raycastTarget = false;
            RectTransform rightPanel = RectTransformOf(Rect("RightPanel", background.transform, Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero, new Color32(0, 0, 0, 54)));
            rightPanel.offsetMin = new Vector2(622, 0);
            Rect("GoldRule", background.transform, Vector2.zero, new Vector2(0, 1), new Vector2(620, 0), new Vector2(3, 0), Gold);
            RectTransform topAccent = RectTransformOf(Rect("TopAccent", background.transform, new Vector2(0, .78f), new Vector2(1, .782f),
                Vector2.zero, Vector2.zero, new Color32(48, 67, 70, 255)));
            topAccent.offsetMin = new Vector2(684, 0);
            topAccent.offsetMax = new Vector2(-96, 0);
            Text atmosphere = AddText(background.transform, "Atmosphere", L("CA ĐÊM  •  KHU VỰC 04", "NIGHT SHIFT  •  SECTOR 04"), 19, SecondaryText,
                new Vector2(0, .72f), new Vector2(1, .78f), TextAnchor.MiddleLeft);
            atmosphere.rectTransform.offsetMin = new Vector2(684, 0);
            atmosphere.rectTransform.offsetMax = new Vector2(-96, 0);
            Text tagline = AddText(background.transform, "Tagline", L("Một ca trực bình thường.\nCho đến khi nó không còn bình thường.", "A routine shift.\nUntil it isn't."), 28, PrimaryText,
                new Vector2(0, .53f), new Vector2(1, .68f), TextAnchor.MiddleLeft);
            tagline.rectTransform.offsetMin = new Vector2(684, 0);
            tagline.rectTransform.offsetMax = new Vector2(-96, 0);

            _mainPanel = Rect("MainPanel", _designRoot, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            RectTransform logoRect = RectTransformOf(Rect("LogoBlock", _mainPanel.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(96, -76), new Vector2(640, 190), Color.clear));
            logoRect.pivot = new Vector2(0, 1);
            AddText(logoRect, "Logo", "NIGHT SHIFT", 64, PrimaryText, Vector2.zero, Vector2.one, TextAnchor.MiddleLeft, FontStyle.Bold);
            AddText(logoRect, "Subtitle", "JANITOR", 30, Gold, new Vector2(0, .05f), new Vector2(.52f, .42f), TextAnchor.MiddleRight, FontStyle.Bold);
            Rect("LogoUnderline", logoRect, new Vector2(0, .01f), new Vector2(.72f, .025f), Vector2.zero, Vector2.zero, Gold);

            GameObject buttonGroup = Rect("ButtonGroup", _mainPanel.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(96, -490), new Vector2(460, 440), Color.clear);
            RectTransformOf(buttonGroup).pivot = new Vector2(0, 1);
            _mainNewGameButton = AddButton(buttonGroup.transform, L("Trò chơi mới", "New Game"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(230, -42), new Vector2(460, 86), BeginNewGame);
            _mainNewGameButton.name = "MainNewGame";
            AddButton(buttonGroup.transform, L("Tải trò chơi", "Load Game"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(230, -148), new Vector2(460, 86), OpenLoad).name = "MainLoad";
            AddButton(buttonGroup.transform, L("Cài đặt", "Settings"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(230, -254), new Vector2(460, 86), () => OpenSettings(false)).name = "MainSettings";
            AddButton(buttonGroup.transform, L("Thoát trò chơi", "Quit Game"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(230, -360), new Vector2(460, 86), ConfirmQuit).name = "MainQuit";
            Text version = AddText(_mainPanel.transform, "Version", "NIGHT SHIFT JANITOR  •  " + Application.version, 16, SecondaryText,
                new Vector2(0, 0), new Vector2(.45f, .08f), TextAnchor.MiddleLeft);
            version.rectTransform.offsetMin = new Vector2(96, 40);

            BuildLoadPanel();
            BuildSettingsPanel();
            BuildPausePanel();
            BuildGameOverPanel();
            _status = AddText(_canvasRoot.transform, "Status", string.Empty, 18, ErrorText,
                new Vector2(.04f, .02f), new Vector2(.58f, .08f), TextAnchor.MiddleLeft);
            _status.raycastTarget = false;
        }

        private void BuildLoadPanel()
        {
            _loadPanel = Panel("LoadGamePanel");
            AddText(_loadPanel.transform, "Header", L("TẢI TRÒ CHƠI", "LOAD GAME"), 34, Gold,
                new Vector2(.08f, .84f), new Vector2(.92f, .95f), TextAnchor.MiddleCenter, FontStyle.Bold);
            GameObject slots = Rect("SlotsContainer", _loadPanel.transform, new Vector2(.08f, .20f), new Vector2(.92f, .80f),
                Vector2.zero, Vector2.zero, Color.clear);
            slots.GetComponent<Image>().raycastTarget = false;
            _loadButton = AddButton(_loadPanel.transform, L("Tải bản đã chọn", "Load Selected"), new Vector2(.51f, .06f), new Vector2(.72f, .15f), Vector2.zero, Vector2.zero, LoadSelected);
            _loadButton.name = "LoadSelected";
            _loadBackButton = AddButton(_loadPanel.transform, L("Quay lại", "Back"), new Vector2(.74f, .06f), new Vector2(.92f, .15f), Vector2.zero, Vector2.zero, () => ShowMain());
            _loadBackButton.name = "LoadBack";
        }

        private void RefreshLoadCards()
        {
            if (_loadPanel == null) return;
            Transform container = _loadPanel.transform.Find("SlotsContainer");
            if (container == null) return;
            for (int i = container.childCount - 1; i >= 0; i--)
                Destroy(container.GetChild(i).gameObject);
            _loadCardIds.Clear();
            if (!SaveManager.TryGetSaveSlots(out SaveSlotInfo[] slots, out string loadError))
            {
                AddText(container, "LoadError", L("Không thể đọc danh sách bản lưu.", "Could not read the save list."), 22, ErrorText,
                    Vector2.zero, Vector2.one, TextAnchor.MiddleCenter);
                if (_loadButton != null) _loadButton.interactable = false;
                Debug.LogWarning($"[MenuScreenController] Could not list save slots: {loadError}");
                return;
            }
            SaveSlotInfo firstLoadable = Array.Find(slots, item => !item.Completed);
            _selectedSaveId = firstLoadable != null ? firstLoadable.SaveId : null;
            if (_loadButton != null) _loadButton.interactable = !string.IsNullOrEmpty(_selectedSaveId);
            if (slots.Length == 0)
            {
                AddText(container, "EmptyState", L("Chưa có bản lưu có thể tải", "No saves are available"), 23, SecondaryText,
                    Vector2.zero, Vector2.one, TextAnchor.MiddleCenter);
                return;
            }

            int shown = Mathf.Min(3, slots.Length);
            for (int i = 0; i < shown; i++)
            {
                SaveSlotInfo slot = slots[i];
                // Cassette label: "NGÀY 03 · ĐẦU NGÀY", "NGÀY 03 · VÀO CA 22:00" (checkpoints) or "NGÀY 03 · 00:13" (save and quit).
                string when = !slot.HasResumeState ? L("ĐẦU NGÀY", "DAY START")
                    : slot.Kind == SaveKind.ShiftStart ? L("VÀO CA ", "SHIFT START ") + slot.GameTime
                    : slot.GameTime;
                string title = string.Format(L("NGÀY {0:00} · {1}", "DAY {0:00} · {1}"), slot.Day, when);
                string detail = string.Format(L("Lưu lúc {0:dd/MM/yyyy HH:mm}", "Saved {0:yyyy-MM-dd HH:mm}"), slot.SavedAtLocal);
                string stats = string.Format(L("Căng thẳng {0}%", "Stress {0}%"), slot.Stress) + "\n" + HudStyle.Money(slot.Money);
                string badge = slot.Completed ? L("ĐÃ HOÀN THÀNH", "COMPLETED") :
                    slot.SourceVersion < PlayerSaveData.CurrentSaveVersion ? L("BẢN LƯU CŨ", "OLDER SAVE") :
                    slot.Kind == SaveKind.Suspend ? L("TẠM NGHỈ · DÙNG 1 LẦN", "SUSPENDED · ONE USE") :
                    slot.Kind == SaveKind.ShiftStart || slot.Kind == SaveKind.DayStart ? L("TỰ ĐỘNG LƯU", "AUTOSAVE") :
                    i == 0 ? L("MỚI NHẤT", "LATEST") : string.Empty;
                if (_view == null || _view.SaveSlotTemplate == null)
                {
                    Debug.LogError("[MenuScreenController] MenuScreenView is missing its SaveSlotCard prefab.");
                    continue;
                }

                SaveSlotCardView cardView = Instantiate(_view.SaveSlotTemplate, container, false);
                cardView.gameObject.SetActive(true);
                cardView.gameObject.name = "SaveSlot_" + i;
                RectTransform cardRect = RectTransformOf(cardView.gameObject);
                cardRect.anchorMin = new Vector2(0, 1);
                cardRect.anchorMax = new Vector2(1, 1);
                cardRect.pivot = new Vector2(.5f, 1);
                cardRect.anchoredPosition = new Vector2(0, -i * 216f);
                cardRect.sizeDelta = new Vector2(0, 190);
                cardView.ApplyTapeStyle(i, stats);
                cardView.Set(title, badge, detail, !slot.Completed, slot.SaveId == _selectedSaveId);
                Button card = cardView.Button;
                BindButton(card, () =>
                {
                    if (slot.Completed) return;
                    _selectedSaveId = slot.SaveId;
                    UpdateLoadCardSelection();
                    ShowStatus(L("Đã chọn bản lưu.", "Save selected."), false);
                });
                _loadCardIds[card] = slot.SaveId;
            }
        }

        private void UpdateLoadCardSelection()
        {
            foreach (KeyValuePair<Button, string> pair in _loadCardIds)
            {
                if (pair.Key == null) continue;
                SaveSlotCardView card = pair.Key.GetComponent<SaveSlotCardView>();
                if (card != null) card.SetSelected(pair.Value == _selectedSaveId);
            }
            if (_loadButton != null) _loadButton.interactable = !string.IsNullOrEmpty(_selectedSaveId);
        }

        private void BuildSettingsPanel()
        {
            _settingsPanel = Panel("SettingsPanel");
            Image panelImage = _settingsPanel.GetComponent<Image>();
            panelImage.color = new Color32(4, 6, 8, 222);
            AddText(_settingsPanel.transform, "Header", L("CÀI ĐẶT", "SETTINGS"), 112, PrimaryText,
                new Vector2(.12f, .84f), new Vector2(.88f, .96f), TextAnchor.MiddleCenter);
            Rect("SettingsTopRule", _settingsPanel.transform, new Vector2(.18f, .825f), new Vector2(.82f, .828f), Vector2.zero, Vector2.zero, SecondaryText);
            Color frame = new Color32(174, 179, 179, 230);
            Rect("SettingsLeftFrame", _settingsPanel.transform, new Vector2(.18f, .16f), new Vector2(.182f, .825f), Vector2.zero, Vector2.zero, frame);
            Rect("SettingsRightFrame", _settingsPanel.transform, new Vector2(.818f, .16f), new Vector2(.82f, .825f), Vector2.zero, Vector2.zero, frame);
            Rect("SettingsBottomFrame", _settingsPanel.transform, new Vector2(.18f, .16f), new Vector2(.82f, .162f), Vector2.zero, Vector2.zero, frame);

            string[] tabNames = { "SettingsTabControls", "SettingsTabAudio", "SettingsTabDisplay" };
            string[] tabLabels = { L("ĐIỀU KHIỂN", "CONTROLS"), L("ÂM THANH", "AUDIO"), L("HIỂN THỊ", "DISPLAY") };
            float[] tabCenters = { .32f, .50f, .68f };
            for (int i = 0; i < tabNames.Length; i++)
            {
                Button tab = AddButton(_settingsPanel.transform, tabLabels[i], new Vector2(tabCenters[i] - .12f, .735f),
                    new Vector2(tabCenters[i] + .12f, .805f), Vector2.zero, Vector2.zero, null);
                tab.name = tabNames[i];
                tab.transition = Selectable.Transition.None;
                Text label = tab.GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    label.alignment = TextAnchor.MiddleCenter;
                    label.fontSize = 56;
                    label.color = SecondaryText;
                    label.rectTransform.offsetMin = new Vector2(2, 0);
                    label.rectTransform.offsetMax = new Vector2(-2, 0);
                }
                _settingsTabs[i] = tab;
                _settingsTabIndicators[i] = Rect("ActiveRule", tab.transform, new Vector2(.08f, 0), new Vector2(.92f, .05f),
                    Vector2.zero, Vector2.zero, new Color32(139, 16, 18, 255)).GetComponent<Image>();
                _settingsTabIndicators[i].raycastTarget = false;
            }
            Rect("SettingsContentRule", _settingsPanel.transform, new Vector2(.18f, .715f), new Vector2(.82f, .718f), Vector2.zero, Vector2.zero, new Color32(116, 121, 122, 255));

            _settingsPages[0] = Rect("ControlsPage", _settingsPanel.transform, new Vector2(.20f, .22f), new Vector2(.80f, .69f), Vector2.zero, Vector2.zero, Color.clear);
            _settingsPages[1] = Rect("AudioPage", _settingsPanel.transform, new Vector2(.20f, .22f), new Vector2(.80f, .69f), Vector2.zero, Vector2.zero, Color.clear);
            _settingsPages[2] = Rect("DisplayPage", _settingsPanel.transform, new Vector2(.20f, .22f), new Vector2(.80f, .69f), Vector2.zero, Vector2.zero, Color.clear);
            foreach (GameObject page in _settingsPages)
                if (page != null) page.GetComponent<Image>().raycastTarget = false;

            AddText(_settingsPages[0].transform, "ControlsSection", L("CHUỘT", "MOUSE"), 30, PrimaryText,
                new Vector2(0, .80f), new Vector2(1, .98f), TextAnchor.MiddleLeft);
            AddText(_settingsPages[0].transform, "SensitivityLabel", L("Độ nhạy", "Sensitivity"), 28, SecondaryText,
                new Vector2(0, .57f), new Vector2(.42f, .73f), TextAnchor.MiddleLeft);
            _sensitivitySlider = AddSlider(_settingsPages[0].transform, new Vector2(.02f, .44f), new Vector2(.60f, .53f),
                PlayerLook.MinimumSensitivityMultiplier, PlayerLook.MaximumSensitivityMultiplier,
                _settingsEditing ? _draftSensitivity : PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity", 1f), false);
            _sensitivitySlider.gameObject.name = "SensitivitySlider";
            GameObject sensitivityValue = Rect("SensitivityValue", _settingsPages[0].transform, new Vector2(.66f, .42f),
                new Vector2(.82f, .55f), Vector2.zero, Vector2.zero, ButtonColor);
            _sensitivityInput = sensitivityValue.AddComponent<InputField>();
            _sensitivityInput.targetGraphic = sensitivityValue.GetComponent<Image>();
            _sensitivityInput.textComponent = AddText(sensitivityValue.transform, "Value", string.Empty, 22, PrimaryText,
                new Vector2(.08f, .08f), new Vector2(.92f, .92f), TextAnchor.MiddleCenter);
            _sensitivityInput.contentType = InputField.ContentType.Standard;
            _sensitivityInput.lineType = InputField.LineType.SingleLine;
            _sensitivityInput.keyboardType = TouchScreenKeyboardType.DecimalPad;
            _sensitivityInput.characterLimit = 12;
            _sensitivityInput.customCaretColor = true;
            _sensitivityInput.caretColor = Gold;
            _sensitivityInput.SetTextWithoutNotify(_sensitivitySlider.value.ToString("0.###", CultureInfo.InvariantCulture));
            _sensitivitySlider.onValueChanged.AddListener(SetDraftSensitivity);
            _sensitivityInput.onEndEdit.AddListener(value =>
            {
                if (!_settingsEditing) return;
                if (float.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    && !float.IsNaN(number) && !float.IsInfinity(number))
                    SetDraftSensitivity(number);
                else _sensitivityInput.SetTextWithoutNotify(_draftSensitivity.ToString("0.###", CultureInfo.InvariantCulture));
            });
            AddText(_settingsPages[0].transform, "SensitivityRange", "0.01 – 10", 22, SecondaryText,
                new Vector2(0, .27f), new Vector2(.82f, .40f), TextAnchor.MiddleLeft);
            BuildGameplayToggles(_settingsPages[0].transform);

            AddText(_settingsPages[1].transform, "AudioSection", L("MIXER", "MIXER"), 30, PrimaryText,
                new Vector2(0, .80f), new Vector2(1, .98f), TextAnchor.MiddleLeft);
            AddText(_settingsPages[1].transform, "SoundLabel", L("Âm lượng tổng", "Master volume"), 28, SecondaryText,
                new Vector2(0, .57f), new Vector2(.42f, .73f), TextAnchor.MiddleLeft);
            _soundSlider = AddSlider(_settingsPages[1].transform, new Vector2(.02f, .44f), new Vector2(.82f, .53f), 0, 100,
                _settingsEditing ? _draftVolume : PlayerPrefs.GetFloat("NSJ.Settings.Volume", 100), true);
            _soundSlider.gameObject.name = "VolumeSlider";
            _soundSlider.onValueChanged.AddListener(value => { if (!_settingsEditing) return; _draftVolume = value; AudioListener.volume = value / 100f; });
            Rect("AudioRule", _settingsPages[1].transform, new Vector2(0, .34f), new Vector2(1, .345f), Vector2.zero, Vector2.zero, new Color32(116, 121, 122, 255));
            AddText(_settingsPages[1].transform, "AudioNote", L("MỨC ÂM LƯỢNG ĐƯỢC LƯU KHI ÁP DỤNG", "VOLUME IS SAVED WHEN APPLIED"), 22,
                SecondaryText, new Vector2(0, .14f), new Vector2(1, .30f), TextAnchor.MiddleLeft);

            AddText(_settingsPages[2].transform, "DisplaySection", L("MÀN HÌNH", "SCREEN"), 30, PrimaryText,
                new Vector2(0, .86f), new Vector2(1, 1), TextAnchor.MiddleLeft);
            AddText(_settingsPages[2].transform, "ResolutionLabel", L("Độ phân giải", "Resolution"), 27, SecondaryText,
                new Vector2(0, .67f), new Vector2(.42f, .82f), TextAnchor.MiddleLeft);
            _resolutionDropdown = AddDropdown(_settingsPages[2].transform, new Vector2(.48f, .66f), new Vector2(.98f, .82f));
            _resolutionDropdown.gameObject.name = "ResolutionDropdown";
            PopulateResolutions(_resolutionDropdown);

            AddText(_settingsPages[2].transform, "LanguageLabel", L("Ngôn ngữ", "Language"), 27, SecondaryText,
                new Vector2(0, .46f), new Vector2(.42f, .61f), TextAnchor.MiddleLeft);
            _languageDropdown = AddDropdown(_settingsPages[2].transform, new Vector2(.48f, .45f), new Vector2(.98f, .61f));
            _languageDropdown.gameObject.name = "LanguageDropdown";
            _languageDropdown.options = new List<Dropdown.OptionData> { new Dropdown.OptionData("Tiếng Việt"), new Dropdown.OptionData("English") };
            _languageDropdown.SetValueWithoutNotify(Language);
            _languageDropdown.onValueChanged.AddListener(value =>
            {
                _draftLanguage = value;
                _settingsEditing = true;
                NightShiftJanitor.Localization.GameLocalization.SetLanguage(value);
            });

            AddText(_settingsPages[2].transform, "GraphicsLabel", L("Đồ họa  •  Mua với 200 đô", "Graphics  •  Buy for $200"), 23, SecondaryText,
                new Vector2(0, .23f), new Vector2(.46f, .38f), TextAnchor.MiddleLeft);
            Slider graphics = AddSlider(_settingsPages[2].transform, new Vector2(.48f, .23f), new Vector2(.98f, .35f), 0, 2, 1, true);
            graphics.interactable = false;
            AddText(_settingsPages[2].transform, "BrightnessLabel", L("\u0110\u1ed9 s\u00e1ng", "Brightness"), 23, SecondaryText,
                new Vector2(0, .04f), new Vector2(.46f, .19f), TextAnchor.MiddleLeft);
            Slider brightness = AddSlider(_settingsPages[2].transform, new Vector2(.48f, .04f), new Vector2(.98f, .16f), 0, 100, 50, true);
            brightness.name = "BrightnessSlider";
            _brightnessSlider = brightness;
            BindBrightness();

            AddButton(_settingsPanel.transform, L("Mặc định", "Defaults"), new Vector2(.20f, .06f), new Vector2(.39f, .15f), Vector2.zero, Vector2.zero, ResetSettings).name = "SettingsDefaults";
            AddButton(_settingsPanel.transform, L("Áp dụng", "Apply"), new Vector2(.41f, .06f), new Vector2(.60f, .15f), Vector2.zero, Vector2.zero, ApplySettings).name = "SettingsApply";
            _settingsBackButton = AddButton(_settingsPanel.transform, L("Quay lại", "Back"), new Vector2(.62f, .06f), new Vector2(.80f, .15f), Vector2.zero, Vector2.zero, CloseSettings);
            _settingsBackButton.name = "SettingsBack";
            SelectSettingsPage(_settingsPage);
        }

        private void SelectSettingsPage(SettingsPage page)
        {
            bool changed = _settingsPage != page;
            if (changed) FinishSettingsTransition();
            _settingsPage = page;
            for (int i = 0; i < _settingsPages.Length; i++)
            {
                bool selected = i == (int)page;
                if (_settingsPages[i] != null) _settingsPages[i].SetActive(selected);
                if (_settingsTabs[i] != null)
                {
                    Text label = _settingsTabs[i].GetComponentInChildren<Text>(true);
                    if (label != null) label.color = selected ? PrimaryText : SecondaryText;
                }
                if (_settingsTabIndicators[i] != null) _settingsTabIndicators[i].enabled = selected;
            }
            RefreshSettingsCategory(page);
            if (changed && page != SettingsPage.None && _settingsPanel.activeInHierarchy && _settingsCategoryTitle != null)
                AnimateSettingsCategory(_settingsPages[(int)page]);
        }

        private void BuildPausePanel()
        {
            _pausePanel = Rect("PauseMenu", _canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0, 0, 0, .48f));
            _pauseCard = Rect("PausePanel", _pausePanel.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f),
                Vector2.zero, new Vector2(680, 640), Color.clear);
            _pauseCard.GetComponent<Image>().raycastTarget = true;
            AddText(_pauseCard.transform, "Header", L("TẠM DỪNG", "PAUSED"), 34, Gold,
                new Vector2(.08f, .80f), new Vector2(.92f, .94f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _pauseResumeButton = AddButton(_pauseCard.transform, L("Tiếp tục", "Resume"), new Vector2(.12f, .64f), new Vector2(.88f, .75f), Vector2.zero, Vector2.zero, Resume);
            _pauseResumeButton.name = "PauseResume";
            AddButton(_pauseCard.transform, L("Cài đặt", "Settings"), new Vector2(.12f, .50f), new Vector2(.88f, .61f), Vector2.zero, Vector2.zero, () => OpenSettings(true)).name = "PauseSettings";
            _saveButton = AddButton(_pauseCard.transform, L("Lưu và về menu", "Save & Quit to Menu"), new Vector2(.12f, .36f), new Vector2(.88f, .47f), Vector2.zero, Vector2.zero, SaveAndQuit);
            _saveButton.name = "PauseSave";
            AddButton(_pauseCard.transform, L("Về menu không lưu", "Quit Without Saving"), new Vector2(.12f, .22f), new Vector2(.88f, .33f), Vector2.zero, Vector2.zero, ConfirmReturn).name = "PauseReturn";
            _availability = AddText(_pauseCard.transform, "SaveAvailability", string.Empty, 15, SecondaryText,
                new Vector2(.1f, .07f), new Vector2(.9f, .18f), TextAnchor.MiddleCenter);
        }

        private void BuildGameOverPanel()
        {
            _gameOverPanel = Panel("GameOverMenu");
            AddText(_gameOverPanel.transform, "GameOverTitle", L("CA TRỰC KẾT THÚC", "SHIFT OVER"), 42, Gold,
                new Vector2(.15f, .58f), new Vector2(.85f, .76f), TextAnchor.MiddleCenter, FontStyle.Bold);
            AddText(_gameOverPanel.transform, "GameOverMessage", string.Empty, 28, PrimaryText,
                new Vector2(.15f, .44f), new Vector2(.85f, .58f), TextAnchor.MiddleCenter);
            AddButton(_gameOverPanel.transform, L("Trở về menu", "Return to Menu"), new Vector2(.36f, .30f), new Vector2(.64f, .40f), Vector2.zero, Vector2.zero,
                () => _bootstrapper?.ReturnToMenu()).name = "GameOverReturn";
        }

        private GameObject Panel(string name)
        {
            Transform parent = _designRoot != null ? _designRoot : _canvasRoot.transform;
            GameObject panel = Rect(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, PanelColor);
            return panel;
        }

        private void RebuildKeepingMode()
        {
            bool wasPause = _pausePanel != null && _pausePanel.activeSelf;
            bool wasSettings = _settingsPanel != null && _settingsPanel.activeSelf;
            if (_canvasRoot != null)
            {
                _canvasRoot.SetActive(false);
                Destroy(_canvasRoot);
            }
            _gameOverPanel = null;
            _dialog = null;
            Build();
            if (wasSettings)
            {
                SetPanels(_settingsPanel);
                if (_settingsFromPause && _titleBackground != null) _titleBackground.SetActive(false);
                if (_resolutionDropdown != null) _resolutionDropdown.SetValueWithoutNotify(_draftResolution);
                if (_languageDropdown != null) _languageDropdown.SetValueWithoutNotify(_draftLanguage);
            }
            else ShowMode(wasPause);
        }

        private void ShowMode(bool pause)
        {
            if (pause) ShowPause(); else ShowMain();
        }

        private void ShowMain()
        {
            SelectSettingsPage(SettingsPage.None);
            if (_titleBackground != null) _titleBackground.SetActive(true);
            SetPanels(_mainPanel);
            RefreshLoadCards();
            ShowStatus(string.Empty, false);
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchUIActionMap();
        }

        private void OpenLoad()
        {
            RefreshLoadCards();
            SetPanels(_loadPanel);
            ShowStatus(string.Empty, false);
        }

        private void OpenSettings(bool fromPause)
        {
            _settingsFromPause = fromPause;
            SelectSettingsPage(SettingsPage.None);
            _settingsEditing = true;
            _committedSensitivity = Mathf.Clamp(PlayerLook.Instance != null ? PlayerLook.Instance.SensitivityMultiplier : PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity", 1f),
                PlayerLook.MinimumSensitivityMultiplier, PlayerLook.MaximumSensitivityMultiplier);
            _committedVolume = Mathf.Clamp(AudioListener.volume * 100f, 0f, 100f);
            _committedLanguage = Language;
            _committedBrightness = DisplayBrightness.Current;
            _committedCurvature = _draftCurvature = DisplayCurvature.Current;
            _committedVhs = _draftVhs = DisplayVhs.Strength;
            _draftBrightness = _committedBrightness;
            _draftSensitivity = _committedSensitivity;
            _draftVolume = _committedVolume;
            _draftBrightness = _committedBrightness;
            _draftLanguage = _committedLanguage;
            _committedSnatcher = _draftSnatcher = NightShiftJanitor.Gameplay.GameplayOptions.SnatcherEnabled;
            RefreshGameplayToggles();
            _previousWidth = Screen.width;
            _previousHeight = Screen.height;
            if (_resolutionDropdown != null)
            {
                _draftResolution = FindCurrentResolution();
                _resolutionDropdown.SetValueWithoutNotify(_draftResolution);
            }
            if (_languageDropdown != null) _languageDropdown.SetValueWithoutNotify(_draftLanguage);
            if (_sensitivitySlider != null) _sensitivitySlider.SetValueWithoutNotify(_draftSensitivity);
            if (_sensitivityInput != null) _sensitivityInput.SetTextWithoutNotify(_draftSensitivity.ToString("0.###", CultureInfo.InvariantCulture));
            if (_soundSlider != null) _soundSlider.SetValueWithoutNotify(_draftVolume);
            if (_brightnessSlider != null) _brightnessSlider.SetValueWithoutNotify(_draftBrightness);
            RefreshDisplaySliders();
            SelectSettingsPage(_settingsPage);
            SetPanels(_settingsPanel);
        }

        private void CloseSettings()
        {
            if (SettingsDirty())
            {
                Confirm(L("Có thay đổi chưa được áp dụng.", "You have unapplied changes."),
                    L("Áp dụng", "Apply"), ApplySettings,
                    L("Bỏ thay đổi", "Discard"), DiscardSettings,
                    L("Hủy", "Cancel"), () => SetPanels(_settingsPanel));
                return;
            }
            DiscardSettings();
        }

        private void SetDraftSensitivity(float value)
        {
            _draftSensitivity = Mathf.Clamp(value, PlayerLook.MinimumSensitivityMultiplier, PlayerLook.MaximumSensitivityMultiplier);
            _sensitivitySlider.SetValueWithoutNotify(_draftSensitivity);
            _sensitivityInput.SetTextWithoutNotify(_draftSensitivity.ToString("0.###", CultureInfo.InvariantCulture));
            if (PlayerLook.Instance != null) PlayerLook.Instance.SetSensitivityMultiplier(_draftSensitivity);
        }

        private bool SettingsDirty()
        {
            return Mathf.Abs(_draftBrightness - _committedBrightness) > .01f ||
                   Mathf.Abs(_draftCurvature - _committedCurvature) > .01f ||
                   Mathf.Abs(_draftVhs - _committedVhs) > .01f ||
                   Mathf.Abs(_draftSensitivity - _committedSensitivity) > .001f ||
                   Mathf.Abs(_draftVolume - _committedVolume) > .1f || _draftLanguage != _committedLanguage ||
                   _draftSnatcher != _committedSnatcher ||
                   (_resolutions.Count > 0 && _draftResolution >= 0 && _draftResolution < _resolutions.Count &&
                    (_resolutions[_draftResolution].width != _previousWidth || _resolutions[_draftResolution].height != _previousHeight));
        }

        private void DiscardSettings()
        {
            _draftSensitivity = _committedSensitivity;
            _draftVolume = _committedVolume;
            _draftBrightness = _committedBrightness;
            _draftCurvature = _committedCurvature;
            _draftVhs = _committedVhs;
            _draftLanguage = _committedLanguage;
            _draftSnatcher = _committedSnatcher;
            _settingsEditing = false;
            NightShiftJanitor.Localization.GameLocalization.SetLanguage(_committedLanguage);
            AudioListener.volume = _committedVolume / 100f;
            DisplayBrightness.Set(_committedBrightness);
            DisplayCurvature.Set(_committedCurvature);
            DisplayVhs.Strength = _committedVhs;
            if (PlayerLook.Instance != null) PlayerLook.Instance.SetSensitivityMultiplier(_committedSensitivity);
            RebuildKeepingMode();
            if (_settingsFromPause) ShowPause(); else ShowMain();
        }

        private void BeginNewGame()
        {
            Confirm(L("Trò chơi mới tạo một bản lưu. Game giữ ba bản gần nhất; bản cũ nhất có thể bị xóa.",
                "A new game creates a save. The game keeps the three most recent saves and may remove the oldest."),
                L("Bắt đầu", "Start"), () =>
                {
                    string error = null;
                    if (_bootstrapper != null && _bootstrapper.BeginNewGame(out error))
                    {
                        SetPanels(null);
                        ShowStatus(string.Empty, false);
                    }
            else ShowStatus(LocalizeRuntimeMessage(error, L("Không thể bắt đầu trò chơi.", "Could not start the game.")), true);
                }, L("Hủy", "Cancel"), null);
        }

        private void LoadSelected()
        {
            if (string.IsNullOrEmpty(_selectedSaveId)) return;
            string error = null;
            if (_bootstrapper != null && _bootstrapper.LoadGame(_selectedSaveId, out error))
            {
                SetPanels(null);
                ShowStatus(string.Empty, false);
            }
            else
            {
                RefreshLoadCards();
                ShowStatus(LocalizeRuntimeMessage(error, L("Không thể tải bản lưu. Hãy chọn bản khác hoặc kiểm tra dữ liệu của bản lưu.", "Could not load the save. Select another slot or check the save data.")), true);
            }
        }

        private void ApplySettings()
        {
            if (_resolutions.Count > 0 && _draftResolution >= 0 && _draftResolution < _resolutions.Count)
            {
                Resolution target = _resolutions[_draftResolution];
                if (target.width != Screen.width || target.height != Screen.height)
                {
                    StartResolutionConfirmation();
                    return;
                }
            }
            CommitSettings();
            if (_settingsFromPause) ShowPause(); else ShowMain();
        }

        private void CommitSettings()
        {
            PlayerPrefs.SetFloat("NSJ.Settings.Sensitivity", _draftSensitivity);
            PlayerPrefs.SetFloat("NSJ.Settings.Volume", _draftVolume);
            PlayerPrefs.SetFloat(DisplayBrightness.PreferenceKey, _draftBrightness);
            DisplayBrightness.Set(_draftBrightness);
            PlayerPrefs.SetFloat(DisplayCurvature.PreferenceKey, _draftCurvature);
            PlayerPrefs.SetFloat(DisplayVhs.PreferenceKey, _draftVhs);
            DisplayCurvature.Set(_draftCurvature);
            DisplayVhs.Strength = _draftVhs;
            PlayerPrefs.SetInt("NSJ.Settings.Language", _draftLanguage);
            if (_resolutions.Count > 0 && _draftResolution >= 0 && _draftResolution < _resolutions.Count)
            {
                PlayerPrefs.SetInt("NSJ.Settings.ResolutionWidth", _resolutions[_draftResolution].width);
                PlayerPrefs.SetInt("NSJ.Settings.ResolutionHeight", _resolutions[_draftResolution].height);
            }
            NightShiftJanitor.Gameplay.GameplayOptions.Apply(_draftSnatcher);
            PlayerPrefs.Save();
            _committedSnatcher = _draftSnatcher;
            _committedSensitivity = _draftSensitivity;
            _committedVolume = _draftVolume;
            _committedBrightness = _draftBrightness;
            _committedCurvature = _draftCurvature;
            _committedVhs = _draftVhs;
            _committedLanguage = _draftLanguage;
            _settingsEditing = false;
            NightShiftJanitor.Localization.GameLocalization.SetLanguage(_draftLanguage);
            AudioListener.volume = _draftVolume / 100f;
            if (PlayerLook.Instance != null) PlayerLook.Instance.SetSensitivityMultiplier(_draftSensitivity);
            if (_settingsPanel != null && _settingsPanel.activeSelf) RebuildKeepingMode();
        }

        private void ResetSettings()
        {
            _settingsEditing = true;
            _draftSensitivity = 1f;
            _draftVolume = 100f;
            _draftBrightness = 50f;
            _draftCurvature = DisplayCurvature.Default;
            _draftVhs = DisplayVhs.DefaultStrength;
            _draftSnatcher = true;
            DisplayBrightness.Set(50f);
            DisplayCurvature.Set(_draftCurvature);
            DisplayVhs.Strength = _draftVhs;
            // Defaults reset gameplay preferences, not the player's chosen language.
            _draftLanguage = Language;
            _draftResolution = _resolutions.FindIndex(r => r.width == Screen.currentResolution.width && r.height == Screen.currentResolution.height);
            if (_draftResolution < 0) _draftResolution = FindCurrentResolution();
            AudioListener.volume = 1f;
            if (PlayerLook.Instance != null) PlayerLook.Instance.SetSensitivityMultiplier(1f);
            RebuildKeepingMode();
            SetPanels(_settingsPanel);
        }

        private void ConfirmQuit()
        {
            Confirm(L("Bạn có muốn thoát trò chơi?", "Quit the game?"), L("Thoát", "Quit"),
                () =>
                {
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                }, L("Hủy", "Cancel"), null);
        }

        /// <summary>
        /// "Về menu không lưu": nothing is written, so the next session starts from the latest checkpoint (the shift
        /// start, or the start of the day). Asks first, and offers to save and quit instead when that is possible.
        /// </summary>
        private void ConfirmReturn()
        {
            string reason = string.Empty;
            bool canSave = _bootstrapper != null && _bootstrapper.CanSaveCurrent(out reason);
            string message = L("Về menu mà không lưu? Lần chơi sau sẽ bắt đầu lại từ ", "Quit without saving? Next time you will start again from ")
                             + CheckpointName() + ".";
            if (!canSave)
                message += "\n\n" + LocalizeRuntimeMessage(reason, L("Hiện chưa thể lưu ở trạng thái này.", "Saving is unavailable in the current state."));
            Confirm(message,
                L("Lưu và về menu", "Save & Quit"), SaveAndQuit,
                L("Về menu không lưu", "Quit Without Saving"), () => _bootstrapper?.ReturnToMenu(),
                L("Hủy", "Cancel"), ShowPause, canSave);
        }

        /// <summary>One suspend save, then the title screen. Loading it later deletes it (it is not a retry point).</summary>
        private void SaveAndQuit()
        {
            string error = null;
            if (_bootstrapper != null && _bootstrapper.SuspendAndReturnToMenu(out error)) return;
            ShowPause();
            SetStatus(LocalizeRuntimeMessage(error, L("Chưa thể lưu lúc này.", "Save is unavailable.")));
        }

        /// <summary>"lúc vào ca ngày 2" / "đầu ngày 2": where a retry or the next session starts.</summary>
        private string CheckpointName()
        {
            if (_bootstrapper == null || !_bootstrapper.TryGetRetryPoint(out SaveSlotInfo slot)) return L("bản lưu gần nhất", "your latest save");
            return slot.Kind == SaveKind.ShiftStart
                ? string.Format(L("lúc vào ca ngày {0}", "the start of the shift, day {0}"), slot.Day)
                : string.Format(L("đầu ngày {0}", "the start of day {0}"), slot.Day);
        }

        private void Resume()
        {
            SetPanels(null);
            _horrorPause?.RestoreGameplayHud();
            _bootstrapper?.ResumeGameplay();
        }

        /// <summary>Load screen: title top-left, cassette shelf, "QUAY LẠI" bottom-left, "PHÁT BĂNG ĐÃ CHỌN" bottom-right.</summary>
        private void StyleHorrorLoadPanel()
        {
            if (_loadPanel == null) return;
            Transform panel = _loadPanel.transform;
            Text header = panel.Find("Header")?.GetComponent<Text>();
            if (header != null)
            {
                HorrorScreens.Place(header.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(96f, -60f), new Vector2(1200f, 90f));
                header.alignment = TextAnchor.MiddleLeft;
                header.fontSize = 64;
                header.color = HudStyle.Text;
            }
            if (panel.Find("SlotsContainer") is RectTransform shelf)
            {
                shelf.anchorMin = new Vector2(0.07f, 0.2f);
                shelf.anchorMax = new Vector2(0.95f, 0.83f);
                shelf.offsetMin = shelf.offsetMax = Vector2.zero;
            }
            StyleLoadButton(_loadBackButton, new Vector2(0.05f, 0.05f), new Vector2(0.30f, 0.12f), TextAnchor.MiddleLeft);
            StyleLoadButton(_loadButton, new Vector2(0.62f, 0.05f), new Vector2(0.95f, 0.12f), TextAnchor.MiddleRight);
        }

        private static void StyleLoadButton(Button button, Vector2 min, Vector2 max, TextAnchor anchor)
        {
            if (button == null) return;
            var rect = (RectTransform)button.transform;
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            Text label = button.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
                label.alignment = anchor;
                label.fontSize = 34;
            }
            HorrorMenuCursor.Attach(button, 26f);
        }

        private void ShowPause()
        {
            SelectSettingsPage(SettingsPage.None);
            if (_titleBackground != null) _titleBackground.SetActive(false);
            SetPanels(_pausePanel);
            _horrorPause?.Refresh();
            string reason = string.Empty;
            bool canSave = _bootstrapper != null && _bootstrapper.CanSaveCurrent(out reason);
            if (_saveButton != null) _saveButton.interactable = canSave;
            if (_availability != null)
                _availability.text = canSave
                    ? L("Bản lưu khi về menu chỉ dùng được một lần.", "The save made when you quit can be used once.")
                    : LocalizeRuntimeMessage(reason, L("Hiện chưa thể lưu ở trạng thái này.", "Saving is unavailable in the current state."));
        }

        public void ShowGameOver(string hint = null)
        {
            _gameOverHint = hint;
            if (_titleBackground != null) _titleBackground.SetActive(false);
            if (_gameOverPanel == null) BuildGameOverPanel();

            string message = string.IsNullOrEmpty(hint) ? string.Empty : L("Gợi ý: ", "Tips: ") + hint;
            Transform panel = _gameOverPanel.transform;
            Text tip = panel.Find("GameOverMessage")?.GetComponent<Text>();
            if (tip != null) tip.text = message;
            SetPanels(_gameOverPanel);
            Button retry = RefreshRetryButton();

            if (EventSystem.current != null)
            {
                string focus = retry != null && retry.interactable ? "GameOverRetry" : "GameOverReturn";
                foreach (Button button in _gameOverPanel.GetComponentsInChildren<Button>())
                {
                    if (button.name != focus) continue;
                    EventSystem.current.SetSelectedGameObject(button.gameObject);
                    break;
                }
            }
        }

        /// <summary>
        /// Game Over's "play again" button, made from the return button and placed above it: it loads the latest
        /// checkpoint of the day (the shift start, else the start of the day). Hidden when there is none.
        /// </summary>
        private Button RefreshRetryButton()
        {
            if (_gameOverPanel == null) return null;
            Button back = FindButtonIn(_gameOverPanel.transform, "GameOverReturn");
            if (back == null) return null;
            Button retry = FindButtonIn(_gameOverPanel.transform, "GameOverRetry");
            if (retry == null)
            {
                retry = Instantiate(back, back.transform.parent, false);
                retry.name = "GameOverRetry";
                retry.onClick = new Button.ButtonClickedEvent();
                // The copied hover triggers have lost their code listeners; BindButton adds fresh ones.
                if (retry.TryGetComponent(out EventTrigger copiedTrigger)) DestroyImmediate(copiedTrigger);
                var from = (RectTransform)back.transform;
                var to = (RectTransform)retry.transform;
                to.anchoredPosition = from.anchoredPosition + new Vector2(0f, from.rect.height + 18f);
                BindButton(retry, () => _bootstrapper?.RetryFromCheckpoint());
            }
            bool can = _bootstrapper != null && _bootstrapper.TryGetRetryPoint(out _);
            retry.gameObject.SetActive(can);
            Text label = retry.GetComponentInChildren<Text>(true);
            if (label != null)
                label.text = L("Chơi lại từ ", "Play again from ") + CheckpointName();
            return can ? retry : null;
        }

        private static Button FindButtonIn(Transform root, string name)
        {
            foreach (Button button in root.GetComponentsInChildren<Button>(true))
                if (button.name == name) return button;
            return null;
        }

        public void ShowCompletionNotice()
        {
            ShowStatus(L("Đã hoàn thành toàn bộ ca trực. Cảm ơn bạn đã chơi.", "You completed every shift. Thank you for playing."), false);
        }

        public void ShowCheckpointSaveFailure(Action retry, Action returnWithoutSaving)
        {
            Confirm(L("Không thể ghi điểm lưu cho ngày mới. Bạn có thể thử lại hoặc trở về menu mà không lưu.",
                    "The day checkpoint could not be written. Retry or return to the menu without saving."),
                L("Thử lại", "Retry"), retry,
                L("Trở về không lưu", "Return Without Saving"), returnWithoutSaving);
        }

        private void HandleCancel()
        {
            if (FindAnyObjectByType<CampusArrivalCutscene>()?.ConsumesSkipEscape == true) return;
            if (_dialog != null && _dialog.activeSelf)
            {
                Button cancel = _dialog.GetComponent<DialogCancel>().button;
                if (cancel != null) cancel.onClick.Invoke();
                return;
            }
            if (_settingsPanel.activeSelf)
            {
                if (GameObject.Find("Dropdown List") != null)
                {
                    _resolutionDropdown?.Hide();
                    _languageDropdown?.Hide();
                    return;
                }
                CloseSettings();
                return;
            }
            if (_loadPanel.activeSelf) { ShowMain(); return; }
            if (_gameOverPanel != null && _gameOverPanel.activeSelf) return;
            ShopUIController shop = FindAnyObjectByType<ShopUIController>();
            if (shop != null && shop.IsOpen) { shop.CloseForCancel(); return; }
            HandSigilPanel sigil = FindAnyObjectByType<HandSigilPanel>();
            if (sigil != null && sigil.IsOpen) { sigil.CloseForCancel(); return; }
            MissionPreview missionPreview = FindAnyObjectByType<MissionPreview>();
            if (missionPreview != null && missionPreview.IsOpen) { missionPreview.Close(); return; }
            if (_bootstrapper != null && _bootstrapper.IsGameplayActive)
            {
                if (_pausePanel.activeSelf) Resume();
                else if (_bootstrapper.CanPauseGameplay) { _bootstrapper.PauseGameplay(); ShowPause(); }
            }
        }

        private void Confirm(string message, string firstLabel, Action first, string secondLabel, Action second,
            string thirdLabel = null, Action third = null, bool firstInteractable = true)
        {
            if (_dialog != null) Destroy(_dialog);
            _focusBeforeDialog = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            // Same dimmed full-screen backdrop as the settings panel, so menu text behind the dialog cannot bleed through.
            _dialog = Rect("ConfirmationDialog", _canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color32(4, 6, 8, 222));
            GameObject card = Rect("DialogPanel", _dialog.transform, new Vector2(.20f, .23f), new Vector2(.80f, .77f), Vector2.zero, Vector2.zero, new Color32(10, 16, 20, 250));
            Outline frame = card.AddComponent<Outline>();
            frame.effectColor = new Color32(174, 179, 179, 230);
            frame.effectDistance = new Vector2(2, -2);
            Sprite glass = Resources.Load<Sprite>("UI/Worn Glass");
            if (glass != null)
            {
                // Grain only: the glass sprite is mostly transparent, so it sits on top of the opaque card.
                Image grain = Rect("DialogGlass", card.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.white).GetComponent<Image>();
                grain.sprite = glass;
                grain.raycastTarget = false;
            }
            AddText(card.transform, "DialogTitle", L("XÁC NHẬN", "CONFIRM"), SettingsHeadingSize, new Color32(176, 31, 35, 255),
                new Vector2(.08f, .72f), new Vector2(.92f, .89f), TextAnchor.MiddleCenter, FontStyle.Normal);
            AddText(card.transform, "DialogMessage", message, SettingsValueSize, PrimaryText,
                new Vector2(.08f, .36f), new Vector2(.92f, .68f), TextAnchor.MiddleLeft, FontStyle.Normal);
            GameObject row = Rect("DialogButtons", card.transform, new Vector2(.05f, .08f), new Vector2(.95f, .28f), Vector2.zero, Vector2.zero, Color.clear);
            int count = thirdLabel == null ? 2 : 3;
            float width = .94f / count;
            Button firstButton = AddButton(row.transform, firstLabel, new Vector2(.03f, 0), new Vector2(.03f + width, 1), Vector2.zero, Vector2.zero, () => { HideDialog(); first?.Invoke(); });
            firstButton.interactable = firstInteractable;
            Button secondButton = AddButton(row.transform, secondLabel, new Vector2(.03f + width, 0), new Vector2(.03f + width * 2, 1), Vector2.zero, Vector2.zero, () => { HideDialog(); second?.Invoke(); });
            Button cancel = null;
            if (thirdLabel != null)
                cancel = AddButton(row.transform, thirdLabel, new Vector2(.03f + width * 2, 0), new Vector2(.97f, 1), Vector2.zero, Vector2.zero, () => { HideDialog(); third?.Invoke(); });
            else cancel = secondButton;
            foreach (Button button in row.GetComponentsInChildren<Button>(true))
                StyleSettingsAction(button);
            _dialog.AddComponent<DialogCancel>().button = cancel;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(firstButton.gameObject);
        }

        private void HideDialog()
        {
            if (_dialog != null) Destroy(_dialog);
            _dialog = null;
            if (EventSystem.current != null && _focusBeforeDialog != null && _focusBeforeDialog.activeInHierarchy)
                EventSystem.current.SetSelectedGameObject(_focusBeforeDialog);
            _focusBeforeDialog = null;
        }

        private void PopulateResolutions(Dropdown dropdown)
        {
            Resolution? selected = _settingsEditing && _draftResolution >= 0 && _draftResolution < _resolutions.Count
                ? _resolutions[_draftResolution] : (Resolution?)null;
            _resolutions.Clear();
            foreach (Resolution resolution in Screen.resolutions)
            {
                bool exists = _resolutions.Exists(item => item.width == resolution.width && item.height == resolution.height);
                if (!exists) _resolutions.Add(resolution);
            }
            if (_resolutions.Count == 0) _resolutions.Add(Screen.currentResolution);
            // Windowed/borderless rendering supports lower sizes even when the monitor reports one mode.
            int maxWidth = Mathf.Max(Screen.currentResolution.width, Screen.width);
            int maxHeight = Mathf.Max(Screen.currentResolution.height, Screen.height);
            int[,] common = { { 640, 480 }, { 800, 600 }, { 1024, 768 }, { 1280, 720 }, { 1366, 768 }, { 1600, 900 }, { 1920, 1080 }, { 2560, 1440 }, { 3840, 2160 } };
            if (Screen.fullScreenMode != FullScreenMode.ExclusiveFullScreen || Application.isEditor)
                for (int i = 0; i < common.GetLength(0); i++)
                    if (common[i, 0] <= maxWidth && common[i, 1] <= maxHeight) AddResolution(common[i, 0], common[i, 1]);
            AddResolution(Screen.width, Screen.height);
            _resolutions.Sort((a, b) => a.width != b.width ? a.width.CompareTo(b.width) : a.height.CompareTo(b.height));
            dropdown.options.Clear();
            for (int i = 0; i < _resolutions.Count; i++)
                dropdown.options.Add(new Dropdown.OptionData(_resolutions[i].width + " × " + _resolutions[i].height));
            int current = selected.HasValue ? _resolutions.FindIndex(item => item.width == selected.Value.width && item.height == selected.Value.height) : FindCurrentResolution();
            _draftResolution = Mathf.Max(0, current);
            dropdown.SetValueWithoutNotify(_draftResolution);
            dropdown.RefreshShownValue();
            dropdown.onValueChanged.AddListener(index => _draftResolution = index);
        }

        private void AddResolution(int width, int height)
        {
            if (width > 0 && height > 0 && !_resolutions.Exists(r => r.width == width && r.height == height))
                _resolutions.Add(new Resolution { width = width, height = height });
        }

        private void StartResolutionConfirmation()
        {
            if (_resolutions.Count == 0) return;
            Resolution target = _resolutions[Mathf.Clamp(_draftResolution, 0, _resolutions.Count - 1)];
            SettingsResolution.Set(target.width, target.height);
            _resolutionConfirmationPending = true;
            if (_resolutionTimer != null) StopCoroutine(_resolutionTimer);
            _resolutionTimer = StartCoroutine(ConfirmResolution(target.width, target.height));
        }

        private IEnumerator ConfirmResolution(int width, int height)
        {
            yield return null;
            // Both the native player and Editor Game View resize asynchronously.
            float resizeDeadline = Time.realtimeSinceStartup + 3f;
            while ((Screen.width != width || Screen.height != height) && Time.realtimeSinceStartup < resizeDeadline)
                yield return null;
            if (Screen.width != width || Screen.height != height)
            {
                RevertResolution();
                ShowStatus(L("Độ phân giải này không được hỗ trợ.", "That resolution is not supported."), true);
                _resolutionTimer = null;
                yield break;
            }
            float remaining = 15f;
            Confirm(L("Giữ độ phân giải này? Tự hoàn tác sau 15 giây.", "Keep this resolution? It will revert in 15 seconds."),
                L("Giữ", "Keep"), () => { _resolutionConfirmationPending = false; CommitSettings(); if (_settingsFromPause) ShowPause(); else ShowMain(); }, L("Hoàn tác", "Revert"), RevertResolution);
            while (_dialog != null && remaining > 0f)
            {
                remaining -= Time.unscaledDeltaTime;
                yield return null;
            }
            if (_dialog != null) { HideDialog(); RevertResolution(); }
            _resolutionTimer = null;
        }

        private void RevertResolution()
        {
            _resolutionConfirmationPending = false;
            SettingsResolution.Set(_previousWidth, _previousHeight);
            _draftResolution = _resolutions.FindIndex(r => r.width == _previousWidth && r.height == _previousHeight);
            if (_resolutionDropdown != null) _resolutionDropdown.SetValueWithoutNotify(Mathf.Max(0, _draftResolution));
        }

        private int FindCurrentResolution()
        {
            int index = _resolutions.FindIndex(item => item.width == Screen.width && item.height == Screen.height);
            return Mathf.Max(0, index);
        }

        private void ShowStatus(string message, bool error)
        {
            if (_status == null) return;
            _status.text = message;
            _status.color = error ? ErrorText : SecondaryText;
        }

        private void SetStatus(string message)
        {
            string localized = LocalizeRuntimeMessage(message, message);
            if (_availability != null) _availability.text = localized;
            else ShowStatus(localized, true);
        }

        private string LocalizeRuntimeMessage(string message, string fallback)
        {
            if (string.IsNullOrWhiteSpace(message)) return fallback;
            switch (message)
            {
                case "Player data manager is unavailable.": return L("Không tìm thấy bộ quản lý dữ liệu trò chơi.", "Player data manager is unavailable.");
                case "The gameplay save bridge is unavailable.": return L("Hệ thống lưu dữ liệu màn chơi chưa sẵn sàng.", "The gameplay save bridge is unavailable.");
                case "Could not write a new save.": return L("Không thể tạo bản lưu mới.", "Could not write a new save.");
                case "The selected save could not be read.": return L("Không thể đọc bản lưu đã chọn.", "The selected save could not be read.");
                case "The save could not be written.": return L("Không thể ghi bản lưu.", "The save could not be written.");
                case "Saving is only available during gameplay.": return L("Chỉ có thể lưu khi đang chơi.", "Saving is only available during gameplay.");
                case "Saving is unavailable during this shift transition.": return L("Không thể lưu khi ca trực đang chuyển trạng thái.", "Saving is unavailable during this shift transition.");
                case "The next day is loading. Wait for the transition to finish.": return L("Đang chuyển sang ngày tiếp theo. Hãy chờ hoàn tất.", "The next day is loading. Wait for the transition to finish.");
                case "Saving is unavailable during a faint or Game Over sequence.": return L("Không thể lưu khi nhân vật đang ngất hoặc ở màn hình kết thúc.", "Saving is unavailable during a faint or Game Over sequence.");
                case "Saving is unavailable during a jumpscare.": return L("Không thể lưu trong lúc jumpscare.", "Saving is unavailable during a jumpscare.");
                case "Saving is unavailable while an abnormal event is active or resetting.": return L("Không thể lưu khi sự kiện bất thường đang diễn ra hoặc kết thúc.", "Saving is unavailable while an abnormal event is active or resetting.");
                case "Saving is unavailable while an interaction is resolving.": return L("Không thể lưu khi tương tác đang được xử lý.", "Saving is unavailable while an interaction is resolving.");
                case "Finish or cancel the current interaction before saving.": return L("Hãy hoàn tất hoặc hủy tương tác hiện tại trước khi lưu.", "Finish or cancel the current interaction before saving.");
                case "A gameplay system required for a complete save is unavailable.": return L("Một hệ thống cần thiết để lưu đầy đủ hiện chưa sẵn sàng.", "A gameplay system required for a complete save is unavailable.");
                case "The save is missing required gameplay state.": return L("Bản lưu thiếu trạng thái cần thiết của màn chơi.", "The save is missing required gameplay state.");
                case "The saved gameplay state is invalid or does not match this scene.": return L("Dữ liệu màn chơi không hợp lệ hoặc không khớp với cảnh hiện tại.", "The saved gameplay state is invalid or does not match this scene.");
                case "The saved world state does not match this scene.": return L("Dữ liệu thế giới không khớp với cảnh hiện tại.", "The saved world state does not match this scene.");
                case "This run is already completed and cannot be resumed.": return L("Ca trực này đã hoàn thành và không thể tiếp tục tải.", "This run is already completed and cannot be resumed.");
                default: return fallback;
            }
        }

        private void HideHUDForSettings(bool hidden)
        {
            if (hidden && _settingsHiddenHUD.Count == 0)
            {
                foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (canvas.name == "HUD" || canvas.name == "TimerUI")
                    {
                        _settingsHiddenHUD.Add(canvas);
                        _settingsHUDStates.Add(canvas.enabled);
                        canvas.enabled = false;
                    }
            }
            else if (!hidden)
            {
                for (int i = 0; i < _settingsHiddenHUD.Count; i++)
                    if (_settingsHiddenHUD[i] != null) _settingsHiddenHUD[i].enabled = _settingsHUDStates[i];
                _settingsHiddenHUD.Clear();
                _settingsHUDStates.Clear();
            }
        }

        private void SetPanels(GameObject active)
        {
            HideHUDForSettings(active != null && active == _settingsPanel);
            if (_mainPanel != null) _mainPanel.SetActive(_mainPanel == active);
            if (_loadPanel != null) _loadPanel.SetActive(_loadPanel == active);
            if (_settingsPanel != null) _settingsPanel.SetActive(_settingsPanel == active);
            if (_pausePanel != null) _pausePanel.SetActive(_pausePanel == active);
            if (_gameOverPanel != null) _gameOverPanel.SetActive(_gameOverPanel == active);
            _view?.BackgroundPresenter?.SetMenuVisible(active == _mainPanel);
            _bootstrapper?.SetMenuAtmosphereVisible(active == _mainPanel, _view?.Find<Image>("NightShade"));
            _pointerHoverSelectable = null;
            if (EventSystem.current == null) return;
            Button focus = active == _mainPanel ? _mainNewGameButton :
                active == _loadPanel ? (_loadButton != null && _loadButton.interactable ? _loadButton : _loadBackButton) :
                active == _settingsPanel ? _settingsBackButton :
                active == _pausePanel ? _pauseResumeButton : null;
            EventSystem.current.SetSelectedGameObject(focus != null ? focus.gameObject : null);
        }

        private void ApplySavedResolution()
        {
            int width = PlayerPrefs.GetInt("NSJ.Settings.ResolutionWidth", 0);
            int height = PlayerPrefs.GetInt("NSJ.Settings.ResolutionHeight", 0);
            if (width <= 0 || height <= 0 || (Screen.width == width && Screen.height == height)) return;
            bool supported = false;
            foreach (Resolution resolution in Screen.resolutions)
            {
                if (resolution.width == width && resolution.height == height)
                {
                    supported = true;
                    break;
                }
            }
            supported |= Screen.fullScreenMode != FullScreenMode.ExclusiveFullScreen && width <= Screen.currentResolution.width && height <= Screen.currentResolution.height;
            if (supported) SettingsResolution.Set(width, height);
        }

        private static GameObject Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 position, Vector2 size, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            Image image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = color.a > 0.01f;
            return go;
        }

        private Text AddText(Transform parent, string name, string value, int size, Color color,
            Vector2 anchorMin, Vector2 anchorMax, TextAnchor alignment, FontStyle style = FontStyle.Normal)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin; rect.anchorMax = anchorMax; rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            Text text = go.GetComponent<Text>();
            bool heading = name == "Header" || name.EndsWith("Title", StringComparison.Ordinal) ||
                name.EndsWith("Label", StringComparison.Ordinal) || name.EndsWith("Section", StringComparison.Ordinal) ||
                parent.GetComponent<Button>() != null;
            text.font = heading && _headingFont != null ? _headingFont :
                _menuFont != null ? _menuFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.text = value; text.fontSize = size; text.color = color; text.alignment = alignment;
            text.fontStyle = style;
            text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow; text.raycastTarget = false;
            AddMenuTextShadow(text);
            return text;
        }

        private static void StyleMenuLabel(Text text)
        {
            text.fontSize = Mathf.RoundToInt(text.fontSize * .86f);
            if (text.resizeTextForBestFit)
            {
                text.resizeTextMaxSize = Mathf.Max(1, Mathf.RoundToInt(text.resizeTextMaxSize * .86f));
                text.resizeTextMinSize = Mathf.Min(text.resizeTextMinSize, text.resizeTextMaxSize);
            }

            AddMenuTextShadow(text);
        }

        private static void AddMenuTextShadow(Text text)
        {
            foreach (var effect in text.GetComponents<Shadow>())
                if (effect is not Outline) return;

            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0.065f, 0.025f, 0.018f, .85f);
            shadow.effectDistance = new Vector2(2f, -3f);
        }

        private Button AddButton(Transform parent, string label, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 position, Vector2 size, Action onClick)
        {
            Button prefab = _view != null ? _view.InsetButtonPrefab : null;
            GameObject go = prefab != null
                ? Instantiate(prefab.gameObject, parent, false)
                : new GameObject("MenuButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.name = "MenuButton";
            if (go.transform.parent != parent) go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin; rect.anchorMax = anchorMax; rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position; rect.sizeDelta = size;
            Image image = go.GetComponent<Image>();
            Button button = go.GetComponent<Button>();
            if (button == null) button = go.AddComponent<Button>();
            if (button.targetGraphic == null && image != null) button.targetGraphic = image;
            Text text = go.GetComponentInChildren<Text>(true);
            if (text == null) text = AddText(go.transform, "Label", label, 20, PrimaryText,
                new Vector2(.055f, 0), new Vector2(.96f, 1), TextAnchor.MiddleLeft, FontStyle.Normal);
            else
            {
                text.text = label.ToUpperInvariant();
                if (_headingFont != null) text.font = _headingFont;
                text.color = PrimaryText;
                text.alignment = TextAnchor.MiddleLeft;
                text.fontSize = 56;
                RectTransform labelRect = text.rectTransform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = new Vector2(18, 0);
                labelRect.offsetMax = new Vector2(-14, 0);
                StyleMenuLabel(text);
            }
            FitButtonLabel(text);
            StyleButton(button);
            BindButton(button, onClick);
            return button;
        }

        private static void StyleButton(Button button)
        {
            if (button == null) return;
            Image surface = button.transform.Find("Surface")?.GetComponent<Image>() ?? (button.targetGraphic as Image);
            if (surface == null) return;

            surface.sprite = null;
            surface.overrideSprite = null;
            surface.type = Image.Type.Simple;
            surface.color = Color.white;
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1, 1, 1, 0);
            colors.highlightedColor = colors.selectedColor = new Color32(139, 16, 18, 230);
            colors.pressedColor = new Color32(90, 8, 10, 255);
            colors.disabledColor = new Color(1, 1, 1, 0);
            colors.fadeDuration = 0f;
            button.colors = colors;
        }

        private Slider AddSlider(Transform parent, Vector2 min, Vector2 max, float lower, float upper, float value, bool whole)
        {
            GameObject root = Rect("Slider", parent, min, max, Vector2.zero, Vector2.zero, new Color32(8, 13, 16, 255));
            Slider slider = root.AddComponent<Slider>();
            slider.minValue = lower; slider.maxValue = upper; slider.wholeNumbers = whole;
            GameObject fill = Rect("Fill", root.transform, new Vector2(0, .35f), new Vector2(1, .65f), Vector2.zero, Vector2.zero, Gold);
            slider.fillRect = (RectTransform)fill.transform;
            GameObject handle = Rect("Handle", root.transform, new Vector2(0, .1f), new Vector2(0, .9f), Vector2.zero, new Vector2(18, 0), PrimaryText);
            slider.handleRect = (RectTransform)handle.transform; slider.targetGraphic = handle.GetComponent<Image>();
            slider.SetValueWithoutNotify(value);
            return slider;
        }

        private Dropdown AddDropdown(Transform parent, Vector2 min, Vector2 max)
        {
            GameObject root = Rect("Dropdown", parent, min, max, Vector2.zero, Vector2.zero, ButtonColor);
            Dropdown dropdown = root.AddComponent<Dropdown>();
            dropdown.targetGraphic = root.GetComponent<Image>();
            Text caption = AddText(root.transform, "Caption", string.Empty, 17, PrimaryText, new Vector2(.05f, 0), new Vector2(.92f, 1), TextAnchor.MiddleLeft);
            GameObject arrow = Rect("Arrow", root.transform, new Vector2(.89f, .18f), new Vector2(.96f, .82f), Vector2.zero, Vector2.zero, Color.white);
            arrow.GetComponent<Image>().raycastTarget = false;
            GameObject template = Rect("Template", root.transform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, -4), new Vector2(0, 220), PanelColor);
            RectTransformOf(template).pivot = new Vector2(.5f, 1f);
            ScrollRect scroll = template.AddComponent<ScrollRect>();
            GameObject viewport = Rect("Viewport", template.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, PanelColor);
            viewport.AddComponent<RectMask2D>();
            GameObject content = Rect("Content", viewport.transform, new Vector2(0, 1), new Vector2(1, 1), Vector2.zero, new Vector2(0, 42), Color.clear);
            RectTransformOf(content).pivot = new Vector2(.5f, 1);
            content.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
            // Dropdown.Show owns content sizing and item positioning; a LayoutGroup would override it.
            GameObject item = Rect("Item", content.transform, new Vector2(0, .5f), new Vector2(1, .5f), Vector2.zero, new Vector2(0, 42), ButtonColor);
            Toggle toggle = item.AddComponent<Toggle>(); toggle.targetGraphic = item.GetComponent<Image>();
            ColorBlock colors = toggle.colors;
            colors.highlightedColor = new Color(.35f, .42f, .46f);
            colors.selectedColor = colors.highlightedColor;
            toggle.colors = colors;
            Text itemText = AddText(item.transform, "Item Label", string.Empty, 17, PrimaryText, new Vector2(.06f, 0), Vector2.one, TextAnchor.MiddleLeft);
            template.SetActive(false);
            scroll.viewport = viewport.GetComponent<RectTransform>(); scroll.content = content.GetComponent<RectTransform>(); scroll.horizontal = false;
            scroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            GameObject scrollbarObject = Rect("Scrollbar", template.transform, new Vector2(.965f, .02f), new Vector2(.995f, .98f), Vector2.zero, Vector2.zero, Color.white);
            Scrollbar scrollbar = scrollbarObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            GameObject handleArea = Rect("Sliding Area", scrollbarObject.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            GameObject scrollbarHandle = Rect("Handle", handleArea.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.white);
            scrollbar.handleRect = (RectTransform)scrollbarHandle.transform;
            scrollbar.targetGraphic = scrollbarHandle.GetComponent<Image>();
            scrollbar.value = 1f;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            scroll.verticalScrollbarSpacing = 2f;
            dropdown.captionText = caption; dropdown.template = template.GetComponent<RectTransform>(); dropdown.itemText = itemText;
            // Options contain text only. Assigning the row background as itemImage turns it white.
            dropdown.itemImage = null;
            dropdown.options = new List<Dropdown.OptionData>();
            return dropdown;
        }

        private static RectTransform RectTransformOf(GameObject go) => (RectTransform)go.transform;

        private sealed class DialogCancel : MonoBehaviour
        {
            public Button button;
        }
    }
}
