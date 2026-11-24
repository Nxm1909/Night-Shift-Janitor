#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using NightShiftJanitor.Gameplay.Economy;

namespace NightShiftJanitor.EditorTools
{
    [CustomEditor(typeof(EconomySystem))]
    public class EconomySystemEditor : UnityEditor.Editor
    {
        private int customAmount = 50;
        private string testReason = "Editor Test";

        public override void OnInspectorGUI()
        {
            EconomySystem economy = (EconomySystem)target;

            // 1. HIỂN THỊ NÚT BẤM TRỰC TIẾP LÊN TRÊN CÙNG COMPONENT
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("🎮 BẢNG TEST TIỀN TỆ (PLAY MODE)", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("▶️ Hãy bấm nút PLAY game để sử dụng các nút cộng/trừ tiền.", MessageType.Info);
            }
            else
            {
                // Box hiển thị số tiền hiện tại
                GUIStyle balanceBox = new GUIStyle(EditorStyles.helpBox)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
                EditorGUILayout.LabelField($"💰 Số dư ví hiện tại: ${economy.CurrentMoney:N0}", balanceBox, GUILayout.Height(28));

                EditorGUILayout.Space(4);

                // Dòng các nút bấm nhanh
                EditorGUILayout.BeginHorizontal();
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f); // Xanh lá
                if (GUILayout.Button("+ $10")) economy.AddMoney(10, testReason);
                if (GUILayout.Button("+ $50")) economy.AddMoney(50, testReason);
                if (GUILayout.Button("+ $100")) economy.AddMoney(100, testReason);
                if (GUILayout.Button("+ $500")) economy.AddMoney(500, testReason);
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                GUI.backgroundColor = new Color(1f, 0.5f, 0.5f); // Đỏ nhạt
                if (GUILayout.Button("- $10")) economy.TrySubtractMoney(10, testReason);
                if (GUILayout.Button("- $50")) economy.TrySubtractMoney(50, testReason);
                if (GUILayout.Button("- $100")) economy.TrySubtractMoney(100, testReason);
                if (GUILayout.Button("- $500")) economy.TrySubtractMoney(500, testReason);
                EditorGUILayout.EndHorizontal();

                GUI.backgroundColor = Color.white;
                EditorGUILayout.Space(6);

                // Nhập số tiền tùy chỉnh
                EditorGUILayout.BeginHorizontal();
                customAmount = EditorGUILayout.IntField("Số tiền:", customAmount);
                GUI.backgroundColor = new Color(0.35f, 0.8f, 1f);
                if (GUILayout.Button($"Cộng (+${customAmount})")) economy.AddMoney(customAmount, testReason);
                GUI.backgroundColor = new Color(1f, 0.65f, 0.3f);
                if (GUILayout.Button($"Trừ (-${customAmount})")) economy.TrySubtractMoney(customAmount, testReason);
                EditorGUILayout.EndHorizontal();

                GUI.backgroundColor = Color.white;
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("", GUI.skin.horizontalSlider); // Đường kẻ phân cách

            // 2. VẼ CÁC TRƯỜNG THUỘC TÍNH MẶC ĐỊNH PHÍA DƯỚI
            DrawDefaultInspector();
        }
    }
}
#endif
