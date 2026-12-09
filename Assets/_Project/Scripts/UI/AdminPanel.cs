using System;
using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Hidden test panel: hold the SETTINGS title for three seconds. Teleports the player in front of the shift's AR QR
    /// codes and can bring a used code back, so the AR task can be tested without searching the map. Nothing in the
    /// game points to it.
    /// </summary>
    public sealed class AdminPanel : MonoBehaviour
    {
        static AdminPanel _instance;

        Action _closeMenus;
        RectTransform _list;
        Text _info;
        Font _font;

        /// <summary>Makes <paramref name="target"/> open the panel after a three-second hold. <paramref name="closeMenus"/>
        /// closes the settings / pause screens and resumes the game after a teleport.</summary>
        public static void AttachTrigger(GameObject target, Action closeMenus)
        {
            if (target == null) return;
            if (target.TryGetComponent(out Graphic graphic)) graphic.raycastTarget = true;
            var trigger = target.GetComponent<AdminHoldTrigger>() ?? target.AddComponent<AdminHoldTrigger>();
            trigger.CloseMenus = closeMenus;
        }

        public static void Show(Action closeMenus)
        {
            if (_instance == null)
            {
                var go = new GameObject("Admin Panel");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<AdminPanel>();
                _instance.Build();
            }
            _instance._closeMenus = closeMenus;
            _instance.gameObject.SetActive(true);
            _instance.Refresh();
        }

        void Build()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();

            var dim = Box("Dim", transform, Vector2.zero, Vector2.one, new Color(0f, 0f, 0f, 0.6f));
            var panel = Box("Panel", dim, new Vector2(0.22f, 0.1f), new Vector2(0.78f, 0.9f), new Color(0.05f, 0.06f, 0.07f, 0.96f));
            Label("Title", panel, new Vector2(0.04f, 0.88f), new Vector2(0.96f, 0.98f), "ADMIN · TEST NHIỆM VỤ AR", 40, TextAnchor.MiddleLeft,
                new Color(1f, 0.35f, 0.3f));
            _info = Label("Info", panel, new Vector2(0.04f, 0.68f), new Vector2(0.96f, 0.88f), "", 26, TextAnchor.UpperLeft, new Color(0.85f, 0.85f, 0.82f));
            _list = Box("List", panel, new Vector2(0.04f, 0.16f), new Vector2(0.96f, 0.66f), Color.clear);
            var list = _list.gameObject.AddComponent<VerticalLayoutGroup>();
            list.spacing = 14f;
            list.childForceExpandHeight = false;
            list.childControlHeight = true;
            list.childControlWidth = true;
            Button(panel, "Đóng", new Vector2(0.7f, 0.03f), new Vector2(0.96f, 0.13f), () => gameObject.SetActive(false));
        }

        void Refresh()
        {
            foreach (Transform child in _list) Destroy(child.gameObject);
            var boards = FindObjectsByType<ArQrBoard>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(b => b.Group).ToList();
            var run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            var lines = new List<string>
            {
                $"Ngày {(run != null ? run.currentDay : 0)} · mã QR ca này: {(ArQrBoard.UsedThisShift ? "ĐÃ DÙNG (đang ẩn)" : "chưa dùng")}",
                $"Người chơi: {(FindFirstObjectByType<PlayerMovement>() != null ? "có" : "chưa vào ca")}",
            };
            foreach (var board in boards)
                lines.Add($"• {GroupName(board.Group)}: {(board.Placed ? $"{board.AreaName} ({(board.CurrentSpot != null ? board.CurrentSpot.name : "?")})" : "chưa đặt (ca chưa bắt đầu)")}");
            _info.text = string.Join("\n", lines);

            foreach (var board in boards)
            {
                var target = board;
                ListButton($"Tele tới mã QR {GroupName(board.Group)}", () => Teleport(target));
            }
            ListButton("Hiện lại mã QR ca này (test lại)", ResetCodes);
            if (boards.Count == 0) ListButton("Không có mã QR nào trong scene", () => { });
        }

        static string GroupName(string group) => group == "san-truong" ? "sân trường" : group == "tang-10" ? "tầng 10" : group;

        void Teleport(ArQrBoard board)
        {
            var movement = FindFirstObjectByType<PlayerMovement>();
            if (movement == null)
            {
                _info.text = "Chưa có người chơi: hãy vào ca rồi mở lại panel (giữ tiêu đề CÀI ĐẶT trong menu tạm dừng).";
                return;
            }
            if (!board.Placed) board.Relocate();
            if (ArQrBoard.UsedThisShift) ResetCodes();

            Transform player = movement.transform;
            Vector3 qr = board.transform.position;
            Vector3 outward = -board.transform.forward;   // the code's Quad faces -Z, out of its surface
            Vector3 flat = Vector3.ProjectOnPlane(outward, Vector3.up);
            Vector3 stand = flat.sqrMagnitude > 0.25f
                ? qr + flat.normalized * 1.3f
                : qr + Vector3.ProjectOnPlane(board.transform.right, Vector3.up).normalized * 1.3f;   // code on a floor or ceiling
            float startY = outward.y < -0.7f ? qr.y - 0.3f : qr.y + (outward.y > 0.7f ? 1f : 0.2f);
            if (Physics.Raycast(new Vector3(stand.x, startY, stand.z), Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore))
                stand = hit.point + Vector3.up * 0.05f;
            else stand.y = qr.y - 1.2f;

            Vector3 look = Vector3.ProjectOnPlane(qr - stand, Vector3.up);
            Quaternion yaw = look.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(look.normalized, Vector3.up) : player.rotation;
            var controller = player.GetComponent<CharacterController>();
            bool enabled = controller != null && controller.enabled;
            if (enabled) controller.enabled = false;
            player.SetPositionAndRotation(stand, yaw);
            if (enabled) controller.enabled = true;
            Physics.SyncTransforms();
            LightingModeController.NotifyTeleported(player);
            Debug.Log($"[Admin] teleported to the AR code ({board.Group}, {board.AreaName}) at {stand}");

            gameObject.SetActive(false);
            _closeMenus?.Invoke();
        }

        void ResetCodes()
        {
            var run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            if (run != null) run.arRewardDay = 0;
            ArQrBoard.RefreshAll();
            Refresh();
        }

        // ── UI helpers ─────────────────────────────────────────────────────────

        RectTransform Box(string name, Transform parent, Vector2 min, Vector2 max, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = color.a > 0f;
            return rect;
        }

        Text Label(string name, Transform parent, Vector2 min, Vector2 max, string text, int size, TextAnchor anchor, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var label = go.GetComponent<Text>();
            label.font = _font;
            label.fontSize = size;
            label.alignment = anchor;
            label.color = color;
            label.text = text;
            label.raycastTarget = false;
            return label;
        }

        void Button(Transform parent, string text, Vector2 min, Vector2 max, Action onClick)
        {
            var rect = Box("Button " + text, parent, min, max, new Color(0.16f, 0.18f, 0.2f, 1f));
            rect.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick());
            Label("Text", rect, Vector2.zero, Vector2.one, text, 30, TextAnchor.MiddleCenter, Color.white);
        }

        void ListButton(string text, Action onClick)
        {
            var rect = Box("Button " + text, _list, Vector2.zero, Vector2.one, new Color(0.16f, 0.18f, 0.2f, 1f));
            rect.gameObject.AddComponent<LayoutElement>().preferredHeight = 90f;
            rect.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick());
            Label("Text", rect, new Vector2(0.03f, 0f), new Vector2(0.97f, 1f), text, 32, TextAnchor.MiddleLeft, Color.white);
        }
    }

    /// <summary>Opens the admin panel after the target is held for three seconds (unscaled: the game is paused).</summary>
    sealed class AdminHoldTrigger : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        const float HoldSeconds = 3f;
        public Action CloseMenus;
        float _downAt = -1f;

        public void OnPointerDown(PointerEventData eventData) => _downAt = Time.unscaledTime;
        public void OnPointerUp(PointerEventData eventData) => _downAt = -1f;
        public void OnPointerExit(PointerEventData eventData) => _downAt = -1f;
        void OnDisable() => _downAt = -1f;

        void Update()
        {
            if (_downAt < 0f || Time.unscaledTime - _downAt < HoldSeconds) return;
            _downAt = -1f;
#if UNITY_ANDROID && !UNITY_EDITOR
            Handheld.Vibrate();
#endif
            AdminPanel.Show(CloseMenus);
        }
    }
}
