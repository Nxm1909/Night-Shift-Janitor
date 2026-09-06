using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Central shift orchestrator. Owns GameClock, manages ShiftPhase,
    /// computes game-world hour, and publishes all events through ShiftEventChannel.
    /// Does NOT render sky or update UI.
    /// </summary>
    public sealed class ShiftTimeManager : MonoBehaviour
    {
        [Header("Configuration")]
        [SerializeField] private ShiftConfig shiftConfig;

        [Header("Event Channel")]
        [SerializeField] private ShiftEventChannel eventChannel;

        [Header("Scene References (optional)")]
        [Tooltip("Wire the Elevator here — subscribes to OnPlayerExited to start the shift.")]
        [SerializeField] private Elevator elevator;

        private ShiftPhase _phase = ShiftPhase.PREPARING;
        private GameClock  _clock;

        public ShiftPhase CurrentPhase { get { return _phase; } }

        private void Awake()
        {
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

            _clock = new GameClock(shiftConfig.ShiftDuration);
        }

        private void OnEnable()
        {
            if (elevator != null)
                elevator.OnPlayerExited += TryStartShift;
        }

        private void OnDisable()
        {
            if (elevator != null)
                elevator.OnPlayerExited -= TryStartShift;
        }

        private void Start()
        {
            // Broadcast PREPARING so SkyController applies AFTERNOON sky on spawn.
            ChangePhase(ShiftPhase.PREPARING);
        }

        private void Update()
        {
            if (_phase != ShiftPhase.IN_PROGRESS) return;

            _clock.UpdateTime(Time.deltaTime);
            BroadcastProgress();

            if (_clock.IsFinished())
                EndShift();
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
            shiftConfig = config;
            _clock = new GameClock(shiftConfig.ShiftDuration);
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
            ChangePhase(ShiftPhase.IN_PROGRESS);
            BroadcastProgress();
            Debug.Log("[ShiftTimeManager] Shift started.");
        }

        /// <summary>Ends the shift. Called internally when clock finishes.</summary>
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

        private void BroadcastProgress()
        {
            float progress = _clock.GetNormalizedTime();
            float gameHour = shiftConfig.GetGameTimeFromProgress(progress);
            eventChannel.PublishTimeProgress(new TimePayload(progress, gameHour, _phase));
        }
    }
}
