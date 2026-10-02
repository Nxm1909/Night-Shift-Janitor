using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    [CustomEditor(typeof(StalkingAudioAnimation))]
    public sealed class StalkingAudioAnimationEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("targetAudio"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("leftEarAnchor"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("rightEarAnchor"));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Audio", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "The Stalking clip follows one randomly selected 3D Player ear anchor per activation.",
                MessageType.Info);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("volume"), "Volume", 0f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("pitch"), "Pitch", -3f, 3f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("fadeInDuration"), "Fade In Duration", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("fadeOutDuration"), "Fade Out Duration", 0f, 100f);

            serializedObject.ApplyModifiedProperties();

            StalkingAudioAnimation animation = (StalkingAudioAnimation)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Playing", animation.IsPlaying ? "Yes" : "No");

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Debug controls", EditorStyles.boldLabel);
                if (GUILayout.Button("Play Audio"))
                {
                    animation.Play();
                }

                if (GUILayout.Button("Reset Audio"))
                {
                    animation.ResetToInitialState();
                }
            }

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to use the debug controls.", MessageType.Info);
            }
        }
    }

    [CustomEditor(typeof(FleetingEntityAnimation))]
    public sealed class FleetingEntityAnimationEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("visualTarget"));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Appearance", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("appearanceDelay"), "Appearance Delay", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("visibleDuration"), "Visible Duration", 0f, 100f);
            EditorGUILayout.HelpBox(
                "Visible Duration = 0 keeps the entity visible until the player exits the zone.",
                MessageType.Info);

            serializedObject.ApplyModifiedProperties();

            FleetingEntityAnimation animation = (FleetingEntityAnimation)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Visible", animation.IsVisible ? "Yes" : "No");

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Debug controls", EditorStyles.boldLabel);
                if (GUILayout.Button("Play Visual Only"))
                {
                    animation.Play();
                }

                if (GUILayout.Button("Reset Visual"))
                {
                    animation.ResetToInitialState();
                }
            }

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to use the debug controls.", MessageType.Info);
            }
        }
    }
}
