using System;
using System.Collections;
using NightShiftJanitor.Audio;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    public sealed partial class MenuScreenController
    {
        private static readonly Color SettingsAccent = new Color32(237, 155, 111, 255);
        // Same see-through scrim as the pause screen; rows are only separated by a faint rule.
        private static readonly Color SettingsScrim = new Color32(0, 0, 0, 205);
        private static readonly Color SettingsRowRule = new Color32(242, 242, 238, 30);
        private const int SettingsHeadingSize = 56;
        private const int SettingsActionSize = 40;
        private const int SettingsValueSize = 32;
        private Slider _curvatureSlider;
        private Text _curvatureValue;
        private Slider _vhsSlider;
        private Text _vhsValue;
        private float _draftVhs;
        private float _committedVhs;
        private Text _settingsCategoryTitle;
        private GameObject _settingsContent;
        private Button _settingsDefaults;
        private Button _settingsApply;
        private Coroutine _settingsTransition;
        private CanvasGroup _enteringSettingsPage;
        private Vector2 _settingsPageRest;
        private float _draftCurvature;
        private float _committedCurvature;
        private static readonly AudioCategory[] AudioCategories =
            { AudioCategory.Music, AudioCategory.Ambience, AudioCategory.Effects, AudioCategory.Voice };
        private readonly Slider[] _audioSliders = new Slider[4];
        private readonly Text[] _audioValues = new Text[4];
        private readonly float[] _draftAudio = new float[4];
        private readonly float[] _committedAudio = new float[4];

        private void LayoutSettings()
        {
            Transform panel = _settingsPanel.transform;
            var background = _settingsPanel.GetComponent<Image>();
            background.sprite = null;
            background.color = SettingsScrim;
            foreach (string name in new[] { "SettingsTopRule", "SettingsContentRule", "SettingsBottomFrame", "SettingsLeftFrame", "SettingsRightFrame" })
                HideSetting(panel, name);

            AddSettingsSurface(panel, "CategoryRail", .046f, .085f, .311f, .915f);
            _settingsContent = AddSettingsSurface(panel, "SettingsContent", .327f, .085f, .954f, .915f);
            Text header = panel.Find("Header").GetComponent<Text>();
            Place(header.transform, .071f, .792f, .292f, .888f);
            header.alignment = TextAnchor.MiddleLeft;
            SetMenuTextSize(header, SettingsHeadingSize);
            header.color = SettingsAccent;
            _settingsCategoryTitle = AddText(panel, "CategoryTitle", string.Empty, SettingsHeadingSize, SettingsAccent,
                new Vector2(.353f, .785f), new Vector2(.928f, .89f), TextAnchor.MiddleLeft, FontStyle.Bold);

            int gameplay = (int)SettingsPage.Gameplay;
            _settingsTabs[gameplay] = AddButton(panel, CategoryName(SettingsPage.Gameplay), Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero, () => SelectSettingsPage(SettingsPage.Gameplay));
            _settingsTabs[gameplay].name = "SettingsTabGameplay";
            _settingsPages[gameplay] = Rect("GameplayPage", panel, Vector2.zero, Vector2.one, Vector2.zero,
                Vector2.zero, Color.clear);

            SettingsPage[] order = { SettingsPage.Gameplay, SettingsPage.Display, SettingsPage.Audio, SettingsPage.Controls };
            for (int i = 0; i < order.Length; i++)
            {
                int index = (int)order[i];
                Button tab = _settingsTabs[index];
                float top = .765f - i * .108f;
                Place(tab.transform, .069f, top - .081f, .291f, top);
                Text label = tab.GetComponentInChildren<Text>(true);
                SetMenuTextSize(label, SettingsActionSize);
                label.alignment = TextAnchor.MiddleLeft;
                label.rectTransform.offsetMin = new Vector2(60f, 0f);
                label.rectTransform.offsetMax = new Vector2(-12f, 0f);
                MenuLabelFit.Attach(label);
                HorrorMenuCursor.Attach(tab, 30f);
                Place(_settingsPages[index].transform, .351f, .18f, .929f, .762f);
            }

            _settingsDefaults = FindButton("SettingsDefaults");
            _settingsApply = FindButton("SettingsApply");
            Place(_settingsBackButton.transform, .069f, .104f, .291f, .176f);
            Place(_settingsDefaults.transform, .351f, .104f, .573f, .176f);
            Place(_settingsApply.transform, .707f, .104f, .929f, .176f);
            foreach (Button button in new[] { _settingsBackButton, _settingsDefaults, _settingsApply })
                StyleSettingsAction(button);

            ConfigureSettingsDropdown(_resolutionDropdown);
            ConfigureSettingsDropdown(_languageDropdown);

            Transform controls = _settingsPages[(int)SettingsPage.Controls].transform;
            HideSetting(controls, "ControlsSection");
            AddSettingsRow(controls, 0, "SensitivityLabel", _sensitivitySlider.transform, .84f);
            Place(_sensitivityInput.transform, .85f, .824f, .975f, .94f);
            // The value box shows the number; the range caption would sit on the row below.
            HideSetting(controls, "SensitivityRange");
            Transform audio = _settingsPages[(int)SettingsPage.Audio].transform;
            HideSetting(audio, "AudioSection");
            HideSetting(audio, "AudioRule");
            HideSetting(audio, "AudioNote");
            AddSettingsRow(audio, 0, "SoundLabel", _soundSlider.transform, .86f);
            Text soundValue = AddText(audio, "VolumePercent", $"{Mathf.RoundToInt(_soundSlider.value)}%", 32, PrimaryText,
                new Vector2(.87f, .83f), new Vector2(.975f, .93f), TextAnchor.MiddleRight);
            _soundSlider.onValueChanged.AddListener(value => soundValue.text = $"{Mathf.RoundToInt(value)}%");
            string[] audioCaptions =
            {
                L("Âm nhạc", "Music"), L("Âm thanh môi trường", "Ambience"),
                L("Hiệu ứng", "Sound effects"), L("Giọng nói NPC", "NPC voices")
            };
            for (int i = 0; i < AudioCategories.Length; i++)
            {
                int index = i;
                AudioCategory category = AudioCategories[i];
                (_audioSliders[i], _audioValues[i]) = AddDisplaySlider(audio, i + 1, .175f, "Audio" + category,
                    audioCaptions[i], 100f, value =>
                    {
                        _draftAudio[index] = value;
                        AudioVolumes.Set(category, value, false);
                    });
            }

            Transform display = _settingsPages[(int)SettingsPage.Display].transform;
            HideSetting(display, "DisplaySection");
            // The disabled "Graphics • buy for $200" joke slider is not a setting.
            HideSetting(display, "GraphicsLabel");
            HideSetting(display, "Slider");
            const float displayPitch = DisplayRowPitch;
            AddSettingsRow(display, 1, "ResolutionLabel", _resolutionDropdown.transform, pitch: displayPitch);
            AddSettingsRow(display, DisplayRow(4), "BrightnessLabel", _brightnessSlider.transform, pitch: displayPitch);
            (_curvatureSlider, _curvatureValue) = AddDisplaySlider(display, DisplayRow(5), displayPitch, "Curvature",
                L("Độ cong màn hình CRT", "CRT screen curvature"), DisplayCurvature.Default, value =>
                {
                    _draftCurvature = value;
                    DisplayCurvature.Set(value);
                });
            (_vhsSlider, _vhsValue) = AddDisplaySlider(display, DisplayRow(6), displayPitch, "Vhs",
                L("Mức hiệu ứng VHS", "VHS intensity"), DisplayVhs.DefaultStrength, value =>
                {
                    _draftVhs = value;
                    DisplayVhs.Strength = value;
                });
            RefreshDisplaySliders();

            LayoutSettingsOptions(_settingsPages[gameplay].transform, display, controls);
        }

        private (Slider, Text) AddDisplaySlider(Transform page, int row, float pitch, string name,
            string caption, float defaultValue, Action<float> preview)
        {
            AddText(page, name + "Label", caption, SettingsValueSize, PrimaryText,
                Vector2.zero, Vector2.one, TextAnchor.MiddleLeft);
            Slider slider = AddSlider(page, Vector2.zero, Vector2.one, 0f, 100f, defaultValue, true);
            slider.name = name + "Slider";
            slider.GetComponent<Image>().color = new Color32(27, 39, 43, 255);
            slider.fillRect.GetComponent<Image>().color = new Color32(134, 27, 34, 255);
            ConfigureSliderVisual(slider);
            TrackPointerControl(slider);
            AddSettingsRow(page, row, name + "Label", slider.transform, .86f, pitch);
            float top = .975f - row * pitch;
            Text label = AddText(page, name + "Percent", string.Empty, SettingsValueSize, PrimaryText,
                new Vector2(.87f, top - RowHeight(pitch) + .015f), new Vector2(.975f, top - .015f), TextAnchor.MiddleRight);
            slider.onValueChanged.AddListener(value =>
            {
                if (!_settingsEditing) return;
                preview(value);
                RefreshDisplaySliders();
            });
            return (slider, label);
        }

        private void RefreshDisplaySliders()
        {
            if (_curvatureSlider == null || _vhsSlider == null) return;
            for (int i = 0; i < AudioCategories.Length; i++)
                if (_audioSliders[i] != null)
                    UpdatePercent(_audioSliders[i], _audioValues[i], _settingsEditing ? _draftAudio[i] : AudioVolumes.Get(AudioCategories[i]));
            UpdatePercent(_curvatureSlider, _curvatureValue, _settingsEditing ? _draftCurvature : DisplayCurvature.UserValue);
            UpdatePercent(_vhsSlider, _vhsValue, _settingsEditing ? _draftVhs : DisplayVhs.Strength);
        }

        private void LoadAudioDrafts()
        {
            for (int i = 0; i < AudioCategories.Length; i++)
                _committedAudio[i] = _draftAudio[i] = AudioVolumes.Get(AudioCategories[i]);
        }

        private bool AudioDirty()
        {
            for (int i = 0; i < AudioCategories.Length; i++)
                if (Mathf.Abs(_draftAudio[i] - _committedAudio[i]) > .1f) return true;
            return false;
        }

        /// <summary>Puts every category back to <paramref name="values"/> live; <paramref name="save"/> also writes the prefs.</summary>
        private void ApplyAudio(float[] values, bool save)
        {
            for (int i = 0; i < AudioCategories.Length; i++) AudioVolumes.Set(AudioCategories[i], values[i], save);
        }

        private static void UpdatePercent(Slider slider, Text label, float value)
        {
            slider.SetValueWithoutNotify(value);
            label.text = $"{Mathf.RoundToInt(value)}%";
        }

        private string CategoryName(SettingsPage page) => page switch
        {
            SettingsPage.Gameplay => L("Trò chơi", "Gameplay"),
            SettingsPage.Display => L("Hiển thị", "Display"),
            SettingsPage.Audio => L("Âm thanh", "Audio"),
            _ => L("Điều khiển", "Controls")
        };

        private void RefreshSettingsCategory(SettingsPage active)
        {
            if (_settingsCategoryTitle == null) return;
            bool hasCategory = active != SettingsPage.None;
            _settingsCategoryTitle.gameObject.SetActive(hasCategory);
            _settingsContent.SetActive(hasCategory);
            _settingsDefaults.gameObject.SetActive(hasCategory);
            _settingsApply.gameObject.SetActive(hasCategory);
            if (hasCategory) _settingsCategoryTitle.text = CategoryName(active).ToUpperInvariant();
            for (int i = 0; i < _settingsTabs.Length; i++)
            {
                Button tab = _settingsTabs[i];
                var label = tab.GetComponentInChildren<Text>(true);
                label.text = CategoryName((SettingsPage)i).ToUpperInvariant();
                tab.GetComponent<HorrorMenuCursor>()?.SetSelected(i == (int)active);
                if (_settingsTabIndicators[i] != null) _settingsTabIndicators[i].enabled = false;
            }
        }

        private void AnimateSettingsCategory(GameObject page)
        {
            if (!page.TryGetComponent(out _enteringSettingsPage))
                _enteringSettingsPage = page.AddComponent<CanvasGroup>();
            _settingsPageRest = ((RectTransform)page.transform).anchoredPosition;
            _settingsTransition = StartCoroutine(EnterSettingsCategory());
        }

        private IEnumerator EnterSettingsCategory()
        {
            var rect = (RectTransform)_enteringSettingsPage.transform;
            for (float elapsed = 0f; elapsed < .17f; elapsed += Time.unscaledDeltaTime)
            {
                float progress = Mathf.SmoothStep(0f, 1f, elapsed / .17f);
                _enteringSettingsPage.alpha = progress;
                rect.anchoredPosition = _settingsPageRest + Vector2.right * (24f * (1f - progress));
                yield return null;
            }
            _enteringSettingsPage.alpha = 1f;
            rect.anchoredPosition = _settingsPageRest;
            _enteringSettingsPage = null;
            _settingsTransition = null;
        }

        private void FinishSettingsTransition()
        {
            if (_settingsTransition != null) StopCoroutine(_settingsTransition);
            _settingsTransition = null;
            if (_enteringSettingsPage == null) return;
            _enteringSettingsPage.alpha = 1f;
            ((RectTransform)_enteringSettingsPage.transform).anchoredPosition = _settingsPageRest;
            _enteringSettingsPage = null;
        }

        private static GameObject AddSettingsSurface(Transform parent, string name, float left, float bottom, float right, float top)
        {
            GameObject surface = Rect(name, parent, new Vector2(left, bottom), new Vector2(right, top),
                Vector2.zero, Vector2.zero, Color.clear);
            surface.GetComponent<Image>().raycastTarget = false;
            surface.transform.SetAsFirstSibling();
            return surface;
        }

        private static void AddSettingsRow(Transform page, int row, string labelName, Transform control, float controlRight = .976f, float pitch = .175f)
        {
            Transform labelTransform = page.Find(labelName);
            if ((labelTransform == null || !labelTransform.gameObject.activeSelf)
                && (control == null || !control.gameObject.activeSelf)) return;

            float top = .975f - row * pitch;
            float height = RowHeight(pitch);
            GameObject surface = Rect(labelName + "Row", page, new Vector2(0f, top - height - .002f), new Vector2(1f, top - height),
                Vector2.zero, Vector2.zero, SettingsRowRule);
            surface.GetComponent<Image>().raycastTarget = false;
            surface.transform.SetAsFirstSibling();

            Place(labelTransform, .025f, top - height + .01f, .49f, top - .01f);
            if (labelTransform != null && labelTransform.TryGetComponent(out Text label))
            {
                label.alignment = TextAnchor.MiddleLeft;
                label.color = PrimaryText;
                SetMenuTextSize(label, SettingsValueSize);
                // One line in both languages: a wrapped caption would run into the next (tight) row.
                MenuLabelFit.Attach(label);
            }
            float padding = (control is RectTransform r && r.GetComponent<Slider>() != null ? .045f : .019f) * height / .155f;
            Place(control, .515f, top - height + padding, controlRight, top - padding);
        }

        /// <summary>A row's height for the given spacing: the full .155 when it fits, less on a denser page.</summary>
        private static float RowHeight(float pitch) => Mathf.Min(.155f, pitch - .006f);

        private static void SetMenuTextSize(Text label, int size)
        {
            label.resizeTextForBestFit = false;
            label.fontSize = size;
        }

        private static void StyleSettingsAction(Button button)
        {
            Text label = button.GetComponentInChildren<Text>(true);
            SetMenuTextSize(label, SettingsActionSize);
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.rectTransform.offsetMin = new Vector2(14f, 0f);
            label.rectTransform.offsetMax = new Vector2(-14f, 0f);
            MenuLabelFit.Attach(label);
            HorrorMenuCursor.Attach(button, 30f);
        }

        private static void ConfigureSettingsDropdown(Dropdown dropdown)
        {
            SetMenuTextSize(dropdown.captionText, SettingsValueSize);
            SetMenuTextSize(dropdown.itemText, SettingsValueSize);
            dropdown.itemText.verticalOverflow = VerticalWrapMode.Overflow;
            var row = (RectTransform)dropdown.itemText.GetComponentInParent<Toggle>(true).transform;
            row.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 52f);
            dropdown.template.GetComponent<ScrollRect>().scrollSensitivity = 52f;
        }

        private static void HideSetting(Transform parent, string name)
        {
            Transform item = parent.Find(name);
            if (item != null) item.gameObject.SetActive(false);
        }

        private static void Place(Transform item, float left, float bottom, float right, float top)
        {
            if (item is not RectTransform rect) return;
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
