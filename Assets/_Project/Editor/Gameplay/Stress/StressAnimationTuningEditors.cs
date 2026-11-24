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
            EditorGUILayout.PropertyField(
                serializedObject.FindProperty("autoDiscoverSceneFurniture"),
                new GUIContent("Auto Discover Furniture In Current Area"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("furnitureGroups"), true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Movement", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("deskDistance"), "Desk Distance", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("chairDistance"), "Chair Distance", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("duration"), "Duration", 0f, 100f);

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
                serializedObject.FindProperty("duration"), "Fall Duration", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("slideDistance"), "Slide Distance", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("slideDuration"), "Slide Duration", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("groundClearance"), "Ground Clearance", 0f, 100f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Controlled Landing Variation", EditorStyles.boldLabel);
            SerializedProperty controlledVariation = serializedObject.FindProperty("useControlledLandingVariation");
            EditorGUILayout.PropertyField(controlledVariation, new GUIContent("Use Controlled Variation"));
            using (new EditorGUI.DisabledScope(!controlledVariation.boolValue))
            {
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("controlledDelayMinimum"), "Delay Min", 0f, 2f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("controlledDelayMaximum"), "Delay Max", 0f, 2f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("controlledSlideDistanceMinimum"), "Slide Distance Min", 0f, 2f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("controlledSlideDistanceMaximum"), "Slide Distance Max", 0f, 2f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("controlledLandingYawMinimum"), "Landing Yaw Min", -45f, 45f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("controlledLandingYawMaximum"), "Landing Yaw Max", -45f, 45f);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("allowDropOnly"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("allowDropAndSlide"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("authoredSafeSlideDirections"), true);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("minimumPlayerClearance"), "Minimum Player Clearance", 0f, 5f);
            }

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

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Reset", EditorStyles.boldLabel);
            SerializedProperty resetOnlyAfterLookAway = serializedObject.FindProperty("resetOnlyAfterLookAway");
            EditorGUILayout.PropertyField(
                resetOnlyAfterLookAway,
                new GUIContent("Reset Only After Look Away"));
            if (resetOnlyAfterLookAway.boolValue)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("visionDetector"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("playerCamera"));
            }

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
            EditorGUILayout.PropertyField(serializedObject.FindProperty("lightGroups"), true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Group Selection", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawIntSlider(
                serializedObject.FindProperty("minimumAffectedLights"), "Minimum Affected Lights", 1, 20);
            StressAnimationTuningInspector.DrawIntSlider(
                serializedObject.FindProperty("maximumAffectedLights"), "Maximum Affected Lights", 1, 20);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("maximumLightDistance"), "Maximum Light Distance", 0f, 100f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Flicker", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawIntSlider(
                serializedObject.FindProperty("pulseCount"), "Pulse Count", 1, 100);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("pulseInterval"), "Pulse Interval", 0f, 100f);
            StressAnimationTuningInspector.DrawIntSlider(
                serializedObject.FindProperty("unevenPulseCountMinimum"), "Uneven Pulse Min", 1, 20);
            StressAnimationTuningInspector.DrawIntSlider(
                serializedObject.FindProperty("unevenPulseCountMaximum"), "Uneven Pulse Max", 1, 20);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("unevenIntervalMinimum"), "Uneven Interval Min", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("unevenIntervalMaximum"), "Uneven Interval Max", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("cascadeDelayMinimum"), "Cascade Delay Min", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("cascadeDelayMaximum"), "Cascade Delay Max", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("blackoutDurationMinimum"), "Blackout Duration Min", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("blackoutDurationMaximum"), "Blackout Duration Max", 0f, 10f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Pattern Weights", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("unevenFlickerWeight"), "Uneven Flicker", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("cascadeWeight"), "Cascade", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("blackoutBeatWeight"), "Blackout Beat", 0f, 10f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Anti-Repetition", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("recentLightMultiplier"), "Recent Light Multiplier", 0f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("previousPatternMultiplier"), "Previous Pattern Multiplier", 0f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("previousGroupMultiplier"), "Previous Group Multiplier", 0f, 1f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Created Light", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("createdLightIntensity"), "Intensity", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("createdLightRange"), "Range", 0f, 100f);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("createdLightColor"));

            serializedObject.ApplyModifiedProperties();

            LightFlickerAnimation animation = (LightFlickerAnimation)target;
            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Debug controls", EditorStyles.boldLabel);
                if (GUILayout.Button("Play Flicker"))
                {
                    animation.Play();
                }

                if (GUILayout.Button("Reset Light"))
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

    [CustomEditor(typeof(BleedingEventController))]
    public sealed class BleedingEventControllerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.LabelField("References", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("stressSystem"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("initialStressDefinition"), new GUIContent("Initial Stress (+2)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("escalatedStressDefinition"), new GUIContent("Escalated Stress (+4)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ceilingSurface"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("landingSurface"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ceilingBlood"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("fallingBlood"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("floorStain"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("screenOverlay"));
            EditorGUILayout.PropertyField(
                serializedObject.FindProperty("surfaceRegions"),
                new GUIContent("Surface Regions"),
                true);
            EditorGUILayout.HelpBox(
                "Director-managed Bleeding prepares a validated drop pose from these authored regions before activation. Legacy ceiling/landing references remain for prototype Enter/Exit and visual preview.",
                MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Entry and fall", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("entryDelay"), "Entry Delay", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("fallDuration"), "Fall Duration", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("frontOffset"), "Front Offset", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("ceilingClearance"), "Ceiling Clearance", -100f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("floorClearance"), "Floor Clearance", -100f, 100f);
            EditorGUILayout.HelpBox(
                "Signed placement: Front Offset (+forward / -behind), Ceiling Clearance (+hit normal / -opposite), Floor Clearance (+world up / -world down).",
                MessageType.Info);
            EditorGUILayout.PropertyField(
                serializedObject.FindProperty("repeatDrops"),
                new GUIContent("Repeat Drops"));
            using (new EditorGUI.DisabledScope(!serializedObject.FindProperty("repeatDrops").boolValue))
            {
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("dropInterval"), "Drop Interval", 0f, 100f);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Controlled Variation", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("useControlledVariation"));
            using (new EditorGUI.DisabledScope(!serializedObject.FindProperty("useControlledVariation").boolValue))
            {
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("singleDripWeight"), "Single Drip Weight", 0f, 5f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("repeatingDripWeight"), "Repeating Drip Weight", 0f, 5f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("forwardOffsetMinimum"), "Forward Offset Min", 0f, 5f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("forwardOffsetMaximum"), "Forward Offset Max", 0f, 5f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("lateralOffsetMinimum"), "Lateral Offset Min", -2f, 2f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("lateralOffsetMaximum"), "Lateral Offset Max", -2f, 2f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("dropIntervalMinimum"), "Controlled Interval Min", 0.05f, 10f);
                StressAnimationTuningInspector.DrawFloatSlider(
                    serializedObject.FindProperty("dropIntervalMaximum"), "Controlled Interval Max", 0.05f, 10f);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Escalation and overlay", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("escalationTime"), "Escalation / Overlay Start", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("fullOverlayTime"), "Full Overlay Time", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("exitFadeDuration"), "Exit Fade Duration", 0f, 100f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("cooldownDuration"), "Cooldown Duration", 0f, 100f);

            serializedObject.ApplyModifiedProperties();

            BleedingEventController controller = (BleedingEventController)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Active", controller.IsSessionActive ? "Yes" : "No");
            EditorGUILayout.LabelField("Cooldown remaining", $"{controller.CooldownRemaining:0.###} s");
            EditorGUILayout.LabelField("Overlay alpha", $"{controller.OverlayAlpha:0.###}");

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Debug controls", EditorStyles.boldLabel);
                if (GUILayout.Button("Play Visual Only"))
                {
                    controller.PlayVisualOnly();
                }

                if (GUILayout.Button("Start Full Event"))
                {
                    controller.StartFullEventForDebug();
                }

                if (GUILayout.Button("Reset Bleeding Event"))
                {
                    controller.ResetEventForDebug();
                }
            }

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to use the debug controls.", MessageType.Info);
            }
        }
    }

    [CustomEditor(typeof(InsideDarknessAnimation))]
    [CanEditMultipleObjects]
    public sealed class InsideDarknessAnimationEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.LabelField("Darkness Regions", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("darknessRegions"), true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Ramp and Intensity", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("rampDurationMinimum"), "Ramp Min", 0.01f, 5f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("rampDurationMaximum"), "Ramp Max", 0.01f, 5f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("dimIntensityMinimum"), "Dim Intensity Min", 0f, 1f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("dimIntensityMaximum"), "Dim Intensity Max", 0f, 1f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Variant Weights", EditorStyles.boldLabel);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("dimHoldWeight"), "Dim Hold", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("partialBlackoutWeight"), "Partial Blackout", 0f, 10f);
            StressAnimationTuningInspector.DrawFloatSlider(
                serializedObject.FindProperty("recentGroupMultiplier"), "Recent Group Multiplier", 0f, 1f);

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
