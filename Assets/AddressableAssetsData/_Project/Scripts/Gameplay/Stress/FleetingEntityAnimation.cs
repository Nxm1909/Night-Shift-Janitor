using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Selects an authored glimpse point and visibility variant before showing the
    /// existing entity visual. Empty candidate data keeps the legacy visual-only path
    /// working until scene authoring is completed.
    /// </summary>
    public sealed class FleetingEntityAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        public enum VisibilityMode
        {
            PeripheralGlimpse,
            PartiallyOccluded
        }

        [Serializable]
        public sealed class SpawnCandidate
        {
            public string stableId = "Spawn";
            public AbnormalArea area;
            public Transform anchor;
            public Transform visibleSample;
            public Transform occludedSample;
            [Min(0f)] public float minimumDistance = 3f;
            [Min(0f)] public float maximumDistance = 8f;
            public VisibilityMode visibilityMode = VisibilityMode.PeripheralGlimpse;
            [Min(0f)] public float selectionWeight = 1f;
        }

        private sealed class TransformSnapshot
        {
            public Transform parent;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 localScale;
            public bool active;
        }

        [SerializeField] private GameObject visualTarget;
        [SerializeField, Min(0f)] private float appearanceDelay;
        [SerializeField, Min(0f)] private float visibleDuration;

        [Header("Authored Spawn Candidates")]
        [SerializeField] private List<SpawnCandidate> spawnCandidates = new();
        [SerializeField] private Camera playerCamera;
        [SerializeField] private LayerMask visibilityObstructionMask = ~0;
        [SerializeField, Min(0f)] private float minimumPlayerClearance = 1.5f;
        [SerializeField, Range(0f, 1f)] private float recentSpawnMultiplier = 0.25f;
        [SerializeField, Range(0f, 1f)] private float previousVariantMultiplier = 0.35f;

        [Header("Candidate Timing")]
        [SerializeField, Min(0f)] private float candidateDelayMinimum;
        [SerializeField, Min(0f)] private float candidateDelayMaximum = 0.25f;
        [SerializeField, Min(0f)] private float peripheralDurationMinimum = 0.25f;
        [SerializeField, Min(0f)] private float peripheralDurationMaximum = 0.6f;
        [SerializeField, Min(0f)] private float occludedDurationMinimum = 0.5f;
        [SerializeField, Min(0f)] private float occludedDurationMaximum = 0.9f;

        private Coroutine _displayRoutine;
        private SpawnCandidate _preparedCandidate;
        private SpawnCandidate _lastCandidate;
        private bool _hasLastMode;
        private VisibilityMode _lastMode;
        private VisibilityMode _preparedMode;
        private float _preparedDelay;
        private float _preparedVisibleDuration;
        private bool _prepared;
        private bool _preparedFromCandidate;
        private TransformSnapshot _snapshot;

        public GameObject VisualTarget => visualTarget;
        public float AppearanceDelay => Mathf.Max(0f, appearanceDelay);
        public float VisibleDuration => Mathf.Max(0f, visibleDuration);
        public bool IsVisible => visualTarget != null && visualTarget.activeSelf;
        public IReadOnlyList<SpawnCandidate> SpawnCandidates => spawnCandidates;
        public SpawnCandidate PreparedCandidate => _preparedCandidate;
        public VisibilityMode PreparedVisibilityMode => _preparedMode;

        public void Play()
        {
            if (visualTarget == null)
            {
                Debug.LogError("FleetingEntityAnimation requires a visual target.", this);
                return;
            }

            StopDisplayRoutine();
            if (AppearanceDelay <= 0f)
            {
                ShowAndOptionallyHide();
                return;
            }

            _displayRoutine = StartCoroutine(ShowAfterDelay(AppearanceDelay, false));
        }

        public void ResetToInitialState()
        {
            StopDisplayRoutine();
            if (visualTarget != null)
            {
                visualTarget.SetActive(false);
            }

            RestoreSnapshot();
            _preparedCandidate = null;
            _prepared = false;
            _preparedFromCandidate = false;
        }

        public bool CanResetNow() => true;
        public bool IsResetComplete => _displayRoutine == null && !IsVisible && _snapshot == null;

        public bool HasCandidates(in AbnormalContext context)
        {
            if (visualTarget == null)
            {
                return false;
            }

            if (spawnCandidates == null || spawnCandidates.Count == 0)
            {
                return true;
            }

            foreach (SpawnCandidate candidate in spawnCandidates)
            {
                if (IsCandidateEligible(candidate, context))
                {
                    return true;
                }
            }

            return false;
        }

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            ClearPreparedState();
            if (visualTarget == null)
            {
                return false;
            }

            if (spawnCandidates == null || spawnCandidates.Count == 0)
            {
                _prepared = true;
                _preparedFromCandidate = false;
                return true;
            }

            if (random == null)
            {
                return false;
            }

            var eligible = new List<SpawnCandidate>();
            foreach (SpawnCandidate candidate in spawnCandidates)
            {
                if (IsCandidateEligible(candidate, context))
                {
                    eligible.Add(candidate);
                }
            }

            SpawnCandidate selected = AbnormalRandomSelection.ChooseWeighted(
                eligible,
                candidate => candidate.selectionWeight
                    * (candidate == _lastCandidate ? recentSpawnMultiplier : 1f)
                    * (_hasLastMode && candidate.visibilityMode == _lastMode ? previousVariantMultiplier : 1f),
                random);
            if (selected == null)
            {
                return false;
            }

            _preparedCandidate = selected;
            _preparedMode = selected.visibilityMode;
            _preparedDelay = AbnormalRandomSelection.Range(
                random,
                Mathf.Min(candidateDelayMinimum, candidateDelayMaximum),
                Mathf.Max(candidateDelayMinimum, candidateDelayMaximum));
            _preparedVisibleDuration = _preparedMode == VisibilityMode.PeripheralGlimpse
                ? AbnormalRandomSelection.Range(
                    random,
                    Mathf.Min(peripheralDurationMinimum, peripheralDurationMaximum),
                    Mathf.Max(peripheralDurationMinimum, peripheralDurationMaximum))
                : AbnormalRandomSelection.Range(
                    random,
                    Mathf.Min(occludedDurationMinimum, occludedDurationMaximum),
                    Mathf.Max(occludedDurationMinimum, occludedDurationMaximum));
            _prepared = true;
            _preparedFromCandidate = true;
            return true;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared || visualTarget == null)
            {
                return false;
            }

            if (_preparedFromCandidate)
            {
                if (_preparedCandidate == null || !TryRevalidateCandidate(_preparedCandidate))
                {
                    ClearPreparedState();
                    return false;
                }

                CaptureSnapshot();
                Transform targetTransform = visualTarget.transform;
                targetTransform.SetPositionAndRotation(
                    _preparedCandidate.anchor.position,
                    _preparedCandidate.anchor.rotation);
                visualTarget.SetActive(false);
                _lastCandidate = _preparedCandidate;
                _lastMode = _preparedMode;
                _hasLastMode = true;
            }

            _prepared = false;
            if (_preparedFromCandidate)
            {
                StopDisplayRoutine();
                _displayRoutine = StartCoroutine(ShowAfterDelay(_preparedDelay, true));
                return _displayRoutine != null;
            }

            Play();
            return true;
        }

        public void ClearPreparedState()
        {
            StopDisplayRoutine();
            if (visualTarget != null && _snapshot != null)
            {
                visualTarget.SetActive(false);
            }

            RestoreSnapshot();
            _prepared = false;
            _preparedCandidate = null;
            _preparedFromCandidate = false;
        }

        public void SetPaused(bool paused) { }

        private void OnDisable()
        {
            ResetToInitialState();
        }

        private IEnumerator ShowAfterDelay(float delay, bool revalidate)
        {
            if (delay > 0f)
            {
                yield return new WaitForSeconds(delay);
            }

            _displayRoutine = null;
            if (revalidate && (_preparedCandidate == null || !TryRevalidateCandidate(_preparedCandidate)))
            {
                if (visualTarget != null)
                {
                    visualTarget.SetActive(false);
                }

                yield break;
            }

            ShowAndOptionallyHide(_preparedVisibleDuration);
        }

        private void ShowAndOptionallyHide()
        {
            ShowAndOptionallyHide(VisibleDuration);
        }

        private void ShowAndOptionallyHide(float duration)
        {
            visualTarget.SetActive(true);
            if (duration > 0f)
            {
                _displayRoutine = StartCoroutine(HideAfterDuration(duration));
            }
        }

        private IEnumerator HideAfterDuration(float duration)
        {
            yield return new WaitForSeconds(duration);
            _displayRoutine = null;
            if (visualTarget != null)
            {
                visualTarget.SetActive(false);
            }
        }

        private bool IsCandidateEligible(SpawnCandidate candidate, in AbnormalContext context)
        {
            if (candidate == null || candidate.anchor == null || !candidate.anchor.gameObject.activeInHierarchy)
            {
                return false;
            }

            if (candidate.area != null && candidate.area != context.CurrentArea)
            {
                return false;
            }

            float distance = Vector3.Distance(context.PlayerPosition, candidate.anchor.position);
            float minimum = Mathf.Min(candidate.minimumDistance, candidate.maximumDistance);
            float maximum = Mathf.Max(candidate.minimumDistance, candidate.maximumDistance);
            if (distance < minimum || distance > maximum || distance < minimumPlayerClearance)
            {
                return false;
            }

            Transform visibleSample = candidate.visibleSample != null ? candidate.visibleSample : candidate.anchor;
            if (!HasClearLine(context.CameraPosition, visibleSample.position))
            {
                return false;
            }

            switch (candidate.visibilityMode)
            {
                case VisibilityMode.PartiallyOccluded:
                    return candidate.occludedSample != null
                        && IsWithinPeripheralCone(context.CameraForward, context.CameraPosition, visibleSample.position)
                        && IsLineBlocked(context.CameraPosition, candidate.occludedSample.position);
                default:
                    return IsWithinPeripheralCone(context.CameraForward, context.CameraPosition, visibleSample.position);
            }
        }

        private bool TryRevalidateCandidate(SpawnCandidate candidate)
        {
            Camera camera = playerCamera != null ? playerCamera : Camera.main;
            if (camera == null || candidate == null)
            {
                return candidate != null;
            }

            Vector3 playerPosition = camera.transform.position;
            Vector3 sample = candidate.visibleSample != null
                ? candidate.visibleSample.position
                : candidate.anchor.position;
            if (!HasClearLine(playerPosition, sample)
                || !IsWithinPeripheralCone(camera.transform.forward, playerPosition, sample))
            {
                return false;
            }

            return candidate.visibilityMode != VisibilityMode.PartiallyOccluded
                || (candidate.occludedSample != null && IsLineBlocked(playerPosition, candidate.occludedSample.position));
        }

        private bool HasClearLine(Vector3 origin, Vector3 target)
        {
            return !Physics.Linecast(
                origin,
                target,
                visibilityObstructionMask,
                QueryTriggerInteraction.Ignore);
        }

        private bool IsLineBlocked(Vector3 origin, Vector3 target)
        {
            return Physics.Linecast(
                origin,
                target,
                visibilityObstructionMask,
                QueryTriggerInteraction.Ignore);
        }

        private static bool IsWithinPeripheralCone(Vector3 forward, Vector3 origin, Vector3 target)
        {
            Vector3 offset = target - origin;
            if (offset.sqrMagnitude <= 0.001f || forward.sqrMagnitude <= 0.001f)
            {
                return false;
            }

            float angle = Vector3.Angle(forward, offset);
            return angle >= 15f && angle <= 50f;
        }

        private void CaptureSnapshot()
        {
            Transform target = visualTarget.transform;
            _snapshot = new TransformSnapshot
            {
                parent = target.parent,
                position = target.position,
                rotation = target.rotation,
                localScale = target.localScale,
                active = visualTarget.activeSelf
            };
        }

        private void RestoreSnapshot()
        {
            if (_snapshot == null || visualTarget == null)
            {
                _snapshot = null;
                return;
            }

            Transform target = visualTarget.transform;
            target.SetParent(_snapshot.parent, true);
            target.SetPositionAndRotation(_snapshot.position, _snapshot.rotation);
            target.localScale = _snapshot.localScale;
            visualTarget.SetActive(_snapshot.active);
            _snapshot = null;
        }

        private void StopDisplayRoutine()
        {
            if (_displayRoutine == null)
            {
                return;
            }

            StopCoroutine(_displayRoutine);
            _displayRoutine = null;
        }
    }
}
