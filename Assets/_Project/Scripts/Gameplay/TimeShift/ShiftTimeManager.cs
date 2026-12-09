using System.Collections.Generic;
using UnityEngine;
using NightShiftJanitor.Gameplay.Stress;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Central shift orchestrator. Owns GameClock, manages ShiftPhase,
    /// computes game-world hour, and publishes all events through ShiftEventChannel.
    /// Does NOT render sky or update UI.
    /// </summary>
    public sealed class ShiftTimeManager : MonoBehaviour
    {
        private const string ShiftStarterTag = "shiftStarter";

        [Header("Configuration")]
        [SerializeField] private ShiftConfig shiftConfig;
        [SerializeField] private bool continueAfterEnd;

        [Header("Event Channel")]
        [SerializeField] private ShiftEventChannel eventChannel;

        private ShiftPhase _phase = ShiftPhase.PREPARING;
        private GameClock  _clock;
        private readonly List<Elevator> _shiftStarters = new();
        private readonly HashSet<ElevatorTeleporter> _workFloorElevators = new();
        private bool _workFloorReached;
        private readonly HashSet<Object> _cinematicPauses=new();
        public bool IsCinematicPaused=>_cinematicPauses.Count>0;
        public void SetCinematicPaused(Object owner,bool paused)
        {if(owner==null)return;if(paused)_cinematicPauses.Add(owner);else _cinematicPauses.Remove(owner);}
        [Header("Encounter Timing")]
        [SerializeField, Min(0f), Tooltip("Minimum in-game minutes between major encounters.")]
        private float encounterRecoveryGameMinutes = 5f;
        private Object _encounterOwner, _timeBudgetOwner;
        private float _nextEncounterHour, _timeBudgetRemaining;
        private AbnormalEventDirector _encounterDirector;
        public bool IsEncounterRunning => _encounterOwner != null;
        public bool IsEncounterOwnedBy(Object owner) => owner != null && _encounterOwner == owner;
        public float RemainingEventGameMinutes => _timeBudgetOwner ? _timeBudgetRemaining : float.PositiveInfinity;
        public bool CanStartEncounter(Object owner) => owner != null && (_encounterOwner == owner ||
            (_encounterOwner == null && !IsCinematicPaused && CurrentGameHour >= _nextEncounterHour &&
             (_encounterDirector == null || _encounterDirector.HasFreeEncounterSlot(owner))));
        public bool TryBeginEncounter(Object owner)
        {
            if (!CanStartEncounter(owner)) return false;
            _encounterOwner = owner;
            return true;
        }
        public void EndEncounter(Object owner)
        {
            if (owner == null || _encounterOwner != owner) return;
            _encounterOwner = null;
            _nextEncounterHour = CurrentGameHour + encounterRecoveryGameMinutes / 60f;
        }
        public void BeginEventTimeBudget(Object owner, float maximumGameMinutes)
        {
            if (!owner || _timeBudgetOwner == owner || !IsFinite(maximumGameMinutes)) return;
            _timeBudgetOwner = owner;
            _timeBudgetRemaining = Mathf.Max(0f, maximumGameMinutes);
        }
        public void EndEventTimeBudget(Object owner)
        { if (_timeBudgetOwner == owner) { _timeBudgetOwner = null; _timeBudgetRemaining = 0f; } }
        private void ConsumeEventTime(float elapsedSeconds)
        {
            if (_timeBudgetOwner && _clock != null)
                _timeBudgetRemaining = Mathf.Max(0f, _timeBudgetRemaining - elapsedSeconds *
                    (ShiftEndHour - ShiftStartHour) * 60f / _clock.Duration);
        }

        public ShiftPhase CurrentPhase { get { return _phase; } }

        // ── Dev-only properties (not serialized, controlled via custom Editor) ──
        private float _devTimeScale = 1f;
        private bool  _devPaused;

        public float DevTimeScale
        {
            get => _devTimeScale;
            set => _devTimeScale = Mathf.Max(0.1f, value);
        }

        public bool DevPaused
        {
            get => _devPaused;
            set => _devPaused = value;
        }

        public float ShiftStartHour => shiftConfig != null ? shiftConfig.StartShiftHour : 18f;
        public float ShiftEndHour => shiftConfig != null ? shiftConfig.EndShiftHour : 23f;
        public float ShiftDuration => shiftConfig != null ? shiftConfig.ShiftDuration : 0f;
        public bool ContinueAfterEnd => continueAfterEnd;

        public float CurrentGameHour
        {
            get
            {
                if (shiftConfig == null || _clock == null) return ShiftStartHour;
                return shiftConfig.GetGameTimeFromProgress(_clock.Elapsed / _clock.Duration);
            }
        }

        public float NormalizedProgress => _clock != null ? _clock.GetNormalizedTime() : 0f;
        public float ElapsedShiftSeconds => _clock != null ? _clock.Elapsed : 0f;
        public event System.Action ShiftStarted;

        public void CaptureState(GameplayClockSaveData data)
        {
            if (data == null || _clock == null) return;
            data.captured = true;
            data.workFloorReached = _workFloorReached;
            data.elapsedSeconds = _clock.Elapsed;
            data.shiftDurationSeconds = _clock.Duration;
            data.startHour = ShiftStartHour;
            data.endHour = ShiftEndHour;
            data.phase = (int)_phase;
        }

        public bool RestoreState(GameplayClockSaveData data)
        {
            if (!CanRestoreState(data)) return false;

            ShiftPhase restoredPhase = (ShiftPhase)data.phase;

            // The day's shift length may have been retuned since the save: keep the same point of the shift
            // (the same in-game hour), not the same number of seconds.
            float elapsed = data.elapsedSeconds / data.shiftDurationSeconds * _clock.Duration;
            _clock.Restore(elapsed, restoredPhase == ShiftPhase.IN_PROGRESS);
            _phase = restoredPhase;
            _workFloorReached = data.workFloorReached || restoredPhase == ShiftPhase.IN_PROGRESS;
            eventChannel.PublishPhaseChanged(_phase);
            if (_workFloorReached) eventChannel.PublishWorkFloorReached();
            BroadcastProgress();
            return true;
        }

        public bool CanRestoreState(GameplayClockSaveData data)
        {
            if (data == null || !data.captured || _clock == null ||
                !IsFinite(data.elapsedSeconds) || !IsFinite(data.shiftDurationSeconds) ||
                !IsFinite(data.startHour) || !IsFinite(data.endHour) || data.shiftDurationSeconds <= 0f ||
                data.elapsedSeconds < 0f || (!continueAfterEnd && data.elapsedSeconds > data.shiftDurationSeconds + .01f))
                return false;
            // A different shift length or start/end hour than the save (the day was retuned) is fine:
            // RestoreState keeps the same point of the shift.

            ShiftPhase restoredPhase = (ShiftPhase)data.phase;
            return restoredPhase == ShiftPhase.PREPARING || restoredPhase == ShiftPhase.IN_PROGRESS;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        public void DevSeekToHour(float hour)
        {
            if (_clock == null || shiftConfig == null || !IsFinite(hour)) return;
            float start = shiftConfig.StartShiftHour;
            float end = shiftConfig.EndShiftHour;
            float total = end - start;
            if (total <= 0f) return;

            _clock.Seek((hour - start) / total);
            BroadcastProgress();
        }

        public bool TryAdvanceGameMinutes(float minutes)
        {
            float shiftMinutes = (ShiftEndHour - ShiftStartHour) * 60f;
            if (_phase != ShiftPhase.IN_PROGRESS || _clock == null || !IsFinite(minutes) ||
                minutes <= 0f || shiftMinutes <= 0f)
                return false;

            if (_timeBudgetOwner) minutes = Mathf.Min(minutes, _timeBudgetRemaining);
            if (minutes <= 0f) return false;
            float before = _clock.Elapsed;
            _clock.Seek(_clock.Elapsed / _clock.Duration + minutes / shiftMinutes);
            ConsumeEventTime(_clock.Elapsed - before);
            BroadcastProgress(isTimeSkip: true);
            return true;
        }

        private void Awake()
        {
            _encounterDirector = NightShiftJanitor.Core.SceneLookup.Find<AbnormalEventDirector>();
            if (shiftConfig == null)
            {
                Debug.LogError("[ShiftTimeManager] ShiftConfig is not assigned.", this);
                enabled = false;
                return;
            }
            if (eventChannel == null)
            {
                Debug.LogError("[ShiftTimeManager] ShiftEventChannel is not assigned.", this);
                enabled = false;
                return;
            }

            _clock = new GameClock(shiftConfig.ShiftDuration, continueAfterEnd);
        }

        private void OnEnable()
        {
            SubscribeToShiftStarters();
        }

        private void OnDisable()
        {
            UnsubscribeFromShiftStarters();
        }

        private void SubscribeToShiftStarters()
        {
            UnsubscribeFromShiftStarters();

            foreach (GameObject candidate in GameObject.FindGameObjectsWithTag(ShiftStarterTag))
            {
                if (!candidate.TryGetComponent(out Elevator shiftStarter))
                {
                    Debug.LogWarning(
                        $"[ShiftTimeManager] Tagged object '{candidate.name}' has no Elevator component.",
                        candidate);
                    continue;
                }

                shiftStarter.OnPlayerExited += TryStartShift;
                _shiftStarters.Add(shiftStarter);

                // The floor-10 exit trigger and its cabin teleporter share the same cabin.
                if (candidate.transform.parent != null &&
                    candidate.transform.parent.TryGetComponent(out ElevatorDoorController cabin))
                {
                    var teleporter = cabin.GetComponentInChildren<ElevatorTeleporter>();
                    if (teleporter != null && _workFloorElevators.Add(teleporter))
                        teleporter.PlayerArrived += HandleWorkFloorReached;
                }
            }

            if (_shiftStarters.Count == 0)
            {
                Debug.LogWarning(
                    $"[ShiftTimeManager] No active Elevator objects use the '{ShiftStarterTag}' tag.",
                    this);
            }
        }

        private void UnsubscribeFromShiftStarters()
        {
            foreach (Elevator shiftStarter in _shiftStarters)
            {
                if (shiftStarter != null)
                {
                    shiftStarter.OnPlayerExited -= TryStartShift;
                }
            }

            _shiftStarters.Clear();
            foreach (var teleporter in _workFloorElevators)
                if (teleporter != null) teleporter.PlayerArrived -= HandleWorkFloorReached;
            _workFloorElevators.Clear();
        }

        private void HandleWorkFloorReached()
        {
            if (_workFloorReached || _phase != ShiftPhase.PREPARING) return;

            _workFloorReached = true;
            eventChannel.PublishWorkFloorReached();
        }

        private void Start()
        {
            // Broadcast PREPARING so SkyController applies AFTERNOON sky on spawn.
            ChangePhase(ShiftPhase.PREPARING);
        }

        private void Update()
        {
            if (_phase != ShiftPhase.IN_PROGRESS) return;
            _cinematicPauses.RemoveWhere(owner=>owner==null);
            if (_devPaused || IsCinematicPaused) return;
            if (!continueAfterEnd && _clock.IsFinished())
            {
                _clock.Stop();
                return;
            }

            float delta = Time.deltaTime * _devTimeScale;
            if (_timeBudgetOwner)
                delta = Mathf.Min(delta, _timeBudgetRemaining * _clock.Duration /
                    Mathf.Max(.001f, (ShiftEndHour - ShiftStartHour) * 60f));
            float before = _clock.Elapsed;
            _clock.UpdateTime(delta);
            ConsumeEventTime(_clock.Elapsed - before);
            BroadcastProgress();

            if (!continueAfterEnd && _clock.IsFinished())
            {
                _clock.Stop();
                Debug.Log("[ShiftTimeManager] Shift clock reached its end time. Waiting for the player to end the shift.");
            }
        }

        /// <summary>
        /// Injects a ShiftConfig at runtime (called by DayBootstrapper before the shift starts).
        /// Must be called before TryStartShift(); safe to call in Start() order.
        /// </summary>
        public void InjectConfig(ShiftConfig config)
        {
            if (config == null)
            {
                Debug.LogWarning("[ShiftTimeManager] InjectConfig received a null config — keeping current.", this);
                return;
            }
            _encounterOwner = _timeBudgetOwner = null;
            _nextEncounterHour = _timeBudgetRemaining = 0f;
            shiftConfig = config;
            _clock = new GameClock(shiftConfig.ShiftDuration, continueAfterEnd);
            Debug.Log($"[ShiftTimeManager] Config injected: {config.name}");
        }

        /// <summary>
        /// Starts the shift. Called by Elevator.OnPlayerExited.
        /// Also callable from UnityEvent or any other script.
        /// </summary>
        public void TryStartShift()
        {
            if (_phase != ShiftPhase.PREPARING)
            {
                Debug.LogWarning("[ShiftTimeManager] TryStartShift ignored - not in PREPARING phase.", this);
                return;
            }

            _clock.Start();
            HandleWorkFloorReached();
            ChangePhase(ShiftPhase.IN_PROGRESS);
            ShiftStarted?.Invoke();
            BroadcastProgress();
            Debug.Log("[ShiftTimeManager] Shift started.");
        }

        /// <summary>
        /// Ends the shift after an explicit player or developer action.
        /// Reaching the clock's end time no longer calls this automatically.
        /// </summary>
        public void EndShift()
        {
            if (_phase == ShiftPhase.ENDED) return;

            _clock.Stop();
            ChangePhase(ShiftPhase.ENDED);
            eventChannel.PublishShiftEnded();
            Debug.Log("[ShiftTimeManager] Shift ended.");
        }

        private void ChangePhase(ShiftPhase next)
        {
            _phase = next;
            eventChannel.PublishPhaseChanged(next);
        }

        private void BroadcastProgress(bool isTimeSkip = false)
        {
            float progress = _clock.GetNormalizedTime();
            eventChannel.PublishTimeProgress(new TimePayload(progress, CurrentGameHour, _phase, isTimeSkip));
        }
    }
}
