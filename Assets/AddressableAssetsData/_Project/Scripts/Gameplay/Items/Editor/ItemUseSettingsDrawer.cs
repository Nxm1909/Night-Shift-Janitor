using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items.Editor
{
    [CustomPropertyDrawer(typeof(ItemUseSettings))]
    public sealed class ItemUseSettingsDrawer : PropertyDrawer
    {
        private const float Spacing = 2f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float height = LineHeight;
            height += HeightOf(property, "kind");
            height += HeightOf(property, "prompt");
            height += HeightOf(property, "holdDuration");
            height += HeightOf(property, "unavailableMessage");
            height += HeightOf(property, "consumesOnSuccess");
            height += KindSpecificHeight(property);
            height += HeightOf(property, "useSfx");
            height += HeightOf(property, "sfxVolume");
            height += HeightOf(property, "sfxFadeOutSeconds");
            height += HeightOf(property, "loopSfxWhileUsing");
            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            Rect row = new(position.x, position.y, position.width, LineHeight);
            EditorGUI.LabelField(row, label, EditorStyles.boldLabel);
            row.y += LineHeight + Spacing;

            Draw(property, "kind", "Kind", ref row);
            Draw(property, "prompt", "Prompt", ref row);
            Draw(property, "holdDuration", "Hold Duration", ref row);
            Draw(property, "unavailableMessage", "Unavailable Message", ref row);
            Draw(property, "consumesOnSuccess", "Consumes On Success", ref row);

            DrawKindSpecificFields(property, ref row);

            Draw(property, "useSfx", "Use SFX", ref row);
            Draw(property, "sfxVolume", "SFX Volume", ref row);
            Draw(property, "sfxFadeOutSeconds", "SFX Fade Out Seconds", ref row);
            Draw(property, "loopSfxWhileUsing", "Loop SFX While Using", ref row);
            EditorGUI.EndProperty();
        }

        private static float LineHeight => EditorGUIUtility.singleLineHeight + Spacing;

        private static float HeightOf(SerializedProperty root, string name)
        {
            SerializedProperty child = root.FindPropertyRelative(name);
            return EditorGUI.GetPropertyHeight(child, true) + Spacing;
        }

        private static float KindSpecificHeight(SerializedProperty property)
        {
            return GetKind(property) switch
            {
                ItemUseKind.ColaSpeed => HeightOf(property, "colaSpeedMultiplier") + HeightOf(property, "colaDurationSeconds"),
                ItemUseKind.PythonSleepy => HeightOf(property, "safeStressTarget") + HeightOf(property, "sleepyDurationSeconds") + HeightOf(property, "sleepyBlurCycleSeconds"),
                ItemUseKind.TeddyStressRelief => HeightOf(property, "stressDefinition"),
                _ => 0f
            };
        }

        private static ItemUseKind GetKind(SerializedProperty property)
        {
            return (ItemUseKind)property.FindPropertyRelative("kind").enumValueIndex;
        }

        private static void DrawKindSpecificFields(SerializedProperty property, ref Rect row)
        {
            switch (GetKind(property))
            {
                case ItemUseKind.ColaSpeed:
                    Draw(property, "colaSpeedMultiplier", "Speed Multiplier", ref row);
                    Draw(property, "colaDurationSeconds", "Duration Seconds", ref row);
                    break;
                case ItemUseKind.PythonSleepy:
                    Draw(property, "safeStressTarget", "Safe Stress Target", ref row);
                    Draw(property, "sleepyDurationSeconds", "Sleepy Duration Seconds", ref row);
                    Draw(property, "sleepyBlurCycleSeconds", "Blur Cycle Seconds", ref row);
                    break;
                case ItemUseKind.TeddyStressRelief:
                    Draw(property, "stressDefinition", "Stress Definition", ref row);
                    break;
            }
        }

        private static void Draw(SerializedProperty root, string name, string label, ref Rect row)
        {
            SerializedProperty child = root.FindPropertyRelative(name);
            float height = EditorGUI.GetPropertyHeight(child, true);
            row.height = height;
            EditorGUI.PropertyField(row, child, new GUIContent(label), true);
            row.y += height + Spacing;
        }
    }
}
