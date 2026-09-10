using UnityEditor;
using UnityEngine;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Editor
{
    /// <summary>
    /// Custom Inspector for DayBootstrapper.
    /// Provides dev controls to jump between days and reload day configuration without any icons.
    /// </summary>
    [CustomEditor(typeof(DayBootstrapper))]
    public sealed class DayBootstrapperEditor : UnityEditor.Editor
    {
        private int _selectedDay = 1;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            DayBootstrapper bootstrapper = (DayBootstrapper)target;
            if (bootstrapper == null) return;

            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField("Day Progression Editor", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Day jump controls are active during Play Mode.", MessageType.Info);
                return;
            }

            EditorGUILayout.BeginVertical(GUI.skin.box);
            
            int currentDay = bootstrapper.DevCurrentDay;
            int maxDay = bootstrapper.DevMaxDay;

            EditorGUILayout.LabelField("Current Active Day:", $"Day {currentDay} (Max Configured: Day {maxDay})");

            _selectedDay = EditorGUILayout.IntSlider("Target Day", _selectedDay, 1, maxDay);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("< Previous Day") && currentDay > 1)
            {
                bootstrapper.DevSetDayAndReload(currentDay - 1);
            }
            if (GUILayout.Button("Next Day >") && currentDay < maxDay)
            {
                bootstrapper.DevSetDayAndReload(currentDay + 1);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);

            if (GUILayout.Button($"Apply Day {_selectedDay} & Reload Scene", GUILayout.Height(24)))
            {
                bootstrapper.DevSetDayAndReload(_selectedDay);
            }

            EditorGUILayout.EndVertical();
        }
    }
}
