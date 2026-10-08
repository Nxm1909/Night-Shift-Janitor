using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    [CustomEditor(typeof(AbnormalArea))]
    public sealed class AbnormalAreaEditor : UnityEditor.Editor
    {
        private SerializedProperty bounds;
        private SerializedProperty protectedBounds;
        private bool editBoundsInScene;

        private void OnEnable()
        {
            bounds = serializedObject.FindProperty("bounds");
            protectedBounds = serializedObject.FindProperty("protectedBounds");
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();

            string label = editBoundsInScene
                ? "Finish Editing Area Bounds"
                : "Edit Area Bounds In Scene";
            bool nextEditState = GUILayout.Toggle(editBoundsInScene, label, "Button");
            if (nextEditState == editBoundsInScene)
            {
                return;
            }

            editBoundsInScene = nextEditState;
            SceneView.RepaintAll();
        }

        private void OnSceneGUI()
        {
            if (!editBoundsInScene)
            {
                return;
            }

            serializedObject.Update();
            DrawBoundsHandles(bounds, new Color(0.1f, 0.8f, 1f, 0.9f));
            DrawBoundsHandles(protectedBounds, new Color(1f, 0.35f, 0.1f, 0.9f));
            serializedObject.ApplyModifiedProperties();
        }

        private void DrawBoundsHandles(SerializedProperty list, Color color)
        {
            if (list == null)
            {
                return;
            }

            AbnormalArea area = (AbnormalArea)target;
            for (int index = 0; index < list.arraySize; index++)
            {
                SerializedProperty element = list.GetArrayElementAtIndex(index);
                SerializedProperty center = element.FindPropertyRelative("m_Center");
                SerializedProperty extent = element.FindPropertyRelative("m_Extent");
                if (center == null || extent == null)
                {
                    continue;
                }

                BoxBoundsHandle handle = new BoxBoundsHandle
                {
                    center = center.vector3Value,
                    size = extent.vector3Value * 2f
                };

                Handles.color = color;
                Matrix4x4 previousMatrix = Handles.matrix;
                Handles.matrix = area.transform.localToWorldMatrix;
                EditorGUI.BeginChangeCheck();
                handle.DrawHandle();
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(area, "Resize Abnormal Area");
                    center.vector3Value = handle.center;
                    extent.vector3Value = Vector3.Max(handle.size * 0.5f, Vector3.one * 0.01f);
                }

                Handles.matrix = previousMatrix;
            }
        }
    }
}
