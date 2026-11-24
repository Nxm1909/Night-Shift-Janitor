using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    [CustomEditor(typeof(StressSystem))]
    public sealed class StressSystemEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawDefaultInspector();
            serializedObject.ApplyModifiedProperties();

            var system = (StressSystem)target;
            StressApplyResult result = system.LastApplyResult;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Ready", system.IsReady ? "Yes" : "No");
            EditorGUILayout.LabelField("Stress", $"{system.CurrentStress} ({system.CurrentLevel})");
            EditorGUILayout.LabelField("Last result", result.Status.ToString());
            EditorGUILayout.LabelField("Transition", $"{result.Previous} -> {result.Current} (delta {result.AppliedDelta})");

            if (result.CooldownGroup != null)
            {
                EditorGUILayout.LabelField(
                    "Cooldown remaining",
                    $"{system.GetCooldownRemaining(result.CooldownGroup):0.###} s");
            }

            if (!system.IsReady)
            {
                EditorGUILayout.HelpBox("StressSystem chưa sẵn sàng. Kiểm tra StressSettings và Console.", MessageType.Warning);
            }
        }
    }

    [CustomEditor(typeof(StressEmitter))]
    public sealed class StressEmitterEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawDefaultInspector();
            serializedObject.ApplyModifiedProperties();

            var emitter = (StressEmitter)target;
            StressApplyResult result = emitter.LastApplyResult;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Target", emitter.StressSystem != null ? emitter.StressSystem.name : "Missing");
            EditorGUILayout.LabelField("Definition", emitter.Definition != null ? emitter.Definition.name : "Missing");
            EditorGUILayout.LabelField("Phase", emitter.Phase.ToString());
            EditorGUILayout.LabelField("Last result", result.Status.ToString());
            EditorGUILayout.LabelField("Transition", $"{result.Previous} -> {result.Current} (delta {result.AppliedDelta})");

            if (emitter.StressSystem == null || emitter.Definition == null)
            {
                EditorGUILayout.HelpBox("StressEmitter cần cả StressSystem và StressEventDefinition.", MessageType.Error);
            }
        }
    }
}
