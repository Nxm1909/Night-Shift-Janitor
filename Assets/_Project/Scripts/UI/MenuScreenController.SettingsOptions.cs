using System;
using NightShiftJanitor.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// The usual PC options beside the existing sliders: window mode, V-Sync and frame cap (Display); dialogue text
    /// speed and language (Gameplay); inverted mouse, camera bob and the controls card (Controls). Each is a
    /// "&lt; value &gt;" button that steps through its choices, edited as a draft until Apply like the other settings.
    /// </summary>
    public sealed partial class MenuScreenController
    {
        private int _draftWindowMode, _committedWindowMode;
        private bool _draftVSync, _committedVSync;
        private int _draftFrameCap, _committedFrameCap;
        private bool _draftInvertY, _committedInvertY;
        private bool _draftCameraBob, _committedCameraBob;
        private int _draftTextSpeed, _committedTextSpeed;
        private int _draftGraphicsTier, _committedGraphicsTier;
        private bool _draftShowFps, _committedShowFps;
        private Button _showFpsChoice;
        private Button _windowModeChoice, _vSyncChoice, _frameCapChoice, _invertYChoice, _cameraBobChoice, _textSpeedChoice;

        private void LayoutSettingsOptions(Transform gameplayPage, Transform display, Transform controls)
        {
            // Gameplay: the language moves here from Display, then the dialogue speed.
            Transform languageLabel = _languageDropdown.transform.parent.Find("LanguageLabel");
            if (languageLabel != null) languageLabel.SetParent(gameplayPage, false);
            _languageDropdown.transform.SetParent(gameplayPage, false);
            AddSettingsRow(gameplayPage, 0, "LanguageLabel", _languageDropdown.transform);
            _textSpeedChoice = AddChoiceRow(gameplayPage, 1, .175f, "TextSpeed", L("Tốc độ chữ hội thoại", "Dialogue text speed"),
                () => { _draftTextSpeed = (_draftTextSpeed + 1) % 3; RefreshSettingsOptions(); });

            // Display: window mode, resolution, V-Sync, frame cap, then the picture sliders (laid out by the caller).
            // Mobile: the first row is the graphics tier; resolution and V-Sync do not apply to a phone screen.
            _windowModeChoice = MobilePlatform.IsMobile
                ? AddChoiceRow(display, 0, DisplayRowPitch, "WindowMode", L("Chất lượng đồ họa", "Graphics quality"),
                    () => { _draftGraphicsTier = (_draftGraphicsTier + 1) % GameSettings.GraphicsTierCount; RefreshSettingsOptions(); })
                : AddChoiceRow(display, 0, DisplayRowPitch, "WindowMode", L("Chế độ hiển thị", "Window mode"),
                    () => { _draftWindowMode = (_draftWindowMode + 1) % GameSettings.WindowModes.Length; RefreshSettingsOptions(); });
            _vSyncChoice = AddChoiceRow(display, 2, DisplayRowPitch, "VSync", L("Đồng bộ dọc (V-Sync)", "V-Sync"),
                () => { _draftVSync = !_draftVSync; RefreshSettingsOptions(); });
            _frameCapChoice = AddChoiceRow(display, DisplayRow(3), DisplayRowPitch, "FrameCap", L("Giới hạn khung hình", "Frame rate limit"),
                () => { _draftFrameCap = (_draftFrameCap + 1) % GameSettings.FrameCaps.Length; RefreshSettingsOptions(); });
            if (MobilePlatform.IsMobile)
            {
                HideSetting(display, "ResolutionLabel");
                _resolutionDropdown.gameObject.SetActive(false);
                HideSetting(display, "VSyncLabel");
                _vSyncChoice.gameObject.SetActive(false);
                _draftVSync = _committedVSync = false;
                // Below the picture sliders (rows 2-4 on mobile).
                _showFpsChoice = AddChoiceRow(display, 5, DisplayRowPitch, "ShowFps", L("Hiển thị FPS", "Show FPS"),
                    () => { _draftShowFps = !_draftShowFps; RefreshSettingsOptions(); });
            }

            // Controls: under the sensitivity row.
            _invertYChoice = AddChoiceRow(controls, 1, .175f, "InvertY",
                MobilePlatform.IsMobile ? L("Đảo trục dọc khi vuốt", "Invert look Y") : L("Đảo trục dọc chuột", "Invert mouse Y"),
                () => { _draftInvertY = !_draftInvertY; RefreshSettingsOptions(); });
            _cameraBobChoice = AddChoiceRow(controls, 2, .175f, "CameraBob", L("Rung lắc camera khi đi", "Camera bob while walking"),
                () => { _draftCameraBob = !_draftCameraBob; RefreshSettingsOptions(); });
            Button tutorial = AddChoiceRow(controls, 3, .175f, "ControlsCard", L("Hướng dẫn điều khiển", "Controls guide"),
                () => ControlsTutorialCard.Show(false));
            SetChoiceText(tutorial, L("XEM", "VIEW"));
            if (!_settingsEditing) LoadSettingsOptions();
            RefreshSettingsOptions();
        }

        private const float DisplayRowPitch = .138f;

        /// <summary>Mobile hides resolution (row 1) and V-Sync (row 2): the rows below move up.</summary>
        private static int DisplayRow(int pcRow) => MobilePlatform.IsMobile && pcRow >= 3 ? pcRow - 2 : pcRow;

        private Button AddChoiceRow(Transform page, int row, float pitch, string name, string caption, Action onClick)
        {
            AddText(page, name + "Label", caption, SettingsValueSize, PrimaryText, Vector2.zero, Vector2.one, TextAnchor.MiddleLeft);
            Button button = AddButton(page, string.Empty, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, () =>
            {
                _settingsEditing = true;
                onClick();
            });
            button.name = name + "Choice";
            Text label = button.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                SetMenuTextSize(label, SettingsValueSize);
                label.alignment = TextAnchor.MiddleCenter;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            AddSettingsRow(page, row, name + "Label", button.transform, pitch: pitch);
            return button;
        }

        private static void SetChoiceText(Button button, string value)
        {
            Text label = button != null ? button.GetComponentInChildren<Text>(true) : null;
            if (label != null) label.text = value;
        }

        private void RefreshSettingsOptions()
        {
            string[] modes = { L("Toàn màn hình", "Full screen"), L("Không viền", "Borderless"), L("Cửa sổ", "Windowed") };
            string[] tiers = { L("Cao", "High"), L("Cân bằng", "Balanced"), L("Tiết kiệm pin", "Battery saver") };
            SetChoiceText(_windowModeChoice, MobilePlatform.IsMobile ? Cycle(tiers[_draftGraphicsTier]) : Cycle(modes[_draftWindowMode]));
            SetChoiceText(_vSyncChoice, Cycle(OnOff(_draftVSync)));
            int cap = GameSettings.FrameCaps[_draftFrameCap];
            // V-Sync paces frames to the monitor; the limit only applies with it off.
            SetChoiceText(_frameCapChoice, _draftVSync ? L("THEO V-SYNC", "BY V-SYNC") : Cycle(cap > 0 ? cap + " FPS" : L("Không giới hạn", "Unlimited")));
            if (_frameCapChoice != null) _frameCapChoice.interactable = !_draftVSync;
            SetChoiceText(_showFpsChoice, Cycle(OnOff(_draftShowFps)));
            SetChoiceText(_invertYChoice, Cycle(OnOff(_draftInvertY)));
            SetChoiceText(_cameraBobChoice, Cycle(OnOff(_draftCameraBob)));
            string[] speeds = { L("Chậm", "Slow"), L("Vừa", "Normal"), L("Nhanh", "Fast") };
            SetChoiceText(_textSpeedChoice, Cycle(speeds[_draftTextSpeed]));
        }

        private static string Cycle(string value) => "<  " + value.ToUpperInvariant() + "  >";
        private string OnOff(bool on) => on ? L("Bật", "On") : L("Tắt", "Off");

        private void LoadSettingsOptions()
        {
            _committedWindowMode = _draftWindowMode = GameSettings.WindowMode;
            _committedGraphicsTier = _draftGraphicsTier = GameSettings.GraphicsTier;
            _committedShowFps = _draftShowFps = GameSettings.ShowFps;
            _committedVSync = _draftVSync = GameSettings.VSync && !MobilePlatform.IsMobile;
            _committedFrameCap = _draftFrameCap = GameSettings.FrameCap;
            _committedInvertY = _draftInvertY = GameSettings.InvertY;
            _committedCameraBob = _draftCameraBob = GameSettings.CameraBob;
            _committedTextSpeed = _draftTextSpeed = GameSettings.TextSpeed;
        }

        private bool SettingsOptionsDirty() =>
            _draftWindowMode != _committedWindowMode || _draftGraphicsTier != _committedGraphicsTier || _draftShowFps != _committedShowFps || _draftVSync != _committedVSync || _draftFrameCap != _committedFrameCap ||
            _draftInvertY != _committedInvertY || _draftCameraBob != _committedCameraBob || _draftTextSpeed != _committedTextSpeed;

        private void DiscardSettingsOptions()
        {
            _draftWindowMode = _committedWindowMode;
            _draftGraphicsTier = _committedGraphicsTier;
            _draftShowFps = _committedShowFps;
            _draftVSync = _committedVSync;
            _draftFrameCap = _committedFrameCap;
            _draftInvertY = _committedInvertY;
            _draftCameraBob = _committedCameraBob;
            _draftTextSpeed = _committedTextSpeed;
        }

        private void CommitSettingsOptions()
        {
            if (_draftGraphicsTier != GameSettings.GraphicsTier) GameSettings.SetGraphicsTier(_draftGraphicsTier);
            GameSettings.SetShowFps(_draftShowFps);
            GameSettings.SetDisplay(_draftWindowMode, _draftVSync, _draftFrameCap);
            GameSettings.SetGameplay(_draftInvertY, _draftCameraBob, _draftTextSpeed);
            LoadSettingsOptions();
        }

        private void ResetSettingsOptions()
        {
            _draftWindowMode = GameSettings.DefaultWindowMode;
            _draftGraphicsTier = GameSettings.DefaultGraphicsTier;
            _draftShowFps = GameSettings.DefaultShowFps;
            _draftVSync = GameSettings.DefaultVSync && !MobilePlatform.IsMobile;
            _draftFrameCap = GameSettings.DefaultFrameCap;
            _draftInvertY = GameSettings.DefaultInvertY;
            _draftCameraBob = GameSettings.DefaultCameraBob;
            _draftTextSpeed = GameSettings.DefaultTextSpeed;
        }
    }
}
