using DG.Tweening;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class MovingTableAnimation : MonoBehaviour, ITriggerEventAnimation
    {
        [SerializeField] private Transform[] deskParts;
        [SerializeField] private Transform[] chairParts;
        [SerializeField, Min(0f)] private float deskDistance = 1.2f;
        [SerializeField, Min(0f)] private float chairDistance = 0.9f;
        [SerializeField, Min(0.01f)] private float duration = 0.35f;
        [SerializeField] private Ease ease = Ease.OutQuad;

        private Vector3[] _initialDeskPositions;
        private Vector3[] _initialChairPositions;
        private Vector2 _deskDirection;
        private Vector2 _chairDirection;
        private Sequence _motionSequence;
        private bool _initialized;

        private void Awake()
        {
            ResolveParts();
            _initialDeskPositions = CapturePositions(deskParts);
            _initialChairPositions = CapturePositions(chairParts);
            _initialized = HasValidPart(deskParts) || HasValidPart(chairParts);
            if (!_initialized)
            {
                Debug.LogWarning($"[{nameof(MovingTableAnimation)}] '{name}' found no desk or chair parts to animate.", this);
                return;
            }

            ResolveDirections();
        }

        private void OnDisable()
        {
            ResetToInitialState();
        }

        public void Play()
        {
            if (!_initialized)
            {
                return;
            }

            ResetToInitialState();

            _motionSequence = DOTween.Sequence().SetTarget(this);
            AppendGroup(_motionSequence, deskParts, _initialDeskPositions, _deskDirection, deskDistance);
            AppendGroup(_motionSequence, chairParts, _initialChairPositions, _chairDirection, chairDistance);
        }

        public void ResetToInitialState()
        {
            _motionSequence?.Kill();
            _motionSequence = null;

            RestorePositions(deskParts, _initialDeskPositions);
            RestorePositions(chairParts, _initialChairPositions);
        }

        private void ResolveParts()
        {
            if ((deskParts == null || deskParts.Length == 0) && (chairParts == null || chairParts.Length == 0))
            {
                var desks = new System.Collections.Generic.List<Transform>();
                var chairs = new System.Collections.Generic.List<Transform>();

                foreach (Transform candidate in GetComponentsInChildren<Transform>(true))
                {
                    if (candidate.name == "DeskWood_L" || candidate.name == "DeskMetal_L")
                    {
                        desks.Add(candidate);
                    }
                    else if (candidate.name == "ChairWood_L" || candidate.name == "ChairMetal_L")
                    {
                        chairs.Add(candidate);
                    }
                }

                deskParts = desks.ToArray();
                chairParts = chairs.ToArray();
            }
        }

        private void ResolveDirections()
        {
            const float minimumSeparation = 0.0001f;
            if (!TryGetGroupBounds(deskParts, out Bounds deskBounds)
                || !TryGetGroupBounds(chairParts, out Bounds chairBounds))
            {
                _deskDirection = Vector2.up;
                _chairDirection = -_deskDirection;
                Debug.LogWarning(
                    $"[{nameof(MovingTableAnimation)}] '{name}' could not resolve renderer bounds for both groups; "
                    + "using fixed forward/backward directions.",
                    this);
                return;
            }

            Vector2 separation = new Vector2(
                deskBounds.center.x - chairBounds.center.x,
                deskBounds.center.z - chairBounds.center.z);
            if (separation.sqrMagnitude <= minimumSeparation)
            {
                _deskDirection = Vector2.up;
                _chairDirection = -_deskDirection;
                Debug.LogWarning(
                    $"[{nameof(MovingTableAnimation)}] '{name}' has coincident desk/chair renderer centers; "
                    + "using fixed forward/backward directions.",
                    this);
                return;
            }

            _deskDirection = separation.normalized;
            _chairDirection = -_deskDirection;
        }

        private static bool TryGetGroupBounds(Transform[] parts, out Bounds bounds)
        {
            bounds = default;
            bool hasBounds = false;
            if (parts == null)
            {
                return false;
            }

            foreach (Transform part in parts)
            {
                if (part == null)
                {
                    continue;
                }

                foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer == null)
                    {
                        continue;
                    }

                    if (!hasBounds)
                    {
                        bounds = renderer.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(renderer.bounds);
                    }
                }
            }

            return hasBounds;
        }

        private void AppendGroup(Sequence sequence, Transform[] parts, Vector3[] initialPositions, Vector2 direction, float distance)
        {
            if (parts == null || initialPositions == null)
            {
                return;
            }

            Vector3 offset = new Vector3(direction.x, 0f, direction.y) * distance;
            int count = Mathf.Min(parts.Length, initialPositions.Length);
            for (int index = 0; index < count; index++)
            {
                if (parts[index] != null)
                {
                    sequence.Join(parts[index].DOMove(initialPositions[index] + offset, duration).SetEase(ease));
                }
            }
        }

        private static Vector3[] CapturePositions(Transform[] parts)
        {
            if (parts == null)
            {
                return System.Array.Empty<Vector3>();
            }

            var positions = new Vector3[parts.Length];
            for (int index = 0; index < parts.Length; index++)
            {
                if (parts[index] != null)
                {
                    positions[index] = parts[index].position;
                }
            }

            return positions;
        }

        private static bool HasValidPart(Transform[] parts)
        {
            if (parts == null)
            {
                return false;
            }

            foreach (Transform part in parts)
            {
                if (part != null)
                {
                    return true;
                }
            }

            return false;
        }

        private static void RestorePositions(Transform[] parts, Vector3[] positions)
        {
            if (parts == null || positions == null)
            {
                return;
            }

            int count = Mathf.Min(parts.Length, positions.Length);
            for (int index = 0; index < count; index++)
            {
                if (parts[index] != null)
                {
                    parts[index].position = positions[index];
                }
            }
        }
    }
}
