using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using NightShiftJanitor.Core;

namespace NightShiftJanitor.Gameplay.Stress
{
    [RequireComponent(typeof(Collider))]
    public sealed class StressTriggerZone : MonoBehaviour
    {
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

            onPlayerEntered?.Invoke();

            if (emitter == null)
            {
                Debug.LogWarning($"[StressTriggerZone] '{name}' chưa được gán StressEmitter.", this);
                return;
            }

            // Xử lý cờ triggerOnce
            if (triggerOnce && _hasTriggered)
            {
                return;
            }

            if (triggerOnce)
            {
                _hasTriggered = true;
            }

            // Emitter tự xử lý: nếu continuous sẽ bắt đầu coroutine, nếu one-shot sẽ phát request
            emitter.Trigger();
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
    }
}
