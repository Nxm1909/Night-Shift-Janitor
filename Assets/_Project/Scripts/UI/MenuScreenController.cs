using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace NightShiftJanitor.UI
{
    /// <summary>Builds the title, load, settings and pause screens for the single gameplay scene.</summary>
    public sealed class MenuScreenController : MonoBehaviour
    {
        private static readonly Color Background = new Color32(8, 16, 20, 255);
        private static readonly Color PanelColor = new Color32(17, 29, 35, 255);
        private static readonly Color ButtonColor = new Color32(20, 32, 39, 255);
        private static readonly Color Gold = new Color32(209, 181, 108, 255);
        private static readonly Color PrimaryText = new Color32(232, 236, 232, 255);
        private static readonly Color SecondaryText = new Color32(164, 176, 180, 255);
        private static readonly Color ErrorText = new Color32(184, 98, 98, 255);

        private DayBootstrapper _bootstrapper;
        private GameObject _canvasRoot;
        private GameObject _titleBackground;
        private GameObject _mainPanel;
        private GameObject _loadPanel;
        private GameObject _settingsPanel;
        private GameObject _pausePanel;
        private GameObject _pauseCard;
        private GameObject _gameOverPanel;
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
        private int _draftLanguage;
        private float _draftSensitivity;
        private float _draftVolume;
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
                _menuMusicSource.loop = true;
                _menuMusicSource.spatialBlend = 0f;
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
                _menuMusicSource.Play();
        }

        public void SetGameplayVisible(bool visible)
        {
            if (visible && _menuMusicSource != null) _menuMusicSource.Stop();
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
            NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshLanguage;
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
            if (gameOver) ShowGameOver();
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
            RectTransform rightPanel = RectTransformOf(Rect("RightPanel", background.transform, Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero, new Color32(10, 22, 28, 255)));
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

            _mainPanel = Rect("MainPanel", _canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            RectTransform logoRect = RectTransformOf(Rect("LogoBlock", _mainPanel.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(96, -76), new Vector2(640, 190), Color.clear));
            logoRect.pivot = new Vector2(0, 1);
            AddText(logoRect, "Logo", "NIGHT SHIFT", 64, PrimaryText, Vector2.zero, Vector2.one, TextAnchor.MiddleLeft, FontStyle.Bold);
            AddText(logoRect, "Subtitle", "JANITOR", 30, Gold, new Vector2(0, .05f), new Vector2(.52f, .42f), TextAnchor.MiddleRight, FontStyle.Bold);
            Rect("LogoUnderline", logoRect, new Vector2(0, .01f), new Vector2(.72f, .025f), Vector2.zero, Vector2.zero, Gold);

            GameObject buttonGroup = Rect("ButtonGroup", _mainPanel.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(96, -328), new Vector2(430, 380), Color.clear);
            RectTransformOf(buttonGroup).pivot = new Vector2(0, 1);
            _mainNewGameButton = AddButton(buttonGroup.transform, L("Trò chơi mới", "New Game"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(215, -32), new Vector2(430, 64), BeginNewGame);
            AddButton(buttonGroup.transform, L("Tải trò chơi", "Load Game"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(215, -112), new Vector2(430, 64), OpenLoad);
            AddButton(buttonGroup.transform, L("Cài đặt", "Settings"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(215, -192), new Vector2(430, 64), () => OpenSettings(false));
            AddButton(buttonGroup.transform, L("Thoát trò chơi", "Quit Game"), new Vector2(0, 1), new Vector2(0, 1), new Vector2(215, -272), new Vector2(430, 64), ConfirmQuit);
            Text version = AddText(_mainPanel.transform, "Version", "NIGHT SHIFT JANITOR  •  " + Application.version, 16, SecondaryText,
                new Vector2(0, 0), new Vector2(.45f, .08f), TextAnchor.MiddleLeft);
            version.rectTransform.offsetMin = new Vector2(96, 40);

            BuildLoadPanel();
            BuildSettingsPanel();
            BuildPausePanel();
            _status = AddText(_canvasRoot.transform, "Status", string.Empty, 18, ErrorText,
                new Vector2(.04f, .02f), new Vector2(.58f, .08f), TextAnchor.MiddleLeft);
            _status.raycastTarget = false;
        }

        private void BuildLoadPanel()
        {
            _loadPanel = Panel("LoadGamePanel");
            AddText(_loadPanel.transform, "Header", L("TẢI TRÒ CHƠI", "LOAD GAME"), 34, Gold,
                new Vector2(.08f, .84f), new Vector2(.92f, .95f), TextAnchor.MiddleCenter, FontStyle.Bold);
            RefreshLoadCards();
            _loadButton = AddButton(_loadPanel.transform, L("Tải bản đã chọn", "Load Selected"), new Vector2(.51f, .06f), new Vector2(.72f, .15f), Vector2.zero, Vector2.zero, LoadSelected);
            _loadBackButton = AddButton(_loadPanel.transform, L("Quay lại", "Back"), new Vector2(.74f, .06f), new Vector2(.92f, .15f), Vector2.zero, Vector2.zero, () => ShowMain());
        }

        private void RefreshLoadCards()
        {
            if (_loadPanel == null) return;
            Transform old = _loadPanel.transform.Find("SlotsContainer");
            if (old != null) Destroy(old.gameObject);
            _loadCardIds.Clear();
            GameObject container = Rect("SlotsContainer", _loadPanel.transform, new Vector2(.08f, .23f), new Vector2(.92f, .81f), Vector2.zero, Vector2.zero, Color.clear);
            if (!SaveManager.TryGetSaveSlots(out SaveSlotInfo[] slots, out string loadError))
            {
                AddText(container.transform, "LoadError", L("Không thể đọc danh sách bản lưu.", "Could not read the save list."), 22, ErrorText,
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
                AddText(container.transform, "EmptyState", L("Chưa có bản lưu có thể tải", "No saves are available"), 23, SecondaryText,
                    Vector2.zero, Vector2.one, TextAnchor.MiddleCenter);
                return;
            }

            int shown = Mathf.Min(3, slots.Length);
            for (int i = 0; i < shown; i++)
            {
                SaveSlotInfo slot = slots[i];
                int cardIndex = i;
                string title = string.Format(L("NGÀY {0}", "DAY {0}"), slot.Day);
                string detail = string.Format(L("Giờ {0}   •   Lưu lúc {1:dd/MM/yyyy HH:mm}   •   Căng thẳng {2}   •   Tiền {3}", "Shift {0}   •   Saved {1:yyyy-MM-dd HH:mm}   •   Stress {2}   •   Money {3}"), slot.GameTime, slot.SavedAtLocal, slot.Stress, slot.Money);
                string stateBadge = slot.HasResumeState ? L("GIỮA CA", "MID-SHIFT") : L("ĐẦU NGÀY", "CHECKPOINT");
                string badge = slot.Completed ? L("ĐÃ HOÀN THÀNH", "COMPLETED") :
                    slot.SourceVersion < PlayerSaveData.CurrentSaveVersion ? L("BẢN LƯU CŨ", "OLDER SAVE") + "  •  " + stateBadge :
                    (i == 0 ? L("MỚI NHẤT", "LATEST") + "  •  " : string.Empty) + stateBadge;
                Button card = AddButton(container.transform, title + "     " + badge + "\n" + detail, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -72 - i * 150), new Vector2(0, 132), () =>
                {
                    if (slot.Completed) return;
                    _selectedSaveId = slot.SaveId;
                    UpdateLoadCardSelection();
                    ShowStatus(L("Đã chọn bản lưu.", "Save selected."), false);
                });
                card.interactable = !slot.Completed;
                card.gameObject.name = "SaveSlot_" + i;
                card.GetComponent<Image>().color = slot.SaveId == _selectedSaveId ? new Color32(39, 56, 62, 255) : ButtonColor;
                _loadCardIds[card] = slot.SaveId;
            }
        }

        private void UpdateLoadCardSelection()
        {
            foreach (KeyValuePair<Button, string> pair in _loadCardIds)
            {
                if (pair.Key == null) continue;
                Image image = pair.Key.GetComponent<Image>();
                if (image != null) image.color = pair.Value == _selectedSaveId ? new Color32(39, 56, 62, 255) : ButtonColor;
            }
            if (_loadButton != null) _loadButton.interactable = !string.IsNullOrEmpty(_selectedSaveId);
        }

        private void BuildSettingsPanel()
        {
            _settingsPanel = Panel("SettingsPanel");
            AddText(_settingsPanel.transform, "Header", L("CÀI ĐẶT", "SETTINGS"), 34, Gold,
                new Vector2(.08f, .84f), new Vector2(.92f, .95f), TextAnchor.MiddleCenter, FontStyle.Bold);
            AddText(_settingsPanel.transform, "SensitivityLabel", L("Độ nhạy", "Sensitivity"), 21, PrimaryText, new Vector2(.12f, .69f), new Vector2(.42f, .76f), TextAnchor.MiddleLeft);
            _sensitivitySlider = AddSlider(_settingsPanel.transform, new Vector2(.12f, .63f), new Vector2(.35f, .68f),
                PlayerLook.MinimumSensitivityMultiplier, PlayerLook.MaximumSensitivityMultiplier,
                _settingsEditing ? _draftSensitivity : PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity", 1f), false);
            _sensitivitySlider.gameObject.name = "SensitivitySlider";
            GameObject sensitivityValue = Rect("SensitivityValue", _settingsPanel.transform, new Vector2(.37f, .615f),
                new Vector2(.46f, .69f), Vector2.zero, Vector2.zero, ButtonColor);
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
            AddText(_settingsPanel.transform, "SensitivityRange", "0.01 – 10", 16, SecondaryText,
                new Vector2(.12f, .58f), new Vector2(.46f, .625f), TextAnchor.MiddleLeft);
            AddText(_settingsPanel.transform, "GraphicsLabel", L("Đồ họa  •  Mua với 200 đô", "Graphics  •  Buy for $200"), 21, SecondaryText, new Vector2(.12f, .51f), new Vector2(.43f, .58f), TextAnchor.MiddleLeft);
            Slider graphics = AddSlider(_settingsPanel.transform, new Vector2(.12f, .45f), new Vector2(.43f, .50f), 0, 2, 1, true);
            graphics.interactable = false;
            AddText(_settingsPanel.transform, "BrightnessLabel", L("Độ sáng  •  Mua với 200 đô", "Brightness  •  Buy for $200"), 21, SecondaryText, new Vector2(.12f, .33f), new Vector2(.43f, .40f), TextAnchor.MiddleLeft);
            Slider brightness = AddSlider(_settingsPanel.transform, new Vector2(.12f, .27f), new Vector2(.43f, .32f), 0, 100, 50, true);
            brightness.interactable = false;

            AddText(_settingsPanel.transform, "SoundLabel", L("Âm lượng", "Sound"), 21, PrimaryText, new Vector2(.57f, .69f), new Vector2(.88f, .76f), TextAnchor.MiddleLeft);
            _soundSlider = AddSlider(_settingsPanel.transform, new Vector2(.57f, .63f), new Vector2(.88f, .68f), 0, 100,
                _settingsEditing ? _draftVolume : PlayerPrefs.GetFloat("NSJ.Settings.Volume", 100), true);
            _soundSlider.gameObject.name = "VolumeSlider";
            _soundSlider.onValueChanged.AddListener(value => { if (!_settingsEditing) return; _draftVolume = value; AudioListener.volume = value / 100f; });

            AddText(_settingsPanel.transform, "ResolutionLabel", L("Độ phân giải", "Resolution"), 21, PrimaryText, new Vector2(.57f, .51f), new Vector2(.88f, .58f), TextAnchor.MiddleLeft);
            _resolutionDropdown = AddDropdown(_settingsPanel.transform, new Vector2(.57f, .43f), new Vector2(.88f, .50f));
            PopulateResolutions(_resolutionDropdown);

            AddText(_settingsPanel.transform, "LanguageLabel", L("Ngôn ngữ", "Language"), 21, PrimaryText, new Vector2(.57f, .31f), new Vector2(.88f, .38f), TextAnchor.MiddleLeft);
            _languageDropdown = AddDropdown(_settingsPanel.transform, new Vector2(.57f, .23f), new Vector2(.88f, .30f));
            _languageDropdown.options = new List<Dropdown.OptionData> { new Dropdown.OptionData("Tiếng Việt"), new Dropdown.OptionData("English") };
            _languageDropdown.SetValueWithoutNotify(Language);
            _languageDropdown.onValueChanged.AddListener(value =>
            {
                _draftLanguage = value;
                _settingsEditing = true;
                NightShiftJanitor.Localization.GameLocalization.SetLanguage(value);
            });

            AddButton(_settingsPanel.transform, L("Mặc định", "Defaults"), new Vector2(.08f, .06f), new Vector2(.28f, .15f), Vector2.zero, Vector2.zero, ResetSettings);
            AddButton(_settingsPanel.transform, L("Áp dụng", "Apply"), new Vector2(.51f, .06f), new Vector2(.72f, .15f), Vector2.zero, Vector2.zero, ApplySettings);
            _settingsBackButton = AddButton(_settingsPanel.transform, L("Quay lại", "Back"), new Vector2(.74f, .06f), new Vector2(.92f, .15f), Vector2.zero, Vector2.zero, CloseSettings);
        }

        private void BuildPausePanel()
        {
            _pausePanel = Rect("PauseMenu", _canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0, 0, 0, .65f));
            _pauseCard = Rect("PausePanel", _pausePanel.transform, new Vector2(.34f, .25f), new Vector2(.66f, .75f), Vector2.zero, Vector2.zero, PanelColor);
            AddText(_pauseCard.transform, "Header", L("TẠM DỪNG", "PAUSED"), 34, Gold,
                new Vector2(.08f, .80f), new Vector2(.92f, .94f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _pauseResumeButton = AddButton(_pauseCard.transform, L("Tiếp tục", "Resume"), new Vector2(.12f, .64f), new Vector2(.88f, .75f), Vector2.zero, Vector2.zero, Resume);
            AddButton(_pauseCard.transform, L("Cài đặt", "Settings"), new Vector2(.12f, .50f), new Vector2(.88f, .61f), Vector2.zero, Vector2.zero, () => OpenSettings(true));
            _saveButton = AddButton(_pauseCard.transform, L("Lưu trò chơi", "Save Game"), new Vector2(.12f, .36f), new Vector2(.88f, .47f), Vector2.zero, Vector2.zero, SaveCurrent);
            AddButton(_pauseCard.transform, L("Trở về menu", "Return to Menu"), new Vector2(.12f, .22f), new Vector2(.88f, .33f), Vector2.zero, Vector2.zero, ConfirmReturn);
            _availability = AddText(_pauseCard.transform, "SaveAvailability", string.Empty, 15, SecondaryText,
                new Vector2(.1f, .08f), new Vector2(.9f, .18f), TextAnchor.MiddleCenter);
        }

        private GameObject Panel(string name)
        {
            GameObject panel = Rect(name, _canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, PanelColor);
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
            _settingsEditing = true;
            _committedSensitivity = Mathf.Clamp(PlayerLook.Instance != null ? PlayerLook.Instance.SensitivityMultiplier : PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity", 1f),
                PlayerLook.MinimumSensitivityMultiplier, PlayerLook.MaximumSensitivityMultiplier);
            _committedVolume = Mathf.Clamp(AudioListener.volume * 100f, 0f, 100f);
            _committedLanguage = Language;
            _draftSensitivity = _committedSensitivity;
            _draftVolume = _committedVolume;
            _draftLanguage = _committedLanguage;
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
            return Mathf.Abs(_draftSensitivity - _committedSensitivity) > .001f ||
                   Mathf.Abs(_draftVolume - _committedVolume) > .1f || _draftLanguage != _committedLanguage ||
                   (_resolutions.Count > 0 && _draftResolution >= 0 && _draftResolution < _resolutions.Count &&
                    (_resolutions[_draftResolution].width != _previousWidth || _resolutions[_draftResolution].height != _previousHeight));
        }

        private void DiscardSettings()
        {
            _draftSensitivity = _committedSensitivity;
            _draftVolume = _committedVolume;
            _draftLanguage = _committedLanguage;
            _settingsEditing = false;
            NightShiftJanitor.Localization.GameLocalization.SetLanguage(_committedLanguage);
            AudioListener.volume = _committedVolume / 100f;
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
            PlayerPrefs.SetInt("NSJ.Settings.Language", _draftLanguage);
            if (_resolutions.Count > 0 && _draftResolution >= 0 && _draftResolution < _resolutions.Count)
            {
                PlayerPrefs.SetInt("NSJ.Settings.ResolutionWidth", _resolutions[_draftResolution].width);
                PlayerPrefs.SetInt("NSJ.Settings.ResolutionHeight", _resolutions[_draftResolution].height);
            }
            PlayerPrefs.Save();
            _committedSensitivity = _draftSensitivity;
            _committedVolume = _draftVolume;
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

        private void ConfirmReturn()
        {
            // Return resumes from the existing snapshot; it does not create another save.
            if (_bootstrapper != null && PlayerDataManager.Instance != null &&
                PlayerDataManager.Instance.HasSavedSession)
            {
                _bootstrapper.ReturnToMenu();
                return;
            }
            string reason = string.Empty;
            bool canSave = _bootstrapper != null && _bootstrapper.CanSaveCurrent(out reason);
            string message = L("Bạn muốn trở về menu như thế nào?", "How would you like to return to the menu?");
            if (!canSave)
                message += "\n\n" + LocalizeRuntimeMessage(reason, L("Hiện chưa thể lưu ở trạng thái này.", "Saving is unavailable in the current state."));
            Confirm(message,
                L("Lưu và trở về", "Save & Return"), () =>
                {
                    string error = null;
                    if (_bootstrapper != null && _bootstrapper.SaveCurrent(out error))
                        _bootstrapper.ReturnToMenu();
                    else { ShowPause(); SetStatus(LocalizeRuntimeMessage(error, L("Chưa thể lưu lúc này.", "Save is unavailable."))); }
                }, L("Trở về không lưu", "Return Without Saving"), () => _bootstrapper?.ReturnToMenu(),
                L("Hủy", "Cancel"), ShowPause, canSave);
        }

        private void SaveCurrent()
        {
            string error = null;
            if (_bootstrapper != null && _bootstrapper.SaveCurrent(out error))
                SetStatus(L("Đã lưu trò chơi.", "Game saved."));
            else SetStatus(LocalizeRuntimeMessage(error, L("Chưa thể lưu lúc này.", "Save is unavailable.")));
        }

        private void Resume()
        {
            SetPanels(null);
            _bootstrapper?.ResumeGameplay();
        }

        private void ShowPause()
        {
            if (_titleBackground != null) _titleBackground.SetActive(false);
            SetPanels(_pausePanel);
            string reason = string.Empty;
            bool canSave = _bootstrapper != null && _bootstrapper.CanSaveCurrent(out reason);
            if (_saveButton != null) _saveButton.interactable = canSave;
            if (_availability != null)
                _availability.text = canSave ? L("Có thể lưu tại thời điểm này.", "Saving is available now.") :
                    LocalizeRuntimeMessage(reason, L("Hiện chưa thể lưu ở trạng thái này.", "Saving is unavailable in the current state."));
        }

        public void ShowGameOver()
        {
            if (_titleBackground != null) _titleBackground.SetActive(false);
            if (_gameOverPanel == null)
            {
                _gameOverPanel = Panel("GameOverMenu");
                AddText(_gameOverPanel.transform, "GameOverTitle", L("CA TRỰC KẾT THÚC", "SHIFT OVER"), 42, Gold,
                    new Vector2(.15f, .58f), new Vector2(.85f, .76f), TextAnchor.MiddleCenter, FontStyle.Bold);
                AddText(_gameOverPanel.transform, "GameOverMessage", L("Bạn đã gục ngã trong ca đêm.", "You fainted during the night shift."), 24, PrimaryText,
                    new Vector2(.15f, .45f), new Vector2(.85f, .58f), TextAnchor.MiddleCenter);
                AddButton(_gameOverPanel.transform, L("Trở về menu", "Return to Menu"), new Vector2(.36f, .30f), new Vector2(.64f, .40f), Vector2.zero, Vector2.zero,
                    () => _bootstrapper?.ReturnToMenu());
            }
            SetPanels(_gameOverPanel);
            _gameOverPanel.SetActive(true);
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
            _dialog = Rect("ConfirmationDialog", _canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0, 0, 0, .72f));
            GameObject card = Rect("DialogPanel", _dialog.transform, new Vector2(.27f, .32f), new Vector2(.73f, .70f), Vector2.zero, Vector2.zero, PanelColor);
            AddText(card.transform, "DialogTitle", L("XÁC NHẬN", "CONFIRM"), 28, Gold,
                new Vector2(.07f, .72f), new Vector2(.93f, .91f), TextAnchor.MiddleCenter, FontStyle.Bold);
            AddText(card.transform, "DialogMessage", message, 20, PrimaryText,
                new Vector2(.08f, .35f), new Vector2(.92f, .70f), TextAnchor.MiddleCenter);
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

        private void SetPanels(GameObject active)
        {
            if (_mainPanel != null) _mainPanel.SetActive(_mainPanel == active);
            if (_loadPanel != null) _loadPanel.SetActive(_loadPanel == active);
            if (_settingsPanel != null) _settingsPanel.SetActive(_settingsPanel == active);
            if (_pausePanel != null) _pausePanel.SetActive(_pausePanel == active);
            if (_gameOverPanel != null) _gameOverPanel.SetActive(_gameOverPanel == active);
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
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.text = value; text.fontSize = size; text.color = color; text.alignment = alignment; text.fontStyle = style;
            text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow; text.raycastTarget = false;
            return text;
        }

        private Button AddButton(Transform parent, string label, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 position, Vector2 size, Action onClick)
        {
            GameObject go = new GameObject("MenuButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin; rect.anchorMax = anchorMax; rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position; rect.sizeDelta = size;
            Image image = go.GetComponent<Image>(); image.color = ButtonColor;
            Button button = go.GetComponent<Button>(); button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.normalColor = ButtonColor; colors.highlightedColor = new Color32(39, 56, 62, 255);
            colors.selectedColor = colors.highlightedColor; colors.pressedColor = new Color32(52, 71, 71, 255);
            colors.disabledColor = new Color32(20, 32, 39, 115); colors.fadeDuration = .15f; button.colors = colors;
            Rect("AccentLine", go.transform, new Vector2(0, 0), new Vector2(0, 1), new Vector2(2, 0), new Vector2(4, 0), Gold).GetComponent<Image>().raycastTarget = false;
            Text text = AddText(go.transform, "Label", label, 20, PrimaryText, new Vector2(.055f, 0), new Vector2(.96f, 1), TextAnchor.MiddleLeft, FontStyle.Normal);
            text.raycastTarget = false;
            EventTrigger hoverTrigger = go.AddComponent<EventTrigger>();
            EventTrigger.Entry hoverEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            hoverEntry.callback.AddListener(_ =>
            {
                if (button.IsActive() && button.IsInteractable() &&
                    _menuButtonSource != null && _buttonHoverClip != null)
                    _menuButtonSource.PlayOneShot(_buttonHoverClip);
            });
            hoverTrigger.triggers.Add(hoverEntry);
            button.onClick.AddListener(() =>
            {
                if (_menuButtonSource != null && _buttonClickClip != null)
                    _menuButtonSource.PlayOneShot(_buttonClickClip);
            });
            button.onClick.AddListener(() => onClick?.Invoke());
            return button;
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
            AddText(root.transform, "Arrow", "▼", 16, Gold, new Vector2(.90f, 0), Vector2.one, TextAnchor.MiddleCenter);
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
