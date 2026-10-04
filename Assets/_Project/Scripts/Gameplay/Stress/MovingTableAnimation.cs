using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class MovingTableAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        [Serializable]
        private sealed class FurnitureMember
        {
            public Transform target = null;
            public bool isDesk = false;
            public bool criticalMissionObject = false;
            public bool allowSlide = true;
            public bool allowRotate = true;
            public bool allowLift = true;
            [Min(0f)] public float weight = 1f;
        }

        [Serializable]
        private sealed class FurnitureGroup
        {
            public string stableId = "FurnitureGroup";
            public AbnormalArea area = null;
            [Min(0f)] public float selectionWeight = 1f;
            public List<FurnitureMember> members = new();
            public List<Vector3> slideDirections = new();
            [Min(1)] public int minimumTargetCount = 1;
            [Min(1)] public int maximumTargetCount = 3;
            [Min(0.01f)] public float minimumSlideDistance = 0.15f;
            [Min(0.01f)] public float maximumSlideDistance = 0.45f;
            [Min(0f)] public float minimumYaw = 8f;
            [Min(0f)] public float maximumYaw = 20f;
            [Min(0.01f)] public float minimumLiftHeight = 0.15f;
            [Min(0.01f)] public float maximumLiftHeight = 0.35f;
            [Min(0.01f)] public float minimumLiftDuration = 0.6f;
            [Min(0.01f)] public float maximumLiftDuration = 1f;
            [Min(0f)] public float minimumBobAmplitude = 0.02f;
            [Min(0f)] public float maximumBobAmplitude = 0.04f;
        }

        private enum FurnitureVariant
        {
            Slide,
            Rotate,
            LiftHover
        }

        [SerializeField] private Transform[] deskParts;
        [SerializeField] private Transform[] chairParts;
        [SerializeField] private List<FurnitureGroup> furnitureGroups = new();
        [SerializeField] private bool autoDiscoverSceneFurniture = true;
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
        private Transform[] _preparedParts;
        private Vector3[] _preparedPositions;
        private Quaternion[] _preparedRotations;
        private Vector3 _preparedOffset;
        private float _preparedYaw;
        private float _preparedLiftHeight;
        private float _preparedLiftDuration;
        private float _preparedBobAmplitude;
        private FurnitureVariant _preparedVariant;
        private bool _preparedGroup;

        private const int MaximumPreparationAttempts = 8;

        private void Awake()
        {
            ResolveParts();
            _initialDeskPositions = CapturePositions(deskParts);
            _initialChairPositions = CapturePositions(chairParts);
            _initialDeskRotations = CaptureRotations(deskParts);
            _initialChairRotations = CaptureRotations(chairParts);
            _initialized = HasValidPart(deskParts) || HasValidPart(chairParts);
            if (autoDiscoverSceneFurniture)
            {
                DiscoverSceneFurnitureGroups();
            }

            if (!_initialized && (furnitureGroups == null || furnitureGroups.Count == 0))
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
            if (!_initialized && !_preparedGroup)
            {
                return;
            }

            ResetToInitialState();

            if (_preparedGroup && _preparedParts != null)
            {
                _motionSequence = DOTween.Sequence().SetTarget(this);
                AppendPreparedGroup(_motionSequence);
                return;
            }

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
            RestoreTransforms(_preparedParts, _preparedPositions, _preparedRotations);
        }

        public bool CanResetNow() => true;
        public bool IsResetComplete => _motionSequence == null;

        public bool HasCandidates(in AbnormalContext context)
        {
            return furnitureGroups != null && furnitureGroups.Count > 0
                ? HasEligibleFurnitureGroup(context)
                : _initialized;
        }

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            if (random == null)
            {
                return false;
            }

            if (furnitureGroups != null && furnitureGroups.Count > 0)
            {
                _prepared = TryPrepareFurnitureGroup(context, random);
                return _prepared;
            }

            _preparedGroup = false;
            _prepared = _initialized;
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
            return _motionSequence != null;
        }

        public void ClearPreparedState()
        {
            _prepared = false;
            _preparedGroup = false;
            _preparedParts = null;
            _preparedPositions = null;
            _preparedRotations = null;
        }

        public void SetPaused(bool paused) { }

        private bool TryPrepareFurnitureGroup(in AbnormalContext context, System.Random random)
        {
            var eligibleGroups = new List<FurnitureGroup>();
            foreach (FurnitureGroup group in furnitureGroups)
            {
                if (group == null
                    || group.members == null
                    || group.selectionWeight <= 0f
                    || (group.area != null && group.area != context.CurrentArea)
                    || !TryGetEligibleMembers(group, context, out _))
                {
                    continue;
                }

                eligibleGroups.Add(group);
            }

            for (int attempt = 0; attempt < MaximumPreparationAttempts; attempt++)
            {
                FurnitureGroup selectedGroup = AbnormalRandomSelection.ChooseWeighted(
                    eligibleGroups,
                    group => group.selectionWeight,
                    random);
                if (selectedGroup == null
                    || !TryGetEligibleMembers(selectedGroup, context, out List<FurnitureMember> members))
                {
                    continue;
                }

                int minimumTargetCount = Mathf.Clamp(selectedGroup.minimumTargetCount, 1, members.Count);
                int maximumTargetCount = Mathf.Clamp(
                    Mathf.Max(minimumTargetCount, selectedGroup.maximumTargetCount),
                    minimumTargetCount,
                    members.Count);
                int targetCount = random.Next(minimumTargetCount, maximumTargetCount + 1);
                var selectedMembers = new List<FurnitureMember>(targetCount);
                while (selectedMembers.Count < targetCount && members.Count > 0)
                {
                    FurnitureMember selected = AbnormalRandomSelection.ChooseWeighted(
                        members,
                        member => member.weight,
                        random);
                    if (selected == null)
                    {
                        break;
                    }

                    selectedMembers.Add(selected);
                    members.Remove(selected);
                }

                if (selectedMembers.Count != targetCount
                    || !TryChooseVariant(selectedMembers, random, out FurnitureVariant variant))
                {
                    continue;
                }

                Vector3 direction = ChooseDirection(selectedGroup, random);
                float distance = AbnormalRandomSelection.Range(
                    random,
                    Mathf.Min(selectedGroup.minimumSlideDistance, selectedGroup.maximumSlideDistance),
                    Mathf.Max(selectedGroup.minimumSlideDistance, selectedGroup.maximumSlideDistance));
                float yaw = AbnormalRandomSelection.Range(
                    random,
                    Mathf.Min(selectedGroup.minimumYaw, selectedGroup.maximumYaw),
                    Mathf.Max(selectedGroup.minimumYaw, selectedGroup.maximumYaw));
                yaw *= random.NextDouble() < 0.5 ? -1f : 1f;
                float liftHeight = AbnormalRandomSelection.Range(
                    random,
                    Mathf.Min(selectedGroup.minimumLiftHeight, selectedGroup.maximumLiftHeight),
                    Mathf.Max(selectedGroup.minimumLiftHeight, selectedGroup.maximumLiftHeight));
                float liftDuration = AbnormalRandomSelection.Range(
                    random,
                    Mathf.Min(selectedGroup.minimumLiftDuration, selectedGroup.maximumLiftDuration),
                    Mathf.Max(selectedGroup.minimumLiftDuration, selectedGroup.maximumLiftDuration));
                float bobAmplitude = AbnormalRandomSelection.Range(
                    random,
                    Mathf.Min(selectedGroup.minimumBobAmplitude, selectedGroup.maximumBobAmplitude),
                    Mathf.Max(selectedGroup.minimumBobAmplitude, selectedGroup.maximumBobAmplitude));

                var parts = new Transform[selectedMembers.Count];
                for (int index = 0; index < selectedMembers.Count; index++)
                {
                    parts[index] = selectedMembers[index].target;
                }

                Vector3 offset = variant == FurnitureVariant.Slide
                    ? direction * distance
                    : variant == FurnitureVariant.LiftHover ? Vector3.up * liftHeight : Vector3.zero;
                if (!AreDestinationsSafe(parts, context, offset))
                {
                    continue;
                }

                _preparedParts = parts;
                _preparedPositions = CapturePositions(parts);
                _preparedRotations = CaptureRotations(parts);
                _preparedOffset = variant == FurnitureVariant.Slide ? direction * distance : Vector3.zero;
                _preparedYaw = variant == FurnitureVariant.Rotate ? yaw : 0f;
                _preparedLiftHeight = variant == FurnitureVariant.LiftHover ? liftHeight : 0f;
                _preparedLiftDuration = variant == FurnitureVariant.LiftHover ? liftDuration : 0f;
                _preparedBobAmplitude = variant == FurnitureVariant.LiftHover ? bobAmplitude : 0f;
                _preparedVariant = variant;
                _preparedGroup = true;
                return true;
            }

            return false;
        }

        private void DiscoverSceneFurnitureGroups()
        {
            var authoredTargets = new HashSet<Transform>();
            foreach (FurnitureGroup group in furnitureGroups)
            {
                if (group?.members == null)
                {
                    continue;
                }

                foreach (FurnitureMember member in group.members)
                {
                    if (member?.target != null)
                    {
                        authoredTargets.Add(member.target);
                    }
                }
            }

            var discoveredByRoot = new Dictionary<Transform, FurnitureGroup>();
            foreach (Transform candidate in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (candidate == null
                    || authoredTargets.Contains(candidate)
                    || !IsFurniturePartName(candidate.name))
                {
                    continue;
                }

                Transform groupRoot = candidate.parent != null ? candidate.parent : candidate;
                if (!discoveredByRoot.TryGetValue(groupRoot, out FurnitureGroup group))
                {
                    group = new FurnitureGroup
                    {
                        stableId = $"Auto_{groupRoot.name}",
                        selectionWeight = 1f,
                        slideDirections = new List<Vector3> { Vector3.right }
                    };
                    discoveredByRoot.Add(groupRoot, group);
                    furnitureGroups.Add(group);
                }

                group.members.Add(new FurnitureMember
                {
                    target = candidate,
                    isDesk = candidate.name.StartsWith("Desk", StringComparison.OrdinalIgnoreCase),
                    criticalMissionObject = false,
                    allowSlide = true,
                    allowRotate = true,
                    allowLift = true,
                    weight = 1f
                });
            }
        }

        private static bool IsFurniturePartName(string candidateName)
        {
            return candidateName.StartsWith("Desk", StringComparison.OrdinalIgnoreCase)
                || candidateName.StartsWith("Chair", StringComparison.OrdinalIgnoreCase);
        }

        private bool HasEligibleFurnitureGroup(in AbnormalContext context)
        {
            foreach (FurnitureGroup group in furnitureGroups)
            {
                if (group != null
                    && group.selectionWeight > 0f
                    && (group.area == null || group.area == context.CurrentArea)
                    && TryGetEligibleMembers(group, context, out _))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetEligibleMembers(
            FurnitureGroup group,
            in AbnormalContext context,
            out List<FurnitureMember> eligible)
        {
            eligible = new List<FurnitureMember>();
            foreach (FurnitureMember member in group.members)
            {
                if (member == null
                    || member.target == null
                    || member.criticalMissionObject
                    || (!member.allowSlide && !member.allowRotate && !member.allowLift)
                    || !member.target.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (context.CurrentArea != null && group.area == null && !context.CurrentArea.Contains(member.target.position))
                {
                    continue;
                }

                eligible.Add(member);
            }

            return eligible.Count > 0;
        }

        private static bool TryChooseVariant(
            List<FurnitureMember> members,
            System.Random random,
            out FurnitureVariant variant)
        {
            bool allCanSlide = true;
            bool allCanRotate = true;
            bool allCanLift = true;
            foreach (FurnitureMember member in members)
            {
                allCanSlide &= member.allowSlide;
                allCanRotate &= member.allowRotate;
                allCanLift &= member.allowLift;
            }

            int variantCount = (allCanSlide ? 1 : 0) + (allCanRotate ? 1 : 0) + (allCanLift ? 1 : 0);
            if (variantCount > 0)
            {
                int selected = random.Next(variantCount);
                if (allCanSlide && selected-- == 0)
                {
                    variant = FurnitureVariant.Slide;
                    return true;
                }

                if (allCanRotate && selected-- == 0)
                {
                    variant = FurnitureVariant.Rotate;
                    return true;
                }

                variant = FurnitureVariant.LiftHover;
                return true;
            }

            variant = default;
            return false;
        }

        private Vector3 ChooseDirection(FurnitureGroup group, System.Random random)
        {
            if (group.slideDirections != null && group.slideDirections.Count > 0)
            {
                Vector3 direction = group.slideDirections[random.Next(group.slideDirections.Count)];
                direction.y = 0f;
                return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
            }

            if (useAuthoredMoveDirection)
            {
                return new Vector3(DirectionFromDegrees(deskMoveDirectionDegrees).x, 0f, DirectionFromDegrees(deskMoveDirectionDegrees).y);
            }

            return Vector3.forward;
        }

        private static bool AreDestinationsSafe(
            Transform[] targets,
            in AbnormalContext context,
            Vector3 offset)
        {
            if (targets == null || targets.Length == 0)
            {
                return false;
            }

            var predictedBounds = new Bounds[targets.Length];
            for (int index = 0; index < targets.Length; index++)
            {
                if (!IsSafeDestination(targets[index], context, offset)
                    || !TryGetRendererBounds(targets[index], offset, out predictedBounds[index]))
                {
                    return false;
                }
            }

            for (int first = 0; first < predictedBounds.Length; first++)
            {
                for (int second = first + 1; second < predictedBounds.Length; second++)
                {
                    if (predictedBounds[first].Intersects(predictedBounds[second]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool IsSafeDestination(Transform target, in AbnormalContext context, Vector3 offset)
        {
            if (target == null)
            {
                return false;
            }

            if (context.CurrentArea != null && context.CurrentArea.IsProtected(target.position + offset))
            {
                return false;
            }

            if (Vector3.Distance(target.position + offset, context.PlayerPosition) < 0.5f)
            {
                return false;
            }

            if (!TryGetRendererBounds(target, offset, out Bounds bounds))
            {
                return false;
            }
            Collider[] overlaps = Physics.OverlapBox(bounds.center, bounds.extents, target.rotation, ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider overlap in overlaps)
            {
                if (overlap != null
                    && !overlap.transform.IsChildOf(target)
                    && !target.IsChildOf(overlap.transform)
                    && overlap.transform != target)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryGetRendererBounds(Transform target, Vector3 offset, out Bounds bounds)
        {
            bounds = default;
            if (target == null)
            {
                return false;
            }

            Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return false;
            }

            bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }

            bounds.center += offset;
            return true;
        }

        private void AppendPreparedGroup(Sequence sequence)
        {
            if (_preparedParts == null || _preparedPositions == null || _preparedRotations == null)
            {
                return;
            }

            int count = Mathf.Min(_preparedParts.Length, Mathf.Min(_preparedPositions.Length, _preparedRotations.Length));
            for (int index = 0; index < count; index++)
            {
                Transform part = _preparedParts[index];
                if (part == null)
                {
                    continue;
                }

                if (_preparedVariant == FurnitureVariant.Slide)
                {
                    sequence.Join(part.DOMove(_preparedPositions[index] + _preparedOffset, duration).SetEase(ease));
                }
                else if (_preparedVariant == FurnitureVariant.Rotate)
                {
                    Quaternion finalRotation = Quaternion.AngleAxis(_preparedYaw, Vector3.up) * _preparedRotations[index];
                    sequence.Join(part.DORotateQuaternion(finalRotation, duration).SetEase(ease));
                }
                else
                {
                    float liftDuration = Mathf.Max(0.01f, _preparedLiftDuration);
                    float startY = _preparedPositions[index].y;
                    float liftedY = startY + _preparedLiftHeight;
                    Sequence liftSequence = DOTween.Sequence();
                    liftSequence.Append(part.DOMoveY(liftedY, liftDuration).SetEase(ease));
                    if (_preparedBobAmplitude > 0f)
                    {
                        float bobDuration = Mathf.Max(0.05f, liftDuration * 0.25f);
                        liftSequence.Append(
                            part.DOMoveY(liftedY + _preparedBobAmplitude, bobDuration)
                                .SetEase(Ease.InOutSine)
                                .SetLoops(4, LoopType.Yoyo));
                    }

                    liftSequence.Append(part.DOMoveY(startY, liftDuration).SetEase(ease));
                    sequence.Join(liftSequence);
                }
            }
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
