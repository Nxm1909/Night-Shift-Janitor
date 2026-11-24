using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    [CustomEditor(typeof(StressEventAnimationDriver))]
    public sealed class StressEventAnimationDriverEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawDefaultInspector();
            serializedObject.ApplyModifiedProperties();

            var driver = (StressEventAnimationDriver)target;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Emitter", driver.Emitter != null ? driver.Emitter.name : "Missing");
            EditorGUILayout.LabelField(
                "Definition",
                driver.Emitter != null && driver.Emitter.Definition != null
                    ? driver.Emitter.Definition.name
                    : "Missing");
            EditorGUILayout.LabelField("Cooldown remaining", $"{driver.CooldownRemaining:0.###} s");

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Debug controls", EditorStyles.boldLabel);

                if (GUILayout.Button("Trigger event now"))
                {
                    driver.TriggerForDebug();
                }

                if (GUILayout.Button("Play visual only"))
                {
                    driver.PlayVisualOnly();
                }

                if (GUILayout.Button("Reset this event"))
                {
                    driver.ResetEventForDebug();
                }

                if (GUILayout.Button("Reset visual only"))
                {
                    driver.ResetVisual();
                }
            }

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to use the debug controls.", MessageType.Info);
            }
        }
    }
}
