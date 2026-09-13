using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    [CustomEditor(typeof(MovingTableAnimation))]
    [CanEditMultipleObjects]
    public sealed class MovingTableAnimationEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("deskParts"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("chairParts"), true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Movement", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("deskDistance"), "Desk Distance", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("chairDistance"), "Chair Distance", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("duration"), "Duration", -100f, 100f);

            SerializedProperty useAuthoredDirection = serializedObject.FindProperty("useAuthoredMoveDirection");
            EditorGUILayout.PropertyField(useAuthoredDirection, new GUIContent("Use Authored Move Direction"));
            using (new EditorGUI.DisabledScope(!useAuthoredDirection.boolValue))
            {
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("deskMoveDirectionDegrees"), "Desk Direction (degrees)", -360f, 360f);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Rotation", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("deskYawDegrees"), "Desk Yaw (degrees)", -360f, 360f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("chairYawDegrees"), "Chair Yaw (degrees)", -360f, 360f);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ease"));

            serializedObject.ApplyModifiedProperties();
        }
    }

    [CustomEditor(typeof(FallingClockAnimation))]
    [CanEditMultipleObjects]
    public sealed class FallingClockAnimationEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("visualTarget"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("landingSurface"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Fall and Slide", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("duration"), "Fall Duration", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("slideDistance"), "Slide Distance", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("slideDuration"), "Slide Duration", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("groundClearance"), "Ground Clearance", -100f, 100f);

            SerializedProperty useRandomSlideDirection = serializedObject.FindProperty("useRandomSlideDirection");
            EditorGUILayout.PropertyField(useRandomSlideDirection, new GUIContent("Use Random Slide Direction"));
            using (new EditorGUI.DisabledScope(useRandomSlideDirection.boolValue))
            {
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("slideDirectionDegrees"), "Slide Direction (degrees)", -360f, 360f);
            }

            SerializedProperty useCustomSlideOffset = serializedObject.FindProperty("useCustomSlideOffset");
            EditorGUILayout.PropertyField(useCustomSlideOffset, new GUIContent("Use Custom Slide Offset"));
            using (new EditorGUI.DisabledScope(!useCustomSlideOffset.boolValue))
            {
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("slideOffsetX"), "Slide Offset X", -100f, 100f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("slideOffsetZ"), "Slide Offset Z", -100f, 100f);
            }

            EditorGUILayout.PropertyField(
                serializedObject.FindProperty("disableSlide"),
                new GUIContent("Disable Slide"));

            EditorGUILayout.Space();
            StressAnimationTuningInspector.DrawVector3Sliders(
                serializedObject.FindProperty("localRotationOffset"), "Final Rotation Offset", -360f, 360f);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ease"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("slideEase"));

            serializedObject.ApplyModifiedProperties();
        }
    }

    [CustomEditor(typeof(LightFlickerAnimation))]
    [CanEditMultipleObjects]
    public sealed class LightFlickerAnimationEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("emissiveRenderer"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("targetLight"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Flicker", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawIntSlider(
                serializedObject.FindProperty("pulseCount"), "Pulse Count", -100, 100);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("pulseInterval"), "Pulse Interval", -100f, 100f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Created Light", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("createdLightIntensity"), "Intensity", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("createdLightRange"), "Range", -100f, 100f);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("createdLightColor"));

            serializedObject.ApplyModifiedProperties();
        }
    }

    internal static class StressAnimationTuningInspector
    {
        private const float NumberFieldWidth = 64f;

        public static void DrawFloatSlider(SerializedProperty property, string label, float minimum, float maximum)
        {
            Rect row = EditorGUILayout.GetControlRect();
            GUIContent content = new(label);
            EditorGUI.BeginProperty(row, content, property);

            float value = DrawFloatSliderAtRect(
                row,
                label,
                property.floatValue,
                minimum,
                maximum,
                property.hasMultipleDifferentValues,
                out bool changed);
            if (changed)
            {
                property.floatValue = value;
            }

            EditorGUI.EndProperty();
        }

        public static void DrawIntSlider(SerializedProperty property, string label, int minimum, int maximum)
        {
            Rect row = EditorGUILayout.GetControlRect();
            GUIContent content = new(label);
            EditorGUI.BeginProperty(row, content, property);

            float sliderValue = DrawFloatSliderAtRect(
                row,
                label,
                property.intValue,
                minimum,
                maximum,
                property.hasMultipleDifferentValues,
                out bool changed,
                true);
            if (changed)
            {
                property.intValue = Mathf.RoundToInt(sliderValue);
            }

            EditorGUI.EndProperty();
        }

        public static void DrawVector3Sliders(SerializedProperty property, string label, float minimum, float maximum)
        {
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
            EditorGUI.indentLevel++;

            Vector3 value = property.vector3Value;
            bool changed = false;
            value.x = DrawFloatSliderRow("X", value.x, minimum, maximum, property.hasMultipleDifferentValues, out bool xChanged);
            value.y = DrawFloatSliderRow("Y", value.y, minimum, maximum, property.hasMultipleDifferentValues, out bool yChanged);
            value.z = DrawFloatSliderRow("Z", value.z, minimum, maximum, property.hasMultipleDifferentValues, out bool zChanged);
            changed = xChanged || yChanged || zChanged;
            if (changed)
            {
                property.vector3Value = value;
            }

            EditorGUI.indentLevel--;
        }

        private static float DrawFloatSliderRow(
            string label,
            float value,
            float minimum,
            float maximum,
            bool hasMixedValue,
            out bool changed,
            bool wholeNumbers = false)
        {
            Rect row = EditorGUILayout.GetControlRect();
            return DrawFloatSliderAtRect(row, label, value, minimum, maximum, hasMixedValue, out changed, wholeNumbers);
        }

        private static float DrawFloatSliderAtRect(
            Rect row,
            string label,
            float value,
            float minimum,
            float maximum,
            bool hasMixedValue,
            out bool changed,
            bool wholeNumbers = false)
        {
            Rect labelRect = new(row.x, row.y, EditorGUIUtility.labelWidth, row.height);
            Rect valueRect = new(row.x + EditorGUIUtility.labelWidth, row.y, row.width - EditorGUIUtility.labelWidth, row.height);
            Rect numberRect = new(valueRect.xMax - NumberFieldWidth, valueRect.y, NumberFieldWidth, valueRect.height);
            Rect sliderRect = new(valueRect.x, valueRect.y, valueRect.width - NumberFieldWidth - 4f, valueRect.height);

            EditorGUI.LabelField(labelRect, label);
            bool previousMixedValue = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = hasMixedValue;

            EditorGUI.BeginChangeCheck();
            float sliderValue = GUI.HorizontalSlider(sliderRect, Mathf.Clamp(value, minimum, maximum), minimum, maximum);
            bool sliderChanged = EditorGUI.EndChangeCheck();

            EditorGUI.BeginChangeCheck();
            float numberValue = wholeNumbers
                ? EditorGUI.IntField(numberRect, Mathf.RoundToInt(value))
                : EditorGUI.FloatField(numberRect, value);
            bool numberChanged = EditorGUI.EndChangeCheck();

            EditorGUI.showMixedValue = previousMixedValue;
            changed = sliderChanged || numberChanged;
            if (sliderChanged)
            {
                return wholeNumbers ? Mathf.Round(sliderValue) : sliderValue;
            }

            return numberChanged ? Mathf.Clamp(numberValue, minimum, maximum) : value;
        }
    }
}
