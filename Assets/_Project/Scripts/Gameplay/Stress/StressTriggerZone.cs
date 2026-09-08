using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using NightShiftJanitor.Core;

namespace NightShiftJanitor.Gameplay.Stress
{
    [RequireComponent(typeof(Collider))]
    public sealed class StressTriggerZone : MonoBehaviour
    {
        private static readonly Color IdleGizmoColor = new(0f, 0.8f, 1f, 1f);
        private static readonly Color ActiveGizmoColor = new(1f, 0.75f, 0f, 1f);
        private static readonly Color InvalidGizmoColor = new(1f, 0.2f, 0.2f, 1f);

        [Tooltip("StressEmitter phát event. Tự động tìm ở cha/root nếu để trống.")]
        [SerializeField] private StressEmitter emitter;

        [Tooltip("Nếu bật, sự kiện one-shot chỉ kích hoạt đúng một lần duy nhất trong phiên chơi.")]
        [SerializeField] private bool triggerOnce;

        [Tooltip("Phản hồi khi collider đầu tiên của Player đi vào vùng trigger.")]
        [SerializeField] private UnityEvent onPlayerEntered;

        [Tooltip("Phản hồi khi collider cuối cùng của Player rời vùng trigger.")]
        [SerializeField] private UnityEvent onPlayerExited;

        // Theo dõi các collider thực tế của Player đang ở trong vùng trigger
        private readonly HashSet<Collider> _occupyingColliders = new();
        private bool _hasTriggered;

        public bool HasTriggered => _hasTriggered;

        private void OnDrawGizmos()
        {
            if (!TryGetComponent(out BoxCollider boxCollider))
            {
                return;
            }

            Color previousColor = Gizmos.color;
            Matrix4x4 previousMatrix = Gizmos.matrix;

            Gizmos.color = emitter == null
                ? InvalidGizmoColor
                : Application.isPlaying && _occupyingColliders.Count > 0
                    ? ActiveGizmoColor
                    : IdleGizmoColor;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(boxCollider.center, boxCollider.size);

            Gizmos.color = previousColor;
            Gizmos.matrix = previousMatrix;
        }

        private void Reset()
        {
            if (emitter == null)
            {
                emitter = GetComponentInParent<StressEmitter>();
            }

            var col = GetComponent<Collider>();
            if (col != null)
            {
                col.isTrigger = true;
            }
        }

        private void Awake()
        {
            if (emitter == null)
            {
                emitter = GetComponentInParent<StressEmitter>();
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null) return;

            // Xác minh collider thuộc về Player (thông qua PlayerController trên PlayerHolder)
            var player = other.GetComponentInParent<PlayerController>();
            if (player == null) return;

            bool isFirstEntry = _occupyingColliders.Count == 0;
            _occupyingColliders.Add(other);

            // Nếu người chơi đã có một collider khác ở trong vùng rồi thì không kích hoạt lại
            if (!isFirstEntry) return;

            LogDebug($"Player entered event '{GetEventName()}' through zone '{name}'.");
            onPlayerEntered?.Invoke();

            if (emitter == null)
            {
                Debug.LogWarning($"[StressTriggerZone] '{name}' chưa được gán StressEmitter.", this);
                return;
            }

            // Xử lý cờ triggerOnce
            if (triggerOnce && _hasTriggered)
            {
                LogDebug($"Event '{GetEventName()}' was skipped because Trigger Once is already consumed.");
                return;
            }

            if (triggerOnce)
            {
                _hasTriggered = true;
            }

            // Emitter tự xử lý: continuous bắt đầu coroutine, one-shot áp dụng ngay.
            emitter.Trigger();
            LogDebug($"Event activation started for '{GetEventName()}'; xem StressEmitter.LastApplyResult để biết kết quả.");
        }

        private void OnTriggerExit(Collider other)
        {
            if (other == null) return;

            if (_occupyingColliders.Remove(other))
            {
                // Dọn dẹp các collider có thể bị destroy/disable đột ngột
                _occupyingColliders.RemoveWhere(c => c == null || !c.enabled || !c.gameObject.activeInHierarchy);

                // Chỉ khi collider CUỐI CÙNG của player rời khỏi vùng thì mới ngắt continuous stress
                if (_occupyingColliders.Count == 0)
                {
                    LogDebug($"Player exited event '{GetEventName()}' through zone '{name}'.");
                    onPlayerExited?.Invoke();
                    if (emitter != null)
                    {
                        emitter.SetContinuousActive(false);
                    }
                }
            }
        }

        private void OnDisable()
        {
            // Tránh rò rỉ coroutine continuous nếu zone hoặc GameObject bị disable khi player đang đứng trong đó
            if (_occupyingColliders.Count > 0)
            {
                LogDebug($"Zone '{name}' was disabled while Player occupied event '{GetEventName()}'.");
                _occupyingColliders.Clear();
                onPlayerExited?.Invoke();
                if (emitter != null)
                {
                    emitter.SetContinuousActive(false);
                }
            }
        }

        /// <summary>
        /// Cho phép reset cờ triggerOnce nếu cần tái sử dụng qua script khác hoặc chuyển ca/ngày.
        /// </summary>
        public void ResetTrigger()
        {
            _hasTriggered = false;
        }

        private string GetEventName()
        {
            return emitter != null ? emitter.gameObject.name : transform.parent != null ? transform.parent.name : name;
        }

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private void LogDebug(string message)
        {
            Debug.Log($"[StressTriggerZone] {message}", this);
        }
    }
}
