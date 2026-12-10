using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Pause screen: "❚❚ TẠM DỪNG" top-left with the day, a plain list of options with a red ▶ cursor,
    /// the time top-right, and the shift note (tasks, stress, wage) pinned on the right.
    /// Restyles the controls MenuScreenController builds; it never adds or rewires buttons.
    /// </summary>
    public sealed class HorrorPauseView
    {
        private readonly GameObject _menu;
        private readonly RectTransform _card;
        private readonly Text _availability;
        private readonly Button[] _buttons;
        private Text _header, _day, _clock, _hint;
        private RectTransform _note;

        public HorrorPauseView(GameObject pauseMenu, GameObject pauseCard, Text availability, params Button[] buttons)
        {
            _menu = pauseMenu;
            _card = pauseCard != null ? (RectTransform)pauseCard.transform : null;
            _availability = availability;
            _buttons = buttons.Where(b => b != null).ToArray();
        }

        public void Apply()
        {
            if (_menu == null || _card == null) return;
            if (_menu.TryGetComponent(out Image dim)) dim.color = new Color32(0, 0, 0, 205);

            // The old centred card becomes a transparent full-screen layout root.
            _card.anchorMin = Vector2.zero;
            _card.anchorMax = Vector2.one;
            _card.offsetMin = _card.offsetMax = Vector2.zero;
            if (_card.TryGetComponent(out Image cardImage)) cardImage.color = Color.clear;
            foreach (string frame in new[] { "FrameTop", "FrameBottom", "FrameLeft", "FrameRight" })
                _card.Find(frame)?.gameObject.SetActive(false);

            _header = _card.Find("Header")?.GetComponent<Text>();
            Font font = _header != null ? _header.font : null;
            if (_header != null)
            {
                HorrorScreens.Place(_header.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(136f, -58f), new Vector2(900f, 80f));
                _header.alignment = TextAnchor.MiddleLeft;
                _header.fontSize = 60;
                _header.color = HudStyle.Text;
                // Pause glyph drawn as two bars: the menu font has no ❚.
                for (int i = 0; i < 2; i++)
                {
                    Image bar = HorrorScreens.Sprite(_card, "PauseBar" + i, "check_done");
                    bar.sprite = null;
                    bar.color = HudStyle.Text;
                    HorrorScreens.Place(bar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(72f + i * 22f, -76f), new Vector2(13f, 44f));
                }
            }

            _day = HorrorScreens.Label(_card, "PauseDay", font, 22, HorrorScreens.MenuDim, TextAnchor.UpperLeft);
            HorrorScreens.Place(_day.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(74f, -150f), new Vector2(600f, 32f));

            _clock = HorrorScreens.Label(_card, "PauseClock", font, 45, HudStyle.Text, TextAnchor.UpperRight);
            HorrorScreens.Place(_clock.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-84f, -60f), new Vector2(400f, 56f));

            _hint = HorrorScreens.Label(_card, "PauseHint", font, 18, HorrorScreens.MenuDim, TextAnchor.LowerLeft);
            HorrorScreens.Place(_hint.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(74f, 50f), new Vector2(1000f, 30f));

            foreach (Button button in _buttons)
            {
                Text label = button.GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    label.rectTransform.anchorMin = Vector2.zero;
                    label.rectTransform.anchorMax = Vector2.one;
                    label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
                    label.alignment = TextAnchor.MiddleLeft;
                    label.fontSize = 42;
                    MenuLabelFit.Attach(label);
                }
                HorrorMenuCursor.Attach(button, 30f);
            }

            if (_availability != null)
            {
                _availability.alignment = TextAnchor.UpperLeft;
                _availability.fontSize = 18;
                _availability.color = HorrorScreens.MenuDim;
            }
            LayoutOptions();

            _note = HorrorScreens.Note(_card, "PauseNote", 510f);
            HorrorScreens.Place(_note, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-180f, -20f), _note.sizeDelta);
            _note.localRotation = Quaternion.Euler(0f, 0f, -2.2f);
            RefreshTexts();
        }

        /// <summary>
        /// Stacks the options that are shown, evenly spaced. The small line under the last option only shows a
        /// message when saving failed.
        /// </summary>
        public void LayoutOptions()
        {
            if (_card == null) return;
            float y = -330f;
            foreach (Button button in _buttons)
            {
                if (!button.gameObject.activeSelf) continue;
                HorrorScreens.Place((RectTransform)button.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(122f, y), new Vector2(720f, 70f));
                y -= 92f;
            }
            if (_availability == null) return;
            HorrorScreens.Place(_availability.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(122f, y + 92f - 68f), new Vector2(900f, 30f));
        }

        private void RefreshTexts()
        {
            if (_hint != null && NightShiftJanitor.Core.MobilePlatform.IsMobile) _hint.text = string.Empty;
            else if (_hint != null)
                _hint.text = GameLocalization.Pair("ESC  TIẾP TỤC   ·   W/S  CHỌN   ·   ENTER  XÁC NHẬN",
                    "ESC  RESUME   ·   W/S  SELECT   ·   ENTER  CONFIRM");
        }

        // One key for every pause view: the menu can rebuild its layout (and this view) while paused,
        // and a per-instance key would leave the old request hiding the HUD for good.
        private static readonly object HudRequest = new object();

        /// <summary>The gameplay HUD stays hidden while paused so nothing shows through the menu.</summary>
        private void HideGameplayHud() => HorrorScreens.HideGameplayHud(HudRequest);

        /// <summary>Called when the pause screen closes (resume).</summary>
        public void RestoreGameplayHud() => HorrorScreens.RestoreGameplayHud(HudRequest);

        /// <summary>Called every time the pause screen opens.</summary>
        public void Refresh()
        {
            if (_card == null) return;
            HideGameplayHud();
            RefreshTexts();
            var bootstrapper = NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();
            int day = bootstrapper != null ? Mathf.Max(1, bootstrapper.CurrentDay) : 1;
            if (_day != null) _day.text = GameLocalization.Pair($"NGÀY {day:D2}", $"DAY {day:D2}");

            var missions = NightShiftJanitor.Core.SceneLookup.Find<MissionSystem>();
            // The clock only runs once the shift is accepted and the player has reached floor 10.
            var time = NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>();
            bool clockRunning = time != null && time.CurrentPhase != ShiftPhase.PREPARING &&
                missions != null && missions.IsAccepted;
            if (_clock != null) _clock.text = clockRunning ? ShiftTimerUI.FormatHour24(time.CurrentGameHour) : string.Empty;

            if (_note == null) return;
            var rows = new List<HorrorScreens.NoteRow>();
            if (missions != null && missions.IsAccepted)
            {
                foreach (MissionObjectiveState state in missions.ObjectiveStates)
                {
                    if (!missions.IsObjectiveVisible(state)) continue;
                    var definition = state.Defintion;
                    string count = definition.displayMode == ObjectiveDisplayMode.Count
                        ? $"{state.CurrentProgress:0}/{definition.TargetAmount}" : string.Empty;
                    rows.Add(new HorrorScreens.NoteRow(definition.LocalizedDescription, count, state.IsCompleted));
                }
            }
            else rows.Add(new HorrorScreens.NoteRow(GameLocalization.Pair("Chưa nhận ca", "Shift not started"), null));

            rows.Add(HorrorScreens.NoteRow.Gap);
            var stress = NightShiftJanitor.Core.SceneLookup.Find<StressSystem>();
            if (stress != null && stress.IsReady)
                rows.Add(new HorrorScreens.NoteRow(GameLocalization.Pair("Căng thẳng", "Stress"),
                    $"{Mathf.RoundToInt(stress.NormalizedStress * 100f)}%"));
            var preview = Object.FindAnyObjectByType<MissionPreview>(FindObjectsInactive.Include);
            if (preview != null)
                rows.Add(new HorrorScreens.NoteRow(GameLocalization.Pair("Lương ca", "Shift pay"), HudStyle.Money(preview.ShiftWage)));

            HorrorScreens.FillNote(_note, GameLocalization.Pair($"Sổ làm việc ngày {day}", $"Shift log, day {day}"), rows, 27f, 21f);
        }
    }
}
