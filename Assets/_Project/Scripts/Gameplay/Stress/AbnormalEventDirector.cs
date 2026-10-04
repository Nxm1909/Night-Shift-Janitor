using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-local scheduler for abnormal events. Evaluates at a bounded interval and
    /// permits at most one Director-managed abnormal to be active at a time.
    /// </summary>
    public sealed class AbnormalEventDirector : MonoBehaviour
    {
        [Header("Context")]
        [SerializeField] private PlayerController player;
        [SerializeField] private MissionSystem missionSystem;
        [SerializeField] private ShiftTimeManager shiftTimeManager;
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private DayBootstrapper dayBootstrapper;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private List<AbnormalArea> areas = new();
        [SerializeField] private List<AbnormalEvent> events = new();

        [Header("Day Profiles")]
        [SerializeField] private List<AbnormalDayProfile> dayProfiles = new();

        [Header("Scheduling")]
        [SerializeField, Min(0.05f)] private float evaluationInterval = 0.5f;
        [SerializeField, Min(0f)] private float randomAttemptDelayMin = 8f;
        [SerializeField, Min(0f)] private float randomAttemptDelayMax = 15f;
        [SerializeField, Min(0f)] private float globalGapAfterEvent = 5f;

        [Header("Randomness")]
        [SerializeField, Range(0f, 1f)] private float noEventChance = 0.35f;
        [SerializeField] private bool useFixedSeed;
        [SerializeField] private int fixedSeed = 12345;
        [SerializeField] private bool debugTrace;
        [SerializeField, Min(1)] private int recentEventWindow = 3;
        [SerializeField, Range(0f, 1f)] private float lastEventMultiplier = 0.2f;
        [SerializeField, Range(0f, 1f)] private float recentEventMultiplier = 0.5f;
        [SerializeField, Range(0f, 1f)] private float sameFamilyMultiplier = 0.5f;

        private AbnormalEvent _activeEvent;
        private float _nextEvaluationAt;
        private float _nextRandomAttemptAt;
        private float _globalCooldownUntil;
        private bool _shiftWasRunning;
        private bool _contextErrorReported;
        private System.Random _random;
        private readonly AbnormalSelectionHistory _selectionHistory = new();
        private int _attemptIndex;

        public AbnormalContext CurrentContext { get; private set; }

        [System.Serializable]
        private sealed class AbnormalDayProfile
        {
            [Min(1)] public int dayNumber = 1;
            public List<AbnormalEvent> events = new();
            public List<AbnormalArea> areas = new();
        }

        private void OnEnable()
        {
            _nextEvaluationAt = 0f;
            _shiftWasRunning = false;
            ResetRandomSession();
            ResolveOptionalContextReferences();
            ValidateConfiguration();
        }

        private void OnDisable()
        {
            _activeEvent?.Stop();
            _activeEvent = null;
            _shiftWasRunning = false;
        }

        private void Update()
        {
            if (!HasRequiredContext())
            {
                _activeEvent?.Stop();
                _activeEvent = null;
                _shiftWasRunning = false;
                return;
            }

            if (shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS)
            {
                _activeEvent?.Stop();
                _activeEvent = null;
                _shiftWasRunning = false;
                return;
            }

            CurrentContext = BuildContext();

            float now = Time.time;
            if (_activeEvent != null)
            {
                if (_activeEvent.IsActive)
                {
                    if (!_activeEvent.HasExpired)
                    {
                        return;
                    }

                    _activeEvent.Stop();
                }

                if (!_activeEvent.IsResetComplete)
                {
                    return;
                }

                _activeEvent = null;
                _globalCooldownUntil = now + Mathf.Max(0f, globalGapAfterEvent);
                ScheduleRandomAttempt(now);
                return;
            }

            if (now < _nextEvaluationAt)
            {
                return;
            }

            _nextEvaluationAt = now + Mathf.Max(0.05f, evaluationInterval);

            if (!_shiftWasRunning)
            {
                _shiftWasRunning = true;
                ResetRandomSession();
                ScheduleRandomAttempt(now);
            }

            if (now < _globalCooldownUntil)
            {
                return;
            }

            IReadOnlyList<AbnormalEvent> activeEvents = GetActiveEvents(CurrentContext.Day);
            AbnormalEvent immediate = FindEligibleImmediateEvent(activeEvents);
            if (immediate != null)
            {
                TryStartEvent(immediate, now);
                return;
            }

            if (now < _nextRandomAttemptAt)
            {
                return;
            }

            ScheduleRandomAttempt(now);
            _attemptIndex++;
            List<AbnormalEvent> candidates = FindEligibleRandomEvents(activeEvents);
            if (candidates.Count == 0)
            {
                TraceAttempt("NoEligibleEvent", null);
                return;
            }

            if (AbnormalRandomSelection.RollNoEvent(_random, noEventChance))
            {
                TraceAttempt("NoEvent", null);
                return;
            }

            AbnormalEvent randomEvent = ChooseWeighted(candidates, CurrentContext);
            if (randomEvent != null)
            {
                TryStartEvent(randomEvent, now);
            }
            else
            {
                TraceAttempt("NoWeightedEvent", null);
            }
        }

        private AbnormalEvent FindEligibleImmediateEvent(IReadOnlyList<AbnormalEvent> activeEvents)
        {
            foreach (AbnormalEvent candidate in activeEvents)
            {
                if (IsEligible(candidate) && candidate.TriggerMode == AbnormalTriggerMode.Immediate)
                {
                    return candidate;
                }
            }

            return null;
        }

        private List<AbnormalEvent> FindEligibleRandomEvents(IReadOnlyList<AbnormalEvent> activeEvents)
        {
            var candidates = new List<AbnormalEvent>();
            foreach (AbnormalEvent candidate in activeEvents)
            {
                if (IsEligible(candidate)
                    && candidate.TriggerMode == AbnormalTriggerMode.RandomPool
                    && candidate.SelectionWeight > 0f)
                {
                    candidates.Add(candidate);
                }
            }

            return candidates;
        }

        private bool IsEligible(AbnormalEvent candidate)
        {
            return candidate != null
                && candidate.CanActivate()
                && candidate.AreConditionsMet(
                    player.transform.position,
                    missionSystem,
                    shiftTimeManager.CurrentGameHour,
                    stressSystem.CurrentStress);
        }

        private IReadOnlyList<AbnormalEvent> GetActiveEvents(int day)
        {
            if (dayProfiles == null || dayProfiles.Count == 0)
            {
                return events;
            }

            foreach (AbnormalDayProfile profile in dayProfiles)
            {
                if (profile != null && profile.dayNumber == day)
                {
                    return profile.events ?? new List<AbnormalEvent>();
                }
            }

            return System.Array.Empty<AbnormalEvent>();
        }

        private AbnormalContext BuildContext()
        {
            Camera camera = playerCamera != null ? playerCamera : Camera.main;
            Vector3 cameraPosition = camera != null ? camera.transform.position : Vector3.zero;
            Vector3 cameraForward = camera != null ? camera.transform.forward : Vector3.forward;
            return new AbnormalContext(
                dayBootstrapper != null ? dayBootstrapper.CurrentDay : 1,
                shiftTimeManager.CurrentPhase,
                shiftTimeManager.CurrentGameHour,
                shiftTimeManager.NormalizedProgress,
                player.transform.position,
                cameraPosition,
                cameraForward,
                missionSystem.CurrentMission,
                missionSystem.IsAccepted,
                missionSystem.ObjectiveStates,
                stressSystem.CurrentStress,
                ResolveCurrentArea(player.transform.position, GetActiveAreas(dayBootstrapper != null ? dayBootstrapper.CurrentDay : 1)));
        }

        private IReadOnlyList<AbnormalArea> GetActiveAreas(int day)
        {
            if (dayProfiles != null)
            {
                foreach (AbnormalDayProfile profile in dayProfiles)
                {
                    if (profile != null && profile.dayNumber == day && profile.areas != null && profile.areas.Count > 0)
                    {
                        return profile.areas;
                    }
                }
            }

            return areas;
        }

        private AbnormalArea ResolveCurrentArea(Vector3 position, IReadOnlyList<AbnormalArea> activeAreas)
        {
            AbnormalArea result = null;
            foreach (AbnormalArea area in activeAreas)
            {
                if (area == null || !area.Contains(position))
                {
                    continue;
                }

                if (result == null || area.Priority > result.Priority)
                {
                    result = area;
                }
            }

            return result;
        }

        private void ResolveOptionalContextReferences()
        {
            if (dayBootstrapper == null)
            {
                dayBootstrapper = FindFirstObjectByType<DayBootstrapper>();
            }

            if (playerCamera == null)
            {
                playerCamera = Camera.main;
            }
        }

        private AbnormalEvent ChooseWeighted(IReadOnlyList<AbnormalEvent> candidates, AbnormalContext context)
        {
            return AbnormalRandomSelection.ChooseWeighted(
                candidates,
                candidate => GetEffectiveWeight(candidate, context),
                _random);
        }

        private void TryStartEvent(AbnormalEvent candidate, float now)
        {
            if (!candidate.TryActivate(player, CurrentContext, _random))
            {
                TraceAttempt("ActivationFailed", candidate);
                return;
            }

            _activeEvent = candidate;
            _selectionHistory.Record(candidate, recentEventWindow);
            TraceAttempt("Activated", candidate);
            ScheduleRandomAttempt(now);
        }

        private void ScheduleRandomAttempt(float now)
        {
            float minimum = Mathf.Max(0f, randomAttemptDelayMin);
            float maximum = Mathf.Max(minimum, randomAttemptDelayMax);
            _nextRandomAttemptAt = now + AbnormalRandomSelection.Range(_random, minimum, maximum);
        }

        private float GetEffectiveWeight(AbnormalEvent candidate, AbnormalContext context)
        {
            float weight = candidate.SelectionWeight;
            if (candidate.PrefersActiveObjective(context.ObjectiveStates))
            {
                weight *= candidate.PreferredObjectiveMultiplier;
            }

            weight *= _selectionHistory.GetMultiplier(
                candidate,
                recentEventWindow,
                lastEventMultiplier,
                recentEventMultiplier,
                sameFamilyMultiplier);
            return Mathf.Max(0f, weight);
        }

        private void ResetRandomSession()
        {
            _random = useFixedSeed ? new System.Random(fixedSeed) : new System.Random();
            _selectionHistory.Clear();
            _attemptIndex = 0;
        }

        private void TraceAttempt(string outcome, AbnormalEvent candidate)
        {
            if (!debugTrace)
            {
                return;
            }

            Debug.Log(
                $"[{nameof(AbnormalEventDirector)}] Attempt {_attemptIndex}: {outcome}"
                + (candidate == null ? string.Empty : $" ({candidate.name})"),
                this);
        }

        private bool HasRequiredContext()
        {
            bool valid = player != null
                && missionSystem != null
                && shiftTimeManager != null
                && stressSystem != null;

            if (!valid && !_contextErrorReported)
            {
                _contextErrorReported = true;
                Debug.LogError(
                    $"[{nameof(AbnormalEventDirector)}] Assign Player, MissionSystem, ShiftTimeManager, and StressSystem.",
                    this);
            }

            return valid;
        }

        private void ValidateConfiguration()
        {
            HasRequiredContext();
            foreach (AbnormalEvent abnormalEvent in events)
            {
                if (abnormalEvent == null)
                {
                    Debug.LogError($"[{nameof(AbnormalEventDirector)}] Event list contains an empty entry.", this);
                    continue;
                }

                abnormalEvent.ValidateForDirector();
            }

            if (dayProfiles != null)
            {
                foreach (AbnormalDayProfile profile in dayProfiles)
                {
                    if (profile == null || profile.dayNumber < 1)
                    {
                        Debug.LogError($"[{nameof(AbnormalEventDirector)}] Day profile has an invalid day number.", this);
                    }
                }
            }
        }

        private void OnValidate()
        {
            evaluationInterval = Mathf.Max(0.05f, evaluationInterval);
            randomAttemptDelayMin = Mathf.Max(0f, randomAttemptDelayMin);
            randomAttemptDelayMax = Mathf.Max(randomAttemptDelayMin, randomAttemptDelayMax);
            globalGapAfterEvent = Mathf.Max(0f, globalGapAfterEvent);
            noEventChance = Mathf.Clamp01(noEventChance);
            recentEventWindow = Mathf.Max(1, recentEventWindow);
        }
    }
}
