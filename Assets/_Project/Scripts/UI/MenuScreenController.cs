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
        private Button _saveButton, _saveGameButton;
        /// <summary>The slot screen is open to save into a player slot (from the pause menu), not to load.</summary>
        private bool _slotsForSaving;
        private SaveSlotInfo[] _slotLayout;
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
            // "Snatcher hunts" is no longer a player setting: an old saved OFF must not keep it out of the game.
            PlayerPrefs.DeleteKey(NightShiftJanitor.Gameplay.GameplayOptions.SnatcherKey);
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
            // Saving into a slot is opened from the pause menu (gameplay): rebuild it there, not on the title screen.
            bool saving = load && _slotsForSaving;
            bool gameOver = _gameOverPanel != null && _gameOverPanel.activeSelf;
            bool visible = load || gameOver || (_mainPanel != null && _mainPanel.activeSelf) ||
                (_pausePanel != null && _pausePanel.activeSelf) || (_settingsPanel != null && _settingsPanel.activeSelf);
            if (!visible) { BuildHiddenLanguage(); return; }
            RebuildKeepingMode(load ? saving : null);
            if (load) OpenSlots(saving);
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
            // A new view has the game-over buttons back at their authored place.
            _gameOverButtonsLowered = false;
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
            // hidden test panel: hold the SETTINGS title for three seconds
            if (_settingsPanel != null)
                AdminPanel.AttachTrigger(_settingsPanel.transform.Find("Header")?.gameObject, () =>
                {
                    if (_settingsPanel.activeSelf) DiscardSettings();
                    if (_bootstrapper != null && _bootstrapper.IsGameplayPaused) Resume();
                });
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

            // "Lưu trò chơi" (save into one of the three player slots) is made from the "Lưu và thoát" button.
            _saveGameButton = Instantiate(_saveButton, _saveButton.transform.parent);
            _saveGameButton.name = "PauseSaveGame";
            _saveGameButton.onClick = new Button.ButtonClickedEvent();
            if (_saveGameButton.TryGetComponent(out EventTrigger copiedTrigger)) DestroyImmediate(copiedTrigger);
            BindButton(_saveGameButton, OpenSaveSlots);

            BindStaticButtons();
            BindSettingsControls();
            LayoutSettings();
            LayoutMainMenuButtons();
            RefreshLocalizedTexts();
            _horrorPause = new HorrorPauseView(_pausePanel, _pauseCard, _availability,
                _pauseResumeButton, _saveGameButton, FindButton("PauseSettings"), _saveButton, FindButton("PauseReturn"));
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
            BindButton(_loadBackButton, CloseSlots);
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
            SetText("LoadGamePanel/Header", _slotsForSaving ? L("LƯU TRÒ CHƠI", "SAVE GAME") : L("TẢI TRÒ CHƠI", "LOAD GAME"));
            SetButtonLabel("LoadSelected", _slotsForSaving ? L("Ghi vào băng đã chọn", "Record on Selected Tape") : L("Phát băng đã chọn", "Play Selected Tape"));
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
            SetText("SettingsPanel/GameplayPage/LanguageLabel", L("Ngôn ngữ", "Language"));
            SetText("SettingsPanel/DisplayPage/BrightnessLabel", L("\u0110\u1ed9 s\u00e1ng", "Brightness"));
            SetText("SettingsPanel/AudioPage/AudioNote", L("MỨC ÂM LƯỢNG ĐƯỢC LƯU KHI ÁP DỤNG", "VOLUME IS SAVED WHEN APPLIED"));
            SetButtonLabel("SettingsDefaults", L("Mặc định", "Defaults"));
            SetButtonLabel("SettingsApply", L("Áp dụng", "Apply"));
            SetButtonLabel("SettingsBack", L("Quay lại", "Back"));
            SetText("PauseMenu/PausePanel/Header", L("TẠM DỪNG", "PAUSED"));
            SetButtonLabel("PauseResume", L("Tiếp tục", "Resume"));
            SetButtonLabel("PauseSettings", L("Cài đặt", "Settings"));
            SetButtonLabel("PauseSaveGame", L("Lưu trò chơi", "Save Game"));
            SetButtonLabel("PauseSave", L("Lưu và thoát", "Save & Quit"));
            SetButtonLabel("PauseReturn", L("Về màn hình chính", "Quit to Main Menu"));
            SetText("GameOverMenu/GameOverTitle", L("CA TRỰC KẾT THÚC", "SHIFT OVER"));
            SetText("GameOverMenu/GameOverMessage", string.Empty);
            SetButtonLabel("GameOverReturn", L("Về màn hình chính", "Quit to Main Menu"));
            RefreshRetryButton();
            RefreshSettingsOptions();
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

        /// <summary>One line, shrunk only as far as needed; refits itself after later styling or text changes.</summary>
        private static void FitButtonLabel(Text label) => MenuLabelFit.Attach(label);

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
                PreviewLanguage(value);
            });
        }

        private Coroutine _languagePreview;

        /// <summary>
        /// The language change rebuilds the whole menu, so it must not run inside the dropdown's own callback (the
        /// dropdown would be destroyed mid-event): apply it on the next frame, then give focus back to the new
        /// language dropdown for keyboard / gamepad users.
        /// </summary>
        private void PreviewLanguage(int value)
        {
            if (_languagePreview != null) StopCoroutine(_languagePreview);
            _languagePreview = StartCoroutine(PreviewLanguageNextFrame(value));
        }

        private IEnumerator PreviewLanguageNextFrame(int value)
        {
            yield return null;
            _languagePreview = null;
            NightShiftJanitor.Localization.GameLocalization.SetLanguage(value);
            if (EventSystem.current != null && _languageDropdown != null && _languageDropdown.gameObject.activeInHierarchy)
                EventSystem.current.SetSelectedGameObject(_languageDropdown.gameObject);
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

        /// <summary>
        /// The four tapes, always all shown: the autosave ("A") and the player slots 01..03; an empty one reads "TRỐNG".
        /// Loading: tapes with a save. Saving (pause menu): the player slots only.
        /// </summary>
        private void RefreshLoadCards()
        {
            if (_loadPanel == null) return;
            Transform container = _loadPanel.transform.Find("SlotsContainer");
            if (container == null) return;
            for (int i = container.childCount - 1; i >= 0; i--)
                Destroy(container.GetChild(i).gameObject);
            _loadCardIds.Clear();
            try { _slotLayout = SaveManager.GetSlotLayout(); }
            catch (Exception exception)
            {
                Debug.LogWarning($"[MenuScreenController] Could not list save slots: {exception.Message}");
                _slotLayout = new SaveSlotInfo[SaveManager.ManualSlotCount + 1];
            }
            _selectedSaveId = DefaultSlotId();
            if (_view == null || _view.SaveSlotTemplate == null)
            {
                Debug.LogError("[MenuScreenController] MenuScreenView is missing its SaveSlotCard prefab.");
                UpdateLoadCardSelection();
                return;
            }

            for (int i = 0; i < _slotLayout.Length; i++)
            {
                SaveSlotInfo slot = _slotLayout[i];
                string id = SlotId(i);
                string title = L("TRỐNG", "EMPTY"), detail = string.Empty, stats = string.Empty;
                string badge = i == 0 ? L("TỰ ĐỘNG LƯU", "AUTOSAVE") : string.Empty;
                if (slot != null)
                {
                    // Cassette label: "NGÀY 03 · ĐẦU NGÀY", "NGÀY 03 · VÀO CA 22:00" or "NGÀY 03 · 00:13".
                    string when = !slot.HasResumeState ? L("ĐẦU NGÀY", "DAY START")
                        : slot.Kind == SaveKind.ShiftStart ? L("VÀO CA ", "SHIFT START ") + slot.GameTime
                        : slot.GameTime;
                    title = string.Format(L("NGÀY {0:00} · {1}", "DAY {0:00} · {1}"), slot.Day, when);
                    detail = string.Format(L("Lưu lúc {0:dd/MM/yyyy HH:mm}", "Saved {0:yyyy-MM-dd HH:mm}"), slot.SavedAtLocal);
                    stats = string.Format(L("Căng thẳng {0}%", "Stress {0}%"), slot.Stress) + "\n" + HudStyle.Money(slot.Money);
                    if (slot.Completed) badge = L("ĐÃ HOÀN THÀNH", "COMPLETED");
                }

                SaveSlotCardView cardView = Instantiate(_view.SaveSlotTemplate, container, false);
                cardView.gameObject.SetActive(true);
                cardView.gameObject.name = "SaveSlot_" + i;
                RectTransform cardRect = RectTransformOf(cardView.gameObject);
                cardRect.anchorMin = new Vector2(0, 1);
                cardRect.anchorMax = new Vector2(1, 1);
                cardRect.pivot = new Vector2(.5f, 1);
                cardRect.anchoredPosition = new Vector2(0, -i * 166f);
                cardRect.sizeDelta = new Vector2(0, 150);
                cardView.ApplyTapeStyle(i == 0 ? "A" : i.ToString("00"), stats);
                bool usable = CanUseSlot(i);
                cardView.Set(title, badge, detail, usable, id == _selectedSaveId);
                Button card = cardView.Button;
                int index = i;
                BindButton(card, () =>
                {
                    if (!CanUseSlot(index)) return;
                    _selectedSaveId = SlotId(index);
                    UpdateLoadCardSelection();
                });
                _loadCardIds[card] = id;
            }
            UpdateLoadCardSelection();
        }

        private static string SlotId(int slot) => slot == 0 ? SaveManager.AutosaveId : SaveManager.ManualSlotId(slot);

        /// <summary>Loading: a tape with an unfinished save. Saving: a player slot (01..03), empty or not.</summary>
        private bool CanUseSlot(int slot)
        {
            if (_slotLayout == null || slot < 0 || slot >= _slotLayout.Length) return false;
            if (_slotsForSaving) return slot > 0;
            return _slotLayout[slot] != null && !_slotLayout[slot].Completed;
        }

        /// <summary>Loading: the newest save. Saving: the first empty player slot, else slot 01.</summary>
        private string DefaultSlotId()
        {
            if (_slotsForSaving)
            {
                for (int slot = 1; slot < _slotLayout.Length; slot++)
                    if (_slotLayout[slot] == null) return SlotId(slot);
                return SlotId(1);
            }
            int newest = -1;
            for (int slot = 0; slot < _slotLayout.Length; slot++)
                if (CanUseSlot(slot) && (newest < 0 || _slotLayout[slot].SavedAtUtcTicks > _slotLayout[newest].SavedAtUtcTicks))
                    newest = slot;
            return newest >= 0 ? SlotId(newest) : null;
        }

        private void UpdateLoadCardSelection()
        {
            foreach (KeyValuePair<Button, string> pair in _loadCardIds)
            {
                if (pair.Key == null) continue;
                SaveSlotCardView card = pair.Key.GetComponent<SaveSlotCardView>();
                if (card != null) card.SetSelected(pair.Value == _selectedSaveId);
            }
            if (_loadButton != null)
                _loadButton.interactable = !string.IsNullOrEmpty(_selectedSaveId) && CanUseSlot(SaveManager.SlotOf(_selectedSaveId));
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
                PreviewLanguage(value);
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
            _saveButton = AddButton(_pauseCard.transform, L("Lưu và thoát", "Save & Quit"), new Vector2(.12f, .36f), new Vector2(.88f, .47f), Vector2.zero, Vector2.zero, SaveAndQuit);
            _saveButton.name = "PauseSave";
            AddButton(_pauseCard.transform, L("Về màn hình chính", "Quit to Main Menu"), new Vector2(.12f, .22f), new Vector2(.88f, .33f), Vector2.zero, Vector2.zero, ConfirmReturn).name = "PauseReturn";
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
            AddButton(_gameOverPanel.transform, L("Về màn hình chính", "Quit to Main Menu"), new Vector2(.36f, .30f), new Vector2(.64f, .40f), Vector2.zero, Vector2.zero,
                () => _bootstrapper?.ReturnToMenu()).name = "GameOverReturn";
        }

        private GameObject Panel(string name)
        {
            Transform parent = _designRoot != null ? _designRoot : _canvasRoot.transform;
            GameObject panel = Rect(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, PanelColor);
            return panel;
        }

        private void RebuildKeepingMode(bool? pauseMode = null)
        {
            bool wasPause = pauseMode ?? (_pausePanel != null && _pausePanel.activeSelf);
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
            _slotsForSaving = false;
            SetPanels(_mainPanel);
            RefreshLoadCards();
            ShowStatus(string.Empty, false);
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchUIActionMap();
        }

        private void OpenLoad() => OpenSlots(false);

        /// <summary>Pause menu "Lưu trò chơi": the same four tapes, to record on a player slot.</summary>
        private void OpenSaveSlots() => OpenSlots(true);

        private void OpenSlots(bool saving)
        {
            _slotsForSaving = saving;
            SetText("LoadGamePanel/Header", saving ? L("LƯU TRÒ CHƠI", "SAVE GAME") : L("TẢI TRÒ CHƠI", "LOAD GAME"));
            SetButtonLabel("LoadSelected", saving ? L("Ghi vào băng đã chọn", "Record on Selected Tape") : L("Phát băng đã chọn", "Play Selected Tape"));
            if (saving && _titleBackground != null) _titleBackground.SetActive(false);
            SetPanels(_loadPanel);
            RefreshLoadCards();
            ShowStatus(string.Empty, false);
        }

        private void CloseSlots()
        {
            if (_slotsForSaving) ShowPause(); else ShowMain();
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
            _committedCurvature = _draftCurvature = DisplayCurvature.UserValue;
            _committedVhs = _draftVhs = DisplayVhs.Strength;
            LoadAudioDrafts();
            _draftBrightness = _committedBrightness;
            _draftSensitivity = _committedSensitivity;
            _draftVolume = _committedVolume;
            _draftBrightness = _committedBrightness;
            _draftLanguage = _committedLanguage;
            LoadSettingsOptions();
            RefreshSettingsOptions();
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
                   Mathf.Abs(_draftVhs - _committedVhs) > .01f || AudioDirty() ||
                   Mathf.Abs(_draftSensitivity - _committedSensitivity) > .001f ||
                   Mathf.Abs(_draftVolume - _committedVolume) > .1f || _draftLanguage != _committedLanguage ||
                   SettingsOptionsDirty() ||
                   (_resolutions.Count > 0 && _draftResolution >= 0 && _draftResolution < _resolutions.Count &&
                    (_resolutions[_draftResolution].width != _previousWidth || _resolutions[_draftResolution].height != _previousHeight));
        }

        private void CancelLanguagePreview()
        {
            if (_languagePreview != null) StopCoroutine(_languagePreview);
            _languagePreview = null;
        }

        private void DiscardSettings()
        {
            CancelLanguagePreview();
            _draftSensitivity = _committedSensitivity;
            _draftVolume = _committedVolume;
            _draftBrightness = _committedBrightness;
            _draftCurvature = _committedCurvature;
            _draftVhs = _committedVhs;
            _draftLanguage = _committedLanguage;
            DiscardSettingsOptions();
            _settingsEditing = false;
            NightShiftJanitor.Localization.GameLocalization.SetLanguage(_committedLanguage);
            AudioListener.volume = _committedVolume / 100f;
            ApplyAudio(_committedAudio, false);
            System.Array.Copy(_committedAudio, _draftAudio, _draftAudio.Length);
            DisplayBrightness.Set(_committedBrightness);
            DisplayCurvature.Set(_committedCurvature);
            DisplayVhs.Strength = _committedVhs;
            if (PlayerLook.Instance != null) PlayerLook.Instance.SetSensitivityMultiplier(_committedSensitivity);
            RebuildKeepingMode();
            if (_settingsFromPause) ShowPause(); else ShowMain();
        }

        private void BeginNewGame()
        {
            Confirm(L("Bắt đầu trò chơi mới? Bản tự động lưu sẽ bị ghi đè.",
                "Start a new game? The autosave will be overwritten."),
                L("Bắt đầu", "Start"), () =>
                {
                    string error = null;
                    if (_bootstrapper != null && _bootstrapper.BeginNewGame(out error))
                    {
                        SetPanels(null);
                        ShowStatus(string.Empty, false);
                    }
            else ShowStatus(LocalizeRuntimeMessage(error, L("Chưa bắt đầu được trò chơi, hãy thử lại.", "The game couldn't start. Please try again.")), true);
                }, L("Hủy", "Cancel"), null);
        }

        private void LoadSelected()
        {
            if (string.IsNullOrEmpty(_selectedSaveId)) return;
            int slot = SaveManager.SlotOf(_selectedSaveId);
            if (!CanUseSlot(slot)) return;
            if (_slotsForSaving)
            {
                if (_slotLayout[slot] == null) { SaveSelectedSlot(slot); return; }
                Confirm(string.Format(L("Ghi đè băng {0:00}?", "Record over tape {0:00}?"), slot),
                    L("Ghi đè", "Overwrite"), () => SaveSelectedSlot(slot),
                    L("Hủy", "Cancel"), () => SetPanels(_loadPanel));
                return;
            }
            string error = null;
            bool dayStartAvailable = false;
            string saveId = _selectedSaveId;
            if (_bootstrapper != null && _bootstrapper.LoadGame(saveId, out error, out dayStartAvailable))
            {
                SetPanels(null);
                ShowStatus(string.Empty, false);
            }
            else if (dayStartAvailable)
            {
                // The game changed too much since this tape was recorded to put the player back where they were.
                int day = _slotLayout[slot] != null ? _slotLayout[slot].Day : 1;
                Confirm(string.Format(L("Không thể tiếp tục băng này đúng chỗ đã lưu.\nChơi lại từ đầu ngày {0:00}? Tiền và mức căng thẳng được giữ nguyên.",
                        "This tape can't be resumed where it was recorded.\nReplay day {0:00} from the start? Money and stress are kept."), day),
                    L("Chơi từ đầu ngày", "Replay day"), () => LoadSelectedAtDayStart(saveId),
                    L("Hủy", "Cancel"), () => SetPanels(_loadPanel));
            }
            else
            {
                RefreshLoadCards();
                ShowStatus(LocalizeRuntimeMessage(error, L("Không mở được bản lưu này. Hãy chọn bản lưu khác.", "This save couldn't be opened. Pick another one.")), true);
            }
        }

        private void LoadSelectedAtDayStart(string saveId)
        {
            string error = null;
            if (_bootstrapper != null && _bootstrapper.LoadGameAtDayStart(saveId, out error))
            {
                SetPanels(null);
                ShowStatus(string.Empty, false);
                return;
            }
            SetPanels(_loadPanel);
            RefreshLoadCards();
            ShowStatus(LocalizeRuntimeMessage(error, L("Không mở được bản lưu này. Hãy chọn bản lưu khác.", "This save couldn't be opened. Pick another one.")), true);
        }

        /// <summary>Records the game on player slot 1..3, then back to the pause menu ("ĐANG LƯU" shows on the HUD).</summary>
        private void SaveSelectedSlot(int slot)
        {
            string error = null;
            if (_bootstrapper != null && _bootstrapper.SaveToSlot(slot, out error))
            {
                ShowPause();
                return;
            }
            SetPanels(_loadPanel);
            RefreshLoadCards();
            ShowStatus(LocalizeRuntimeMessage(error, L("Chưa lưu được, hãy thử lại sau giây lát.", "Couldn't save. Try again in a moment.")), true);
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
            CancelLanguagePreview();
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
            CommitSettingsOptions();
            PlayerPrefs.Save();
            _committedSensitivity = _draftSensitivity;
            _committedVolume = _draftVolume;
            _committedBrightness = _draftBrightness;
            _committedCurvature = _draftCurvature;
            _committedVhs = _draftVhs;
            _committedLanguage = _draftLanguage;
            _settingsEditing = false;
            NightShiftJanitor.Localization.GameLocalization.SetLanguage(_draftLanguage);
            AudioListener.volume = _draftVolume / 100f;
            ApplyAudio(_draftAudio, true);
            System.Array.Copy(_draftAudio, _committedAudio, _committedAudio.Length);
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
            ResetSettingsOptions();
            DisplayBrightness.Set(50f);
            DisplayCurvature.Set(_draftCurvature);
            DisplayVhs.Strength = _draftVhs;
            // Defaults reset gameplay preferences, not the player's chosen language.
            _draftLanguage = Language;
            _draftResolution = _resolutions.FindIndex(r => r.width == Screen.currentResolution.width && r.height == Screen.currentResolution.height);
            if (_draftResolution < 0) _draftResolution = FindCurrentResolution();
            AudioListener.volume = 1f;
            for (int i = 0; i < _draftAudio.Length; i++) _draftAudio[i] = 100f;
            ApplyAudio(_draftAudio, false);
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

        /// <summary>"Về màn hình chính" (Quit to Main Menu): nothing is written. Asks first, like most games.</summary>
        private void ConfirmReturn()
        {
            Confirm(L("Về màn hình chính? Tiến trình chưa lưu sẽ mất.", "Quit to the main menu? Unsaved progress will be lost."),
                L("Thoát", "Quit"), () => _bootstrapper?.ReturnToMenu(),
                L("Hủy", "Cancel"), ShowPause);
        }

        /// <summary>Writes the autosave, then the title screen.</summary>
        private void SaveAndQuit()
        {
            string error = null;
            if (_bootstrapper != null && _bootstrapper.SuspendAndReturnToMenu(out error)) return;
            ShowPause();
            SetStatus(LocalizeRuntimeMessage(error, L("Chưa lưu được, hãy thử lại sau giây lát.", "Couldn't save. Try again in a moment.")));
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
                MenuLabelFit.Attach(label);
            }
            HorrorMenuCursor.Attach(button, 26f);
        }

        private void ShowPause()
        {
            SelectSettingsPage(SettingsPage.None);
            if (_titleBackground != null) _titleBackground.SetActive(false);
            SetPanels(_pausePanel);
            _horrorPause?.Refresh();
            RefreshSaveOption();
        }

        /// <summary>"Lưu trò chơi" and "Lưu và thoát" always work; the line under the options only shows a failed save.</summary>
        private void RefreshSaveOption()
        {
            foreach (Button save in new[] { _saveGameButton, _saveButton })
            {
                if (save == null) continue;
                save.gameObject.SetActive(true);
                save.interactable = _bootstrapper != null;
            }
            if (_availability != null) _availability.text = string.Empty;
            _horrorPause?.LayoutOptions();
        }

        public void ShowGameOver(string hint = null)
        {
            _gameOverHint = hint;
            if (_titleBackground != null) _titleBackground.SetActive(false);
            if (_gameOverPanel == null) BuildGameOverPanel();

            // The hint was worded when the player died: show it in the language selected now.
            string message = string.IsNullOrEmpty(hint) ? string.Empty
                : L("Gợi ý: ", "Tips: ") + NightShiftJanitor.Localization.GameLocalization.Relocalize(hint);
            Transform panel = _gameOverPanel.transform;
            Text tip = panel.Find("GameOverMessage")?.GetComponent<Text>();
            if (tip != null) tip.text = message;
            SetPanels(_gameOverPanel);
            Button retry = RefreshRetryButton();
            KeepButtonsBelowTip(tip, retry);
            var returnButton = panel.Find("GameOverReturn");
            if (returnButton != null)
            {
                foreach (var label in returnButton.GetComponentsInChildren<Text>(true))
                { label.alignment = TextAnchor.MiddleCenter; label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one; label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero; }
                foreach (var label in returnButton.GetComponentsInChildren<TMPro.TMP_Text>(true))
                { label.alignment = TMPro.TextAlignmentOptions.Center; label.margin = Vector4.zero; label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one; label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero; }
            }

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
            {
                label.text = L("Chơi lại", "Retry");
                FitButtonLabel(label);
            }
            return can ? retry : null;
        }

        private bool _gameOverButtonsLowered;

        /// <summary>
        /// "Chơi lại" is stacked above the return button, right where the tip line sits: move both buttons down
        /// until the top one clears the (wrapped) tip with a gap. Done once; the panel is reused.
        /// </summary>
        private void KeepButtonsBelowTip(Text tip, Button retry)
        {
            if (_gameOverButtonsLowered || tip == null || string.IsNullOrEmpty(tip.text)) return;
            Button back = FindButtonIn(_gameOverPanel.transform, "GameOverReturn");
            // Measure against "Chơi lại" even while it is hidden: it may show on a later game over.
            Button top = FindButtonIn(_gameOverPanel.transform, "GameOverRetry") ?? back;
            retry = top != back ? top : retry;
            if (top == null) return;
            Canvas.ForceUpdateCanvases();
            var corners = new Vector3[4];
            RectTransform tipRect = tip.rectTransform;
            tipRect.GetWorldCorners(corners);
            // The text itself may be taller than its box once wrapped: measure its real height.
            float scale = tipRect.lossyScale.y;
            float tipBottom = (corners[0].y + corners[1].y) * 0.5f - tip.preferredHeight * 0.5f * scale;
            ((RectTransform)top.transform).GetWorldCorners(corners);
            float topEdge = corners[1].y;
            float gap = 22f * scale;
            float overlap = topEdge + gap - tipBottom;
            if (overlap <= 0f) return;
            float local = overlap / Mathf.Max(0.0001f, ((RectTransform)top.transform.parent).lossyScale.y);
            foreach (Button button in new[] { retry, back })
                if (button != null) ((RectTransform)button.transform).anchoredPosition -= new Vector2(0f, local);
            _gameOverButtonsLowered = true;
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
            Confirm(L("Chưa lưu được ngày mới. Thử lại, hoặc về màn hình chính và chơi lại ngày này sau.",
                    "The new day couldn't be saved. Try again, or quit to the main menu and replay this day later."),
                L("Thử lại", "Retry"), retry,
                L("Về màn hình chính", "Quit to Main Menu"), returnWithoutSaving);
        }

        private void HandleCancel()
        {
            if (NightShiftJanitor.Core.SceneLookup.Find<CampusArrivalCutscene>()?.ConsumesSkipEscape == true) return;
            if (ControlsTutorialCard.IsOpen) return;
            if (TouchLayoutEditor.IsOpen || GraphicsSettingsPanel.IsOpen) return;   // they close themselves on back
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
            if (_loadPanel.activeSelf) { CloseSlots(); return; }
            if (_gameOverPanel != null && _gameOverPanel.activeSelf) return;
            ShopUIController shop = NightShiftJanitor.Core.SceneLookup.Find<ShopUIController>();
            if (shop != null && shop.IsOpen) { shop.CloseForCancel(); return; }
            HandSigilPanel sigil = NightShiftJanitor.Core.SceneLookup.Find<HandSigilPanel>();
            if (sigil != null && sigil.IsOpen) { sigil.CloseForCancel(); return; }
            MissionPreview missionPreview = NightShiftJanitor.Core.SceneLookup.Find<MissionPreview>();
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

        /// <summary>A short, already player-facing line under the pause options (or in the menu status).</summary>
        private void SetStatus(string message)
        {
            if (_availability != null) _availability.text = message;
            else ShowStatus(message, true);
        }

        /// <summary>
        /// What the player reads when a save, a load or a new game fails: always plain words, never the technical
        /// reason, which goes to the Console for the developers instead.
        /// </summary>
        private string LocalizeRuntimeMessage(string message, string fallback)
        {
            if (string.IsNullOrWhiteSpace(message)) return fallback;
            if (message == "This run is already completed and cannot be resumed.")
                return L("Ca trực này đã kết thúc, không thể chơi tiếp.", "This run is already over and cannot be continued.");
            Debug.LogWarning($"[Save] {message}", this);
            return fallback;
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
            HideHUDForSettings(active != null && (active == _settingsPanel || (active == _loadPanel && _slotsForSaving)));
            if (_mainPanel != null) _mainPanel.SetActive(_mainPanel == active);
            if (_loadPanel != null) _loadPanel.SetActive(_loadPanel == active);
            if (_settingsPanel != null) _settingsPanel.SetActive(_settingsPanel == active);
            if (_pausePanel != null) _pausePanel.SetActive(_pausePanel == active);
            if (_gameOverPanel != null) _gameOverPanel.SetActive(_gameOverPanel == active);
            _view?.BackgroundPresenter?.SetMenuVisible(active == _mainPanel);
            // Keep the low-key title lighting on the title's own sub-screens (settings, load) so they match the menu.
            bool titleScreen = active != null && (active == _mainPanel ||
                (active == _settingsPanel && !_settingsFromPause) || (active == _loadPanel && !_slotsForSaving));
            _bootstrapper?.SetMenuAtmosphereVisible(titleScreen, _view?.Find<Image>("NightShade"));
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
