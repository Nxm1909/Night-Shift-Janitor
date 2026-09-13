using NightShiftJanitor.Gameplay.Interactables;
using NightShiftJanitor.UI;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    [CustomEditor(typeof(DeferredJumpscareInteractable))]
    public sealed class DeferredJumpscareInteractableEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("interactionPrompt"), new GUIContent("Interaction Prompt"));
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("holdDuration"), "Hold Duration", 0f, 100f);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("stressEmitter"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("jumpscareOverlay"));

            serializedObject.ApplyModifiedProperties();

            DeferredJumpscareInteractable interaction = (DeferredJumpscareInteractable)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Busy", interaction.IsBusy ? "Yes" : "No");
            EditorGUILayout.LabelField("Cooldown locked", interaction.IsCooldownLocked ? "Yes" : "No");
            EditorGUILayout.LabelField("Cooldown remaining", $"{interaction.CooldownRemaining:0.###} s");

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Debug controls", EditorStyles.boldLabel);
                if (GUILayout.Button("Play Rush Visual Only"))
                {
                    interaction.PlayRushVisualOnly();
                }

                if (GUILayout.Button("Reset Fake Task"))
                {
                    interaction.ResetInteractionForDebug();
                }
            }

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to use the debug controls.", MessageType.Info);
            }
        }
    }

    [CustomEditor(typeof(RushJumpscareOverlay))]
    public sealed class RushJumpscareOverlayEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("image"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("canvasGroup"));
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("displayDuration"), "Display Duration", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("fadeOutDuration"), "Fade-out Duration", 0f, 100f);

            serializedObject.ApplyModifiedProperties();

            RushJumpscareOverlay overlay = (RushJumpscareOverlay)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Playing", overlay.IsPlaying ? "Yes" : "No");

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Debug controls", EditorStyles.boldLabel);
                if (GUILayout.Button("Play Rush Preview"))
                {
                    overlay.Play();
                }

                if (GUILayout.Button("Reset Rush Overlay"))
                {
                    overlay.ResetToHidden();
                }
            }

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to use the debug controls.", MessageType.Info);
            }
        }
    }
}
