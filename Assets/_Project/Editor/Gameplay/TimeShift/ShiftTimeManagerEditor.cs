using UnityEditor;
using UnityEngine;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Editor
{
    /// <summary>
    /// Custom Inspector for ShiftTimeManager.
    /// Provides dev controls to adjust time speed, seek to specific shift hours, pause time,
    /// and control shift phase & day progression without any clock or chart icons.
    /// </summary>
    [CustomEditor(typeof(ShiftTimeManager))]
    public sealed class ShiftTimeManagerEditor : UnityEditor.Editor
    {
        private float _targetHour = 18f;
        private int   _targetDay = 1;

        public override void OnInspectorGUI()
        {
            // Draw default serialized fields (ShiftConfig and EventChannel).
            DrawDefaultInspector();

            ShiftTimeManager manager = (ShiftTimeManager)target;
            if (manager == null) return;

            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField("Dev Tools & Shift Editor", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Dev controls (time scale, seek, pause) are active during Play Mode.", MessageType.Info);
                return;
            }

            EditorGUILayout.BeginVertical(GUI.skin.box);

            // ── Section 1: Time Speed & Scaling ──
            EditorGUILayout.LabelField("Time Speed & Scale", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            float currentScale = manager.DevTimeScale;
            float newScale = EditorGUILayout.Slider("Time Scale", currentScale, 0.1f, 20f);
            if (Mathf.Abs(newScale - currentScale) > 0.01f)
            {
                manager.DevTimeScale = newScale;
            }
            EditorGUILayout.EndHorizontal();

            // Preset Buttons
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("0.5x")) manager.DevTimeScale = 0.5f;
            if (GUILayout.Button("1.0x (Normal)")) manager.DevTimeScale = 1.0f;
            if (GUILayout.Button("2.0x")) manager.DevTimeScale = 2.0f;
            if (GUILayout.Button("5.0x")) manager.DevTimeScale = 5.0f;
            if (GUILayout.Button("10.0x")) manager.DevTimeScale = 10.0f;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);

            // Pause / Resume Toggle
            bool isPaused = manager.DevPaused;
            GUI.backgroundColor = isPaused ? new Color(1f, 0.6f, 0.6f) : new Color(0.6f, 1f, 0.6f);
            if (GUILayout.Button(isPaused ? "Resume Time" : "Pause Time", GUILayout.Height(24)))
            {
                manager.DevPaused = !isPaused;
            }
            GUI.backgroundColor = Color.white;

            EditorGUILayout.Space(10);

            // ── Section 2: Seek Time / Hour Control ──
            EditorGUILayout.LabelField("Seek Shift Time", EditorStyles.boldLabel);
            float startHour = manager.ShiftStartHour;
            float endHour = manager.ContinueAfterEnd ? Mathf.Max(25f, manager.CurrentGameHour) : manager.ShiftEndHour;

            if (_targetHour < startHour || _targetHour > endHour)
                _targetHour = manager.CurrentGameHour;

            _targetHour = EditorGUILayout.Slider("Target Game Hour", _targetHour, startHour, endHour);
            
            string formattedTarget = FormatGameHour(_targetHour);
            EditorGUILayout.LabelField("Target Time:", formattedTarget);

            if (GUILayout.Button($"Jump to {formattedTarget}"))
            {
                manager.DevSeekToHour(_targetHour);
            }

            EditorGUILayout.Space(10);

            // ── Section 3: Shift Status & Quick Actions ──
            EditorGUILayout.LabelField("Shift Status", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Current Phase:", manager.CurrentPhase.ToString());
            EditorGUILayout.LabelField("Current Game Time:", FormatGameHour(manager.CurrentGameHour));
            EditorGUILayout.LabelField("Progress:", $"{(manager.NormalizedProgress * 100f):F1}%");

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Start Shift Now"))
            {
                manager.TryStartShift();
            }
            if (GUILayout.Button("End Shift Now"))
            {
                manager.EndShift();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(10);

            // ── Section 4: Day Progression Control ──
            DayBootstrapper bootstrapper = FindFirstObjectByType<DayBootstrapper>();
            if (bootstrapper != null)
            {
                EditorGUILayout.LabelField("Day Progression", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Current Day:", $"Day {bootstrapper.DevCurrentDay} / {bootstrapper.DevMaxDay}");

                EditorGUILayout.BeginHorizontal();
                _targetDay = EditorGUILayout.IntSlider("Jump to Day", _targetDay, 1, bootstrapper.DevMaxDay);
                if (GUILayout.Button("Set Day & Reload"))
                {
                    bootstrapper.DevSetDayAndReload(_targetDay);
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndVertical();

            // Repaint continuously in Play mode so stats update smoothly
            Repaint();
        }

        private static string FormatGameHour(float hourFloat)
        {
            int totalMinutes = Mathf.RoundToInt(hourFloat * 60f);
            int hour24       = (totalMinutes / 60) % 24;
            int minute       = totalMinutes % 60;

            int hour12       = hour24 % 12;
            if (hour12 == 0) hour12 = 12;
            string ampm      = hour24 >= 12 ? "PM" : "AM";

            return $"{hour12:D2}:{minute:D2} {ampm}";
        }
    }
}
