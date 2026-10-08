using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Detection
{
    public sealed class VisionDetector : MonoBehaviour
    {
        private const int GizmoArcSegments = 24;
        private static readonly Color IdleGizmoColor = Color.yellow;
        private static readonly Color DetectedGizmoColor = Color.red;

        [Header("Vision")]
        [Tooltip("Điểm và hướng bắt đầu tầm nhìn. Dùng Transform của object này nếu để trống.")]
        [SerializeField] private Transform viewOrigin = null;

        [Tooltip("Khoảng cách phát hiện tối đa.")]
        [Min(0f)]
        [SerializeField] private float viewDistance = 8f;

        [Tooltip("Tổng góc mở của tầm nhìn, tính bằng độ.")]
        [Range(0f, 360f)]
        [SerializeField] private float viewAngle = 90f;

        [Tooltip("Các layer chứa object có thể được phát hiện.")]
        [SerializeField] private LayerMask targetMask = default;

        [Tooltip("Các layer có thể che khuất tầm nhìn.")]
        [SerializeField] private LayerMask obstacleMask = default;

        [Tooltip("Số giây giữa hai lần kiểm tra tầm nhìn.")]
        [Min(0.02f)]
        [SerializeField] private float detectionInterval = 0.2f;

        [Header("Debug")]
        [SerializeField] private bool showDebugGizmo = true;

        private readonly HashSet<Transform> _visibleTargets = new();
        private readonly HashSet<Transform> _nextVisibleTargets = new();
        private Coroutine _detectionRoutine;

        public event Action<Transform> TargetEntered;
        public event Action<Transform> TargetExited;

        public bool IsVisible(Transform target)
        {
            if (target == null)
            {
                return false;
            }

            foreach (Transform visibleTarget in _visibleTargets)
            {
                if (visibleTarget != null
                    && (visibleTarget == target
                    || visibleTarget.IsChildOf(target)
                    || target.IsChildOf(visibleTarget)))
                {
                    return true;
                }
            }

            return false;
        }

        private Transform ViewOrigin => viewOrigin != null ? viewOrigin : transform;

        private void OnEnable()
        {
            _detectionRoutine = StartCoroutine(DetectionLoop());
        }

        private void OnDisable()
        {
            if (_detectionRoutine != null)
            {
                StopCoroutine(_detectionRoutine);
                _detectionRoutine = null;
            }

            ClearVisibleTargets();
        }

        private void OnValidate()
        {
            viewDistance = Mathf.Max(0f, viewDistance);
            viewAngle = Mathf.Clamp(viewAngle, 0f, 360f);
            detectionInterval = Mathf.Max(0.02f, detectionInterval);
        }

        private IEnumerator DetectionLoop()
        {
            // Cho các subscriber hoàn tất OnEnable trước lần Enter đầu tiên.
            yield return null;

            var wait = new WaitForSeconds(detectionInterval);

            while (true)
            {
                DetectTargets();
                yield return wait;
            }
        }

        private void DetectTargets()
        {
            Transform origin = ViewOrigin;
            Collider[] candidates = Physics.OverlapSphere(
                origin.position,
                viewDistance,
                targetMask,
                QueryTriggerInteraction.Collide);

            _nextVisibleTargets.Clear();

            foreach (Collider candidate in candidates)
            {
                Transform target = ResolveTarget(candidate);
                if (target == null
                    || target == transform
                    || target.IsChildOf(transform)
                    || transform.IsChildOf(target))
                {
                    continue;
                }

                Vector3 toTarget = candidate.bounds.center - origin.position;
                float distance = toTarget.magnitude;

                if (distance > Mathf.Epsilon)
                {
                    Vector3 direction = toTarget / distance;
                    if (Vector3.Angle(origin.forward, direction) > viewAngle * 0.5f)
                    {
                        continue;
                    }

                    if (Physics.Raycast(
                            origin.position,
                            direction,
                            distance,
                            obstacleMask,
                            QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                }

                _nextVisibleTargets.Add(target);
            }

            foreach (Transform target in _nextVisibleTargets)
            {
                if (!_visibleTargets.Contains(target))
                {
                    TargetEntered?.Invoke(target);
                }
            }

            foreach (Transform target in _visibleTargets)
            {
                if (target != null && !_nextVisibleTargets.Contains(target))
                {
                    TargetExited?.Invoke(target);
                }
            }

            _visibleTargets.Clear();
            _visibleTargets.UnionWith(_nextVisibleTargets);
        }

        private static Transform ResolveTarget(Collider candidate)
        {
            return candidate.attachedRigidbody != null
                ? candidate.attachedRigidbody.transform
                : candidate.transform;
        }

        private void ClearVisibleTargets()
        {
            foreach (Transform target in _visibleTargets)
            {
                if (target != null)
                {
                    TargetExited?.Invoke(target);
                }
            }

            _visibleTargets.Clear();
            _nextVisibleTargets.Clear();
        }

        private void OnDrawGizmos()
        {
            if (!showDebugGizmo)
            {
                return;
            }

            Transform origin = ViewOrigin;
            Color previousColor = Gizmos.color;
            Gizmos.color = Application.isPlaying && _visibleTargets.Count > 0
                ? DetectedGizmoColor
                : IdleGizmoColor;

            Gizmos.DrawWireSphere(origin.position, viewDistance);

            float halfAngle = viewAngle * 0.5f;
            Vector3 previousDirection = Quaternion.AngleAxis(-halfAngle, origin.up) * origin.forward;
            Gizmos.DrawLine(origin.position, origin.position + previousDirection * viewDistance);

            for (int i = 1; i <= GizmoArcSegments; i++)
            {
                float angle = Mathf.Lerp(-halfAngle, halfAngle, i / (float)GizmoArcSegments);
                Vector3 direction = Quaternion.AngleAxis(angle, origin.up) * origin.forward;

                Gizmos.DrawLine(
                    origin.position + previousDirection * viewDistance,
                    origin.position + direction * viewDistance);

                previousDirection = direction;
            }

            Gizmos.DrawLine(origin.position, origin.position + previousDirection * viewDistance);

            foreach (Transform target in _visibleTargets)
            {
                if (target != null)
                {
                    Gizmos.DrawLine(origin.position, target.position);
                }
            }

            Gizmos.color = previousColor;
        }
    }
}
