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
        private AbnormalEvent _activeObjectiveEncounterEvent;
        private float _nextEvaluationAt;
        private float _nextRandomAttemptAt;
        private float _globalCooldownUntil;
        private bool _shiftWasRunning;
        private bool _objectiveEncounterShiftRunning;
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
            public List<ObjectiveEncounterRule> objectiveEncounters = new();
        }

        [System.Serializable]
        private sealed class ObjectiveEncounterRule
        {
            public ObjectiveId objectiveId = ObjectiveId.CleanPuddle;
            public ObjectiveId suppressIfObjectiveActivated = ObjectiveId.None;
            public TaskInteractable completedTask = null;
            public AbnormalEvent abnormalEvent = null;
            [Min(0f)] public float placementRadius;
            [Min(0f)] public float retryInterval = 1f;
            public bool ignoreTimeAndStress = true;

            [System.NonSerialized] public bool armed;
            [System.NonSerialized] public bool consumed;
            [System.NonSerialized] public Vector3 placementPosition;
            [System.NonSerialized] public float retryAt;
            [System.NonSerialized] public bool issueReported;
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
            _activeObjectiveEncounterEvent?.Stop();
            _activeObjectiveEncounterEvent = null;
            _shiftWasRunning = false;
        }

        /// <summary>
        /// Arms a configured objective encounter after its task reports completion.
        /// The task transform is captured synchronously before TaskInteractable destroys it.
        /// </summary>
        public void ArmObjectiveEncounter(TaskInteractable completedTask)
        {
            if (completedTask == null || !isActiveAndEnabled || missionSystem == null || !missionSystem.IsAccepted)
            {
                return;
            }

            int day = dayBootstrapper != null ? dayBootstrapper.CurrentDay : 1;
            AbnormalDayProfile profile = FindDayProfile(day);
            if (profile?.objectiveEncounters == null)
            {
                return;
            }

            foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
            {
                if (rule == null || rule.completedTask != completedTask || rule.objectiveId != completedTask.Objective)
                {
                    continue;
                }

                MissionObjectiveState objective = FindObjectiveState(rule.objectiveId);
                if (objective == null || !objective.IsCompleted || rule.armed || rule.consumed)
                {
                    return;
                }

                if (IsObjectiveActivatedOrCompleted(rule.suppressIfObjectiveActivated))
                {
                    rule.consumed = true;
                    TraceAttempt("ObjectiveEncounterSkippedObjectiveAlreadyActivated", rule.abnormalEvent);
                    return;
                }

                if (rule.abnormalEvent != null && rule.abnormalEvent.ActivationCount > 0)
                {
                    rule.consumed = true;
                    TraceAttempt("ObjectiveEncounterSkippedAlreadyActivated", rule.abnormalEvent);
                    return;
                }

                rule.placementPosition = completedTask.transform.position;
                rule.armed = true;
                rule.retryAt = 0f;
                rule.issueReported = false;
                TraceAttempt($"ObjectiveEncounterArmed:{rule.objectiveId}", rule.abnormalEvent);
                return;
            }
        }

        private void Update()
        {
            if (!HasRequiredContext())
            {
                _activeEvent?.Stop();
                _activeEvent = null;
                _activeObjectiveEncounterEvent?.Stop();
                _activeObjectiveEncounterEvent = null;
                _shiftWasRunning = false;
                return;
            }

            if (shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS
                || stressSystem.CurrentLevel == StressLevel.Fainted)
            {
                _activeEvent?.Stop();
                _activeEvent = null;
                _activeObjectiveEncounterEvent?.Stop();
                _activeObjectiveEncounterEvent = null;
                _shiftWasRunning = false;
                _objectiveEncounterShiftRunning = false;
                ResetObjectiveEncounterRuntime();
                return;
            }

            CurrentContext = BuildContext();

            if (!_objectiveEncounterShiftRunning)
            {
                _objectiveEncounterShiftRunning = true;
                if (!HasArmedObjectiveEncounter(CurrentContext.Day))
                {
                    ResetObjectiveEncounterRuntime();
                }
            }

            bool canAdvance = !shiftTimeManager.DevPaused && Time.timeScale > 0f;
            float now = Time.time;
            UpdateObjectiveEncounterLifecycle();

            IReadOnlyList<AbnormalEvent> activeEvents = GetActiveEvents(CurrentContext.Day);
            if (canAdvance && _activeObjectiveEncounterEvent == null)
            {
                TryAttemptObjectiveEncounter(activeEvents, now);
            }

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

            if (!canAdvance)
            {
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

            if (_activeObjectiveEncounterEvent != null || HasArmedObjectiveEncounter(CurrentContext.Day))
            {
                return;
            }

            if (now < _globalCooldownUntil)
            {
                return;
            }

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
                if (!IsReservedForObjectiveEncounter(candidate, CurrentContext.Day)
                    && IsEligible(candidate)
                    && candidate.TriggerMode == AbnormalTriggerMode.RandomPool
                    && candidate.SelectionWeight > 0f)
                {
                    candidates.Add(candidate);
                }
            }

            return candidates;
        }

        private bool IsEligible(AbnormalEvent candidate, bool ignoreTimeAndStress = false)
        {
            return candidate != null
                && candidate.CanActivate()
                && candidate.AreConditionsMet(
                    player.transform.position,
                    missionSystem,
                    shiftTimeManager.CurrentGameHour,
                    stressSystem.CurrentStress,
                    ignoreTimeAndStress);
        }

        private IReadOnlyList<AbnormalEvent> GetActiveEvents(int day)
        {
            if (dayProfiles == null || dayProfiles.Count == 0)
            {
                return events;
            }

            AbnormalDayProfile profile = FindDayProfile(day);
            return profile != null ? profile.events ?? new List<AbnormalEvent>() : System.Array.Empty<AbnormalEvent>();
        }

        private AbnormalDayProfile FindDayProfile(int day)
        {
            if (dayProfiles == null)
            {
                return null;
            }

            foreach (AbnormalDayProfile profile in dayProfiles)
            {
                if (profile != null && profile.dayNumber == day)
                {
                    return profile;
                }
            }

            return null;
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
            AbnormalDayProfile profile = FindDayProfile(day);
            if (profile != null && profile.areas != null && profile.areas.Count > 0)
            {
                return profile.areas;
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

        private bool TryStartEvent(AbnormalEvent candidate, float now)
        {
            return TryStartEvent(candidate, now, CurrentContext);
        }

        private bool TryStartEvent(AbnormalEvent candidate, float now, in AbnormalContext context)
        {
            if (!candidate.TryActivate(player, context, _random))
            {
                TraceAttempt("ActivationFailed", candidate);
                return false;
            }

            _activeEvent = candidate;
            _selectionHistory.Record(candidate, recentEventWindow);
            TraceAttempt("Activated", candidate);
            ScheduleRandomAttempt(now);
            return true;
        }

        private void UpdateObjectiveEncounterLifecycle()
        {
            if (_activeObjectiveEncounterEvent == null)
            {
                return;
            }

            if (_activeObjectiveEncounterEvent.IsActive)
            {
                if (!_activeObjectiveEncounterEvent.HasExpired)
                {
                    return;
                }

                _activeObjectiveEncounterEvent.Stop();
            }

            if (_activeObjectiveEncounterEvent.IsResetComplete)
            {
                _activeObjectiveEncounterEvent = null;
            }
        }

        private bool TryAttemptObjectiveEncounter(IReadOnlyList<AbnormalEvent> activeEvents, float now)
        {
            AbnormalDayProfile profile = FindDayProfile(CurrentContext.Day);
            if (profile?.objectiveEncounters == null)
            {
                return false;
            }

            foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
            {
                if (rule == null || !rule.armed)
                {
                    continue;
                }

                if (IsObjectiveActivatedOrCompleted(rule.suppressIfObjectiveActivated))
                {
                    rule.armed = false;
                    rule.consumed = true;
                    TraceAttempt("ObjectiveEncounterSkippedObjectiveAlreadyActivated", rule.abnormalEvent);
                    continue;
                }

                if (now < rule.retryAt)
                {
                    continue;
                }

                AbnormalEvent candidate = rule.abnormalEvent;
                AbnormalContext encounterContext = CurrentContext.WithPlacement(
                    rule.placementPosition,
                    rule.placementRadius,
                    0f,
                    false,
                    true);
                bool configuredForDay = ContainsEvent(activeEvents, candidate);
                if (!configuredForDay)
                {
                    ScheduleObjectiveEncounterRetry(
                        rule,
                        now,
                        "ObjectiveEncounterNotRegisteredForDay",
                        candidate,
                        "its abnormal event is not registered in this day's profile");
                    return true;
                }

                if (!IsEligible(candidate, rule.ignoreTimeAndStress))
                {
                    ScheduleObjectiveEncounterRetry(
                        rule,
                        now,
                        "ObjectiveEncounterNotEligible",
                        candidate,
                        "a required event condition, cooldown, reset, or activation limit is not ready");
                    return true;
                }

                if (TryStartObjectiveEncounter(candidate, encounterContext))
                {
                    rule.armed = false;
                    rule.consumed = true;
                    rule.issueReported = false;
                    return true;
                }

                ScheduleObjectiveEncounterRetry(
                    rule,
                    now,
                    "ObjectiveEncounterPreparationFailed",
                    candidate,
                    "the presentation could not validate the saved task position; it will retry the same point");
                return true;
            }

            return false;
        }

        private bool TryStartObjectiveEncounter(AbnormalEvent candidate, in AbnormalContext context)
        {
            if (!candidate.TryActivate(player, context, _random))
            {
                TraceAttempt("ObjectiveEncounterActivationFailed", candidate);
                return false;
            }

            _activeObjectiveEncounterEvent = candidate;
            _selectionHistory.Record(candidate, recentEventWindow);
            TraceAttempt("ObjectiveEncounterActivated", candidate);
            return true;
        }

        private void ScheduleObjectiveEncounterRetry(
            ObjectiveEncounterRule rule,
            float now,
            string outcome,
            AbnormalEvent candidate,
            string reason)
        {
            rule.retryAt = now + Mathf.Max(0f, rule.retryInterval);
            TraceAttempt(outcome, candidate);
            if (!rule.issueReported)
            {
                rule.issueReported = true;
                Debug.LogWarning(
                    $"[{nameof(AbnormalEventDirector)}] Day {CurrentContext.Day} objective encounter "
                    + $"'{rule.objectiveId}' is waiting: {reason}.",
                    this);
            }
        }

        private bool HasArmedObjectiveEncounter(int day)
        {
            AbnormalDayProfile profile = FindDayProfile(day);
            if (profile?.objectiveEncounters == null)
            {
                return false;
            }

            foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
            {
                if (rule != null && rule.armed)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsReservedForObjectiveEncounter(AbnormalEvent candidate, int day)
        {
            AbnormalDayProfile profile = FindDayProfile(day);
            if (profile?.objectiveEncounters == null)
            {
                return false;
            }

            foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
            {
                if (rule != null && rule.abnormalEvent == candidate)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsEvent(IReadOnlyList<AbnormalEvent> source, AbnormalEvent candidate)
        {
            if (source == null || candidate == null)
            {
                return false;
            }

            for (int index = 0; index < source.Count; index++)
            {
                if (source[index] == candidate)
                {
                    return true;
                }
            }

            return false;
        }

        private MissionObjectiveState FindObjectiveState(ObjectiveId objectiveId)
        {
            if (missionSystem?.ObjectiveStates == null)
            {
                return null;
            }

            foreach (MissionObjectiveState state in missionSystem.ObjectiveStates)
            {
                if (state?.Defintion != null && state.Defintion.ObjectiveId == objectiveId)
                {
                    return state;
                }
            }

            return null;
        }

        private bool IsObjectiveActivatedOrCompleted(ObjectiveId objectiveId)
        {
            if (objectiveId == ObjectiveId.None)
            {
                return false;
            }

            MissionObjectiveState state = FindObjectiveState(objectiveId);
            return state != null
                && (state.IsActive || state.IsCompleted || state.CurrentProgress > 0f);
        }

        private void ResetObjectiveEncounterRuntime()
        {
            if (dayProfiles == null)
            {
                return;
            }

            foreach (AbnormalDayProfile profile in dayProfiles)
            {
                if (profile?.objectiveEncounters == null)
                {
                    continue;
                }

                foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
                {
                    if (rule == null)
                    {
                        continue;
                    }

                    rule.armed = false;
                    rule.consumed = false;
                    rule.placementPosition = default;
                    rule.retryAt = 0f;
                    rule.issueReported = false;
                }
            }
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
                        continue;
                    }

                    if (profile.objectiveEncounters == null)
                    {
                        continue;
                    }

                    foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
                    {
                        if (rule == null || rule.objectiveId == ObjectiveId.None
                            || rule.completedTask == null || rule.abnormalEvent == null
                            || profile.events == null || !profile.events.Contains(rule.abnormalEvent))
                        {
                            Debug.LogError($"[{nameof(AbnormalEventDirector)}] Day {profile.dayNumber} has an incomplete objective encounter rule.", this);
                        }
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
            if (dayProfiles != null)
            {
                foreach (AbnormalDayProfile profile in dayProfiles)
                {
                    if (profile?.objectiveEncounters == null)
                    {
                        continue;
                    }

                    foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
                    {
                        if (rule == null)
                        {
                            continue;
                        }

                        rule.placementRadius = Mathf.Max(0f, rule.placementRadius);
                        rule.retryInterval = Mathf.Max(0f, rule.retryInterval);
                    }
                }
            }
        }
    }
}
