using DG.Tweening;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class MovingTableAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        [SerializeField] private Transform[] deskParts;
        [SerializeField] private Transform[] chairParts;
        [SerializeField] private float deskDistance = 1.2f;
        [SerializeField] private float chairDistance = 0.9f;
        [SerializeField, Min(0.01f)] private float duration = 0.35f;
        [SerializeField] private bool useAuthoredMoveDirection;
        [SerializeField] private float deskMoveDirectionDegrees;
        [SerializeField] private float deskYawDegrees = 20f;
        [SerializeField] private float chairYawDegrees = -20f;
        [SerializeField] private Ease ease = Ease.OutQuad;

        private Vector3[] _initialDeskPositions;
        private Vector3[] _initialChairPositions;
        private Quaternion[] _initialDeskRotations;
        private Quaternion[] _initialChairRotations;
        private Vector2 _deskDirection;
        private Vector2 _chairDirection;
        private Sequence _motionSequence;
        private bool _initialized;
        private bool _prepared;

        private void Awake()
        {
            ResolveParts();
            _initialDeskPositions = CapturePositions(deskParts);
            _initialChairPositions = CapturePositions(chairParts);
            _initialDeskRotations = CaptureRotations(deskParts);
            _initialChairRotations = CaptureRotations(chairParts);
            _initialized = HasValidPart(deskParts) || HasValidPart(chairParts);
            if (!_initialized)
            {
                Debug.LogWarning($"[{nameof(MovingTableAnimation)}] '{name}' found no desk or chair parts to animate.", this);
                return;
            }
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
            ResolveDirections();

            _motionSequence = DOTween.Sequence().SetTarget(this);
            AppendGroup(
                _motionSequence,
                deskParts,
                _initialDeskPositions,
                _initialDeskRotations,
                _deskDirection,
                deskDistance,
                deskYawDegrees);
            AppendGroup(
                _motionSequence,
                chairParts,
                _initialChairPositions,
                _initialChairRotations,
                _chairDirection,
                chairDistance,
                chairYawDegrees);
        }

        public void ResetToInitialState()
        {
            _motionSequence?.Kill();
            _motionSequence = null;

            RestoreTransforms(deskParts, _initialDeskPositions, _initialDeskRotations);
            RestoreTransforms(chairParts, _initialChairPositions, _initialChairRotations);
        }

        public bool CanResetNow() => true;
        public bool IsResetComplete => _motionSequence == null;

        public bool HasCandidates(in AbnormalContext context) => _initialized;

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            _prepared = HasCandidates(context);
            return _prepared;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared)
            {
                return false;
            }

            _prepared = false;
            Play();
            return true;
        }

        public void ClearPreparedState() => _prepared = false;

        public void SetPaused(bool paused) { }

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
            if (useAuthoredMoveDirection)
            {
                _deskDirection = DirectionFromDegrees(deskMoveDirectionDegrees);
                _chairDirection = -_deskDirection;
                return;
            }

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

        private void AppendGroup(
            Sequence sequence,
            Transform[] parts,
            Vector3[] initialPositions,
            Quaternion[] initialRotations,
            Vector2 direction,
            float distance,
            float yawDegrees)
        {
            if (parts == null || initialPositions == null || initialRotations == null)
            {
                return;
            }

            Vector3 offset = new Vector3(direction.x, 0f, direction.y) * distance;
            int count = Mathf.Min(parts.Length, Mathf.Min(initialPositions.Length, initialRotations.Length));
            for (int index = 0; index < count; index++)
            {
                if (parts[index] != null)
                {
                    sequence.Join(parts[index].DOMove(initialPositions[index] + offset, duration).SetEase(ease));
                    Quaternion finalRotation = Quaternion.AngleAxis(yawDegrees, Vector3.up) * initialRotations[index];
                    sequence.Join(parts[index].DORotateQuaternion(finalRotation, duration).SetEase(ease));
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

        private static Quaternion[] CaptureRotations(Transform[] parts)
        {
            if (parts == null)
            {
                return System.Array.Empty<Quaternion>();
            }

            var rotations = new Quaternion[parts.Length];
            for (int index = 0; index < parts.Length; index++)
            {
                if (parts[index] != null)
                {
                    rotations[index] = parts[index].rotation;
                }
            }

            return rotations;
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

        private static Vector2 DirectionFromDegrees(float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        }

        private static void RestoreTransforms(Transform[] parts, Vector3[] positions, Quaternion[] rotations)
        {
            if (parts == null || positions == null || rotations == null)
            {
                return;
            }

            int count = Mathf.Min(parts.Length, Mathf.Min(positions.Length, rotations.Length));
            for (int index = 0; index < count; index++)
            {
                if (parts[index] != null)
                {
                    parts[index].SetPositionAndRotation(positions[index], rotations[index]);
                }
            }
        }
    }
}
