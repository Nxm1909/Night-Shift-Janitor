using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Save;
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
        private bool _gameplayPaused;
        private System.Random _random;
        private readonly AbnormalSelectionHistory _selectionHistory = new();
        private int _attemptIndex;
        private Component _externalEncounterOwner;

        public AbnormalContext CurrentContext { get; private set; }

        public void SetGameplayPaused(bool paused)
        {
            if (_gameplayPaused == paused) return;
            _gameplayPaused = paused;
            HashSet<AbnormalEvent> unique = new HashSet<AbnormalEvent>();
            foreach (AbnormalEvent abnormalEvent in events)
                if (abnormalEvent != null && unique.Add(abnormalEvent)) abnormalEvent.SetGameplayPaused(paused);
            foreach (AbnormalEvent abnormalEvent in GetDayEvents(CurrentContext.Day))
                if (abnormalEvent != null && unique.Add(abnormalEvent)) abnormalEvent.SetGameplayPaused(paused);
        }
        public bool IsStableForSave
        {
            get => IsStableForSaveForDay(CurrentContext.Day);
        }

        public bool IsStableForSaveForDay(int day)
        {
            if (_externalEncounterOwner != null || _activeEvent != null || _activeObjectiveEncounterEvent != null || HasArmedObjectiveEncounter(day))
                return false;
            IReadOnlyList<AbnormalEvent> activeEvents = GetDayEvents(day);
            for (int i = 0; i < activeEvents.Count; i++)
                if (activeEvents[i] != null && !activeEvents[i].IsStableForSave) return false;
            return true;
        }

        public bool TryReserveExternalEncounter(Component owner)
        {
            return TryReserveExternalEncounter(owner, out _);
        }
        public bool HasFreeEncounterSlot(UnityEngine.Object owner) =>
            (_externalEncounterOwner == null || _externalEncounterOwner == owner) &&
            _activeEvent == null && _activeObjectiveEncounterEvent == null;

        public bool TryReserveExternalEncounter(Component owner, out string rejectionReason)
        {
            bool ownerEnabled = owner != null && owner.gameObject.activeInHierarchy &&
                (!(owner is Behaviour behaviour) || behaviour.enabled);
            if (!ownerEnabled)
            {
                rejectionReason = "Encounter owner is missing or disabled.";
                return false;
            }
            if (_externalEncounterOwner != null)
            {
                rejectionReason = "Another externally triggered encounter owns the Director.";
                return false;
            }
            if (_activeEvent != null || _activeObjectiveEncounterEvent != null)
            {
                rejectionReason = "A Director abnormal is active or still resetting.";
                return false;
            }

            // An armed objective event has not started; the Director pauses it while this reservation is held.
            if (shiftTimeManager != null && !shiftTimeManager.TryBeginEncounter(owner))
            { rejectionReason = "Another encounter or its recovery interval is still running."; return false; }
            _externalEncounterOwner = owner;
            rejectionReason = null;
            return true;
        }

        public void ReleaseExternalEncounter(Component owner)
        {
            if (owner != null && _externalEncounterOwner == owner)
            { _externalEncounterOwner = null; shiftTimeManager?.EndEncounter(owner); }
        }

        public bool TryCaptureSaveData(GameplayAbnormalSaveData data, int day, out string error)
        {
            if (data == null || !IsStableForSaveForDay(day))
            {
                error = "The abnormal-event scheduler is not in a stable state.";
                return false;
            }

            data.captured = false;
            data.events.Clear();
            data.recentEventIds.Clear();
            data.consumedEncounterIds.Clear();
            IReadOnlyList<AbnormalEvent> activeEvents = GetDayEvents(day);
            HashSet<string> eventIds = new HashSet<string>(System.StringComparer.Ordinal);
            for (int i = 0; i < activeEvents.Count; i++)
            {
                AbnormalEvent item = activeEvents[i];
                if (item == null) continue;
                if (!eventIds.Add(item.StableSaveId))
                {
                    error = "The abnormal-event list contains duplicate save identities.";
                    return false;
                }
                AbnormalEventSaveData saved = new AbnormalEventSaveData();
                item.CaptureSaveData(saved);
                data.events.Add(saved);
            }

            if (!_selectionHistory.CaptureIds(data.recentEventIds, item => item.StableSaveId))
            {
                error = "The abnormal-event history could not be captured.";
                return false;
            }

            AbnormalDayProfile profile = FindObjectiveProfile(day);
            if (profile?.objectiveEncounters != null)
            {
                foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
                {
                    if (rule != null && rule.consumed)
                        data.consumedEncounterIds.Add(GetObjectiveEncounterSaveId(day, rule));
                }
            }

            data.nextEvaluationRemainingSeconds = Mathf.Max(0f, _nextEvaluationAt - Time.time);
            data.nextRandomAttemptRemainingSeconds = Mathf.Max(0f, _nextRandomAttemptAt - Time.time);
            data.globalCooldownRemainingSeconds = Mathf.Max(0f, _globalCooldownUntil - Time.time);
            data.shiftWasRunning = shiftTimeManager != null && shiftTimeManager.CurrentPhase == ShiftPhase.IN_PROGRESS;
            data.objectiveEncounterShiftRunning = _objectiveEncounterShiftRunning || data.shiftWasRunning;
            data.attemptIndex = Mathf.Max(0, _attemptIndex);
            data.captured = true;
            error = null;
            return true;
        }

        public bool CanRestoreSaveData(GameplayAbnormalSaveData data, int day, out string error)
        {
            error = "The abnormal-event state is missing or invalid.";
            if (data == null || !data.captured || data.events == null || data.recentEventIds == null || data.consumedEncounterIds == null ||
                !IsFinite(data.nextEvaluationRemainingSeconds) || data.nextEvaluationRemainingSeconds < 0f ||
                !IsFinite(data.nextRandomAttemptRemainingSeconds) || data.nextRandomAttemptRemainingSeconds < 0f ||
                !IsFinite(data.globalCooldownRemainingSeconds) || data.globalCooldownRemainingSeconds < 0f ||
                data.attemptIndex < 0 || data.recentEventIds.Count > Mathf.Max(1, recentEventWindow))
                return false;

            // The day's event list may have changed since the save (an event added, removed or moved in the scene).
            // Saved entries for events that are no longer scheduled today are ignored, and today's events the save
            // does not know start fresh (see RestoreSaveData), so retuning a day never makes its saves unloadable.
            Dictionary<string, AbnormalEvent> available = BuildSaveEventMap(day, out error);
            if (available == null) return false;
            HashSet<string> restoredIds = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (AbnormalEventSaveData saved in data.events)
            {
                if (saved == null || string.IsNullOrWhiteSpace(saved.eventId) || !restoredIds.Add(saved.eventId) ||
                    (available.TryGetValue(saved.eventId, out AbnormalEvent item) && !item.CanRestoreSaveData(saved)))
                {
                    error = "An abnormal-event save entry is invalid.";
                    return false;
                }
            }

            foreach (string id in data.recentEventIds)
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    error = "The abnormal-event history is invalid.";
                    return false;
                }
            }

            HashSet<string> consumed = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (string id in data.consumedEncounterIds)
            {
                if (string.IsNullOrWhiteSpace(id) || !consumed.Add(id))
                {
                    error = "The completed abnormal encounters are invalid.";
                    return false;
                }
            }

            error = null;
            return true;
        }

        public bool RestoreSaveData(GameplayAbnormalSaveData data, int day)
        {
            if (!CanRestoreSaveData(data, day, out _)) return false;
            Dictionary<string, AbnormalEvent> available = BuildSaveEventMap(day, out _);
            var savedById = new Dictionary<string, AbnormalEventSaveData>(System.StringComparer.Ordinal);
            foreach (AbnormalEventSaveData saved in data.events) savedById[saved.eventId] = saved;
            foreach (KeyValuePair<string, AbnormalEvent> pair in available)
                pair.Value.RestoreSaveData(savedById.TryGetValue(pair.Key, out AbnormalEventSaveData saved)
                    ? saved : new AbnormalEventSaveData { eventId = pair.Key });

            var recent = new List<string>();
            foreach (string id in data.recentEventIds)
                if (available.ContainsKey(id)) recent.Add(id);
            if (!_selectionHistory.RestoreIds(recent, id => available.TryGetValue(id, out AbnormalEvent item) ? item : null))
                return false;

            HashSet<string> consumed = new HashSet<string>(data.consumedEncounterIds, System.StringComparer.Ordinal);
            AbnormalDayProfile profile = FindObjectiveProfile(day);
            if (profile?.objectiveEncounters != null)
            {
                foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
                {
                    if (rule == null) continue;
                    rule.armed = false;
                    rule.consumed = consumed.Contains(GetObjectiveEncounterSaveId(day, rule));
                    rule.placementPosition = default;
                    rule.retryAt = 0f;
                    rule.issueReported = false;
                }
            }

            _activeEvent = null;
            _activeObjectiveEncounterEvent = null;
            _nextEvaluationAt = Time.time + data.nextEvaluationRemainingSeconds;
            _nextRandomAttemptAt = Time.time + data.nextRandomAttemptRemainingSeconds;
            _globalCooldownUntil = Time.time + data.globalCooldownRemainingSeconds;
            _attemptIndex = data.attemptIndex;
            _shiftWasRunning = data.shiftWasRunning;
            _objectiveEncounterShiftRunning = data.objectiveEncounterShiftRunning;
            _random = useFixedSeed ? new System.Random(fixedSeed) : new System.Random();
            CurrentContext = BuildContext();
            return true;
        }

        private Dictionary<string, AbnormalEvent> BuildSaveEventMap(int day, out string error)
        {
            Dictionary<string, AbnormalEvent> result = new Dictionary<string, AbnormalEvent>(System.StringComparer.Ordinal);
            foreach (AbnormalEvent item in GetDayEvents(day))
            {
                if (item == null) continue;
                string id = item.StableSaveId;
                if (result.ContainsKey(id))
                {
                    error = "The abnormal-event list contains duplicate save identities.";
                    return null;
                }
                result.Add(id, item);
            }
            error = null;
            return result;
        }

        private static string GetObjectiveEncounterSaveId(int day, ObjectiveEncounterRule rule)
        {
            string taskId = rule.completedTask != null
                ? PersistentWorldObject.EnsureIdentity(rule.completedTask.gameObject).StableId
                : string.Empty;
            string eventId = rule.abnormalEvent != null ? rule.abnormalEvent.StableSaveId : string.Empty;
            return $"enc:{day}:{(int)rule.objectiveId}:{taskId}:{eventId}";
        }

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
            _externalEncounterOwner = null;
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
        public void ArmObjectiveEncounter(TaskInteractable completedTask) => ArmGeneratedObjectiveEncounter(completedTask, completedTask);

        internal void ArmGeneratedObjectiveEncounter(TaskInteractable taskKey, TaskInteractable completedTask)
        {
            if (completedTask == null || !isActiveAndEnabled || missionSystem == null || !missionSystem.IsAccepted)
            {
                return;
            }

            int day = dayBootstrapper != null ? dayBootstrapper.CurrentDay : 1;
            AbnormalDayProfile profile = FindObjectiveProfile(day);
            if (profile?.objectiveEncounters == null)
            {
                return;
            }

            foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
            {
                if (rule == null || rule.completedTask != taskKey || rule.objectiveId != completedTask.Objective)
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
                // Let the player finish wiping before the first blood drop appears.
                rule.retryAt = Time.time + (rule.objectiveId == ObjectiveId.CleanPuddle
                    ? SamplePostCleaningDelay() : 0f);
                rule.issueReported = false;
                TraceAttempt($"ObjectiveEncounterArmed:{rule.objectiveId}", rule.abnormalEvent);
                return;
            }
        }

        private void Update()
        {
            if (_externalEncounterOwner != null &&
                (stressSystem == null || stressSystem.CurrentLevel == StressLevel.Fainted ||
                 (dayBootstrapper != null && !dayBootstrapper.IsGameplayActive) ||
                 (shiftTimeManager != null && shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS)))
                ReleaseExternalEncounter(_externalEncounterOwner);
            if (_gameplayPaused || (dayBootstrapper != null && !dayBootstrapper.IsGameplayActive)) return;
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

            if (_externalEncounterOwner != null)
            {
                if (shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS || stressSystem.CurrentLevel == StressLevel.Fainted)
                    ReleaseExternalEncounter(_externalEncounterOwner);
                else
                    return;
            }

            if (shiftTimeManager.IsEncounterRunning || shiftTimeManager.IsCinematicPaused) return;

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

        private float SamplePostCleaningDelay() => _random == null
            ? UnityEngine.Random.Range(2f, 3f)
            : 2f + (float)_random.NextDouble();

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

        /// <summary>
        /// Every event that can run on <paramref name="day"/>: the random pool plus the events its cleaning-triggered
        /// encounters start (which need not be in the pool). These are the events saved and checked for stability.
        /// </summary>
        private List<AbnormalEvent> GetDayEvents(int day)
        {
            var result = new List<AbnormalEvent>(GetActiveEvents(day));
            AbnormalDayProfile profile = FindObjectiveProfile(day);
            if (profile?.objectiveEncounters != null)
                foreach (ObjectiveEncounterRule rule in profile.objectiveEncounters)
                    if (rule?.abnormalEvent != null && !result.Contains(rule.abnormalEvent)) result.Add(rule.abnormalEvent);
            return result;
        }

        /// <summary>
        /// Cleaning-triggered encounters for a day without its own profile: day 1's rules. Whether they fire on a
        /// given day is decided by the day plan (DayDifficulty), so they no longer happen every day.
        /// </summary>
        private AbnormalDayProfile FindObjectiveProfile(int day)
        {
            AbnormalDayProfile profile = FindDayProfile(day);
            return profile?.objectiveEncounters is { Count: > 0 } ? profile : FindDayProfile(1);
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
                dayBootstrapper = NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();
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
            if (_externalEncounterOwner != null || shiftTimeManager != null && !shiftTimeManager.CanStartEncounter(candidate)) return false;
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
            AbnormalDayProfile profile = FindObjectiveProfile(CurrentContext.Day);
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
                // The rule's event does not have to be in the day's random pool: the day plan decides whether a
                // cleaning-triggered encounter happens, and a reserved event is never picked at random anyway.
                if (candidate == null)
                {
                    rule.armed = false;
                    rule.consumed = true;
                    continue;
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
            if (_externalEncounterOwner != null || shiftTimeManager != null && !shiftTimeManager.CanStartEncounter(candidate)) return false;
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
            AbnormalDayProfile profile = FindObjectiveProfile(day);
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
            AbnormalDayProfile profile = FindObjectiveProfile(day);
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

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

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
                        // The rule's event may stay out of the day's random pool (see TryAttemptObjectiveEncounter).
                        if (rule == null || rule.objectiveId == ObjectiveId.None
                            || rule.completedTask == null || rule.abnormalEvent == null)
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
