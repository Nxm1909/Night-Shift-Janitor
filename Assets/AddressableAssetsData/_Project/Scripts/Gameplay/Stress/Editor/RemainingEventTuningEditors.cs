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
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Controlled Variation", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("clipPool"), true);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("volumeMinimum"), "Volume Min", 0.85f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("volumeMaximum"), "Volume Max", 0.85f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("pitchMinimum"), "Pitch Min", 0.95f, 1.05f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("pitchMaximum"), "Pitch Max", 0.95f, 1.05f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("playbackDelayMinimum"), "Delay Min", 0f, 2f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("playbackDelayMaximum"), "Delay Max", 0f, 2f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("recentEarMultiplier"), "Recent Ear Weight", 0f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("recentClipMultiplier"), "Recent Clip Weight", 0f, 1f);
            EditorGUILayout.HelpBox(
                "The Director supplies the activation seed. The last ear/clip is down-weighted, not banned; an empty clip pool uses the AudioSource clip.",
                MessageType.Info);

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
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Authored Spawn Candidates", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("spawnCandidates"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("playerCamera"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("visibilityObstructionMask"));
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("minimumPlayerClearance"), "Minimum Player Clearance", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("recentSpawnMultiplier"), "Recent Spawn Multiplier", 0f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("previousVariantMultiplier"), "Previous Variant Multiplier", 0f, 1f);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Candidate Timing", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("candidateDelayMinimum"), "Delay Min", 0f, 2f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("candidateDelayMaximum"), "Delay Max", 0f, 2f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("peripheralDurationMinimum"), "Peripheral Duration Min", 0f, 2f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("peripheralDurationMaximum"), "Peripheral Duration Max", 0f, 2f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("occludedDurationMinimum"), "Occluded Duration Min", 0f, 2f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("occludedDurationMaximum"), "Occluded Duration Max", 0f, 2f);
            EditorGUILayout.HelpBox(
                "When spawn candidates are authored, the entity uses bounded Peripheral or Partially Occluded glimpses. An empty list keeps the legacy visual-only path.",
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
