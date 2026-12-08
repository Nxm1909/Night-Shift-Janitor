using System;
using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Controls elevator door open/close animations and automatic door behavior.
    ///
    /// The Animator lives on the elevator model root (parent of Door-Left / Door-Right).
    /// Player detection uses a referenced cabin trigger collider, which may be on a
    /// separate GameObject (e.g. Elevator_teleporter).
    ///
    /// Auto behavior:
    ///   • After teleport arrives  → waits <see cref="autoOpenDelay"/> then opens.
    ///   • Doors open + no Player  → starts <see cref="autoCloseDelay"/> countdown.
    ///   • Player enters           → cancels countdown.
    ///   • Player leaves           → restarts countdown.
    ///   • Countdown expires       → closes doors.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/Elevator/Elevator Door Controller")]
    public sealed class ElevatorDoorController : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Animator on the elevator model root (parent of Door-Left/Right). Auto-found if left empty.")]
        [SerializeField] private Animator doorAnimator;

        [Tooltip("The cabin trigger collider used to detect players inside. Can be on a different object (e.g. Elevator_teleporter).")]
        [SerializeField] private Collider cabinTrigger;

        [Header("Auto Behavior")]
        [Tooltip("Seconds after teleport before destination doors open automatically.")]
        [SerializeField, Min(0f)] private float autoOpenDelay = 2f;

        [Tooltip("Seconds without a Player inside before open doors close automatically.")]
        [SerializeField, Min(1f)] private float autoCloseDelay = 15f;

        [Tooltip("How often (seconds) to check for player presence when doors are open.")]
        [SerializeField, Min(0.1f)] private float playerCheckInterval = 0.5f;

        [Header("Detection")]
        [Tooltip("Tag used to identify the player (walks up the hierarchy).")]
        [SerializeField] private string playerTag = "Player";

        [Header("Safety")]
        [Tooltip("Maximum seconds to wait for an animation state before giving up.")]
        [SerializeField, Min(1f)] private float animationTimeout = 5f;

        // ── Animator hashes ─────────────────────────────────────────────────
        static readonly int OpenTrigger  = Animator.StringToHash("Open");
        static readonly int CloseTrigger = Animator.StringToHash("Close");
        static readonly int OpeningState = Animator.StringToHash("DoorOpening");
        static readonly int ClosingState = Animator.StringToHash("DoorClosing");

        // ── Public state ────────────────────────────────────────────────────

        /// <summary>True while a door animation coroutine is running.</summary>
        public bool IsAnimating { get; private set; }

        /// <summary>True when the doors are in the open position.</summary>
        public bool IsOpen { get; private set; }

        public bool IsRideReserved { get; private set; }

        private readonly System.Collections.Generic.HashSet<object> _openHolds = new();
        public bool HasAutomaticCloseHold => _openHolds.Count>0;
        public void HoldAutomaticClose(object owner, bool hold)
        {
            if (owner == null) return;
            if (hold) { _openHolds.Add(owner); CancelAutoClose(); }
            else _openHolds.Remove(owner);
        }

        internal bool TryReserveRide()
        {
            if (!isActiveAndEnabled || IsAnimating || IsRideReserved) return false;
            CancelAllPending();
            IsRideReserved = true;
            return true;
        }

        internal void ReleaseRide() => IsRideReserved = false;

        /// <summary>Raised after the open animation finishes.</summary>
        public event Action DoorOpened;

        /// <summary>Raised after the close animation finishes.</summary>
        public event Action DoorClosed;
        /// <summary>Raised when the animator begins moving the doors shut.</summary>
        public event Action DoorClosing;
        /// <summary>Raised when the animator begins moving the doors apart (DoorOpened only follows once they are open).</summary>
        public event Action DoorOpening;

        // ── Internal state ──────────────────────────────────────────────────
        private Coroutine _activeAnimation;
        private Coroutine _autoOpenCoroutine;
        private Coroutine _autoCloseCoroutine;
        private Coroutine _playerMonitor;

        // ═════════════════════════════════════════════════════════════════════
        //  PUBLIC API
        // ═════════════════════════════════════════════════════════════════════

        /// <summary>Opens doors (fire-and-forget). Cancels any pending auto behavior.</summary>
        public void OpenDoors()
        {
            if (IsRideReserved || (IsOpen && !IsAnimating)) return;
            CancelAllPending();
            _activeAnimation = StartCoroutine(RunOpen(null));
        }

        /// <summary>Closes doors (fire-and-forget). Cancels any pending auto behavior.</summary>
        public void CloseDoors()
        {
            CancelAllPending();
            _activeAnimation = StartCoroutine(RunClose(null));
        }

        /// <summary>Opens doors and yields until the animation completes.</summary>
        public IEnumerator OpenDoorsRoutine()
        {
            if (IsOpen && !IsAnimating) yield break;
            CancelAllPending();
            yield return RunOpen(null);
        }

        /// <summary>Closes doors and yields until the animation completes.</summary>
        public IEnumerator CloseDoorsRoutine()
        {
            if (!IsOpen && !IsAnimating) yield break;
            CancelAllPending();
            yield return RunClose(null);
        }

        /// <summary>Opens doors and invokes <paramref name="onComplete"/> when done.</summary>
        public Coroutine OpenDoorsAsync(Action onComplete = null)
        {
            if (IsRideReserved) return null;
            CancelAllPending();
            _activeAnimation = StartCoroutine(RunOpen(onComplete));
            return _activeAnimation;
        }

        /// <summary>Closes doors and invokes <paramref name="onComplete"/> when done.</summary>
        public Coroutine CloseDoorsAsync(Action onComplete = null)
        {
            CancelAllPending();
            _activeAnimation = StartCoroutine(RunClose(onComplete));
            return _activeAnimation;
        }

        /// <summary>
        /// Schedules an automatic door open after <see cref="autoOpenDelay"/> seconds.
        /// Call on the destination elevator after a teleport completes.
        /// </summary>
        public void ScheduleAutoOpen()
        {
            if (IsRideReserved) return;
            CancelAutoOpen();
            _autoOpenCoroutine = StartCoroutine(AutoOpenSequence());
        }

        // ═════════════════════════════════════════════════════════════════════
        //  ANIMATION SEQUENCES
        // ═════════════════════════════════════════════════════════════════════

        private IEnumerator RunOpen(Action onComplete)
        {
            CancelAutoClose();
            StopPlayerMonitor();
            yield return WaitForAnimatorState(OpenTrigger, OpeningState);
            IsOpen = true;
            _activeAnimation = null;
            DoorOpened?.Invoke();
            onComplete?.Invoke();
            StartPlayerMonitor();
        }

        private IEnumerator RunClose(Action onComplete)
        {
            CancelAutoClose();
            StopPlayerMonitor();
            yield return WaitForAnimatorState(CloseTrigger, ClosingState);
            IsOpen = false;
            _activeAnimation = null;
            DoorClosed?.Invoke();
            onComplete?.Invoke();
        }

        private IEnumerator WaitForAnimatorState(int triggerHash, int targetStateHash)
        {
            if (!ValidateAnimator()) yield break;

            IsAnimating = true;
            doorAnimator.SetTrigger(triggerHash);
            yield return null;

            float deadline = Time.time + animationTimeout;

            while (!IsInState(targetStateHash) && Time.time < deadline)
                yield return null;

            if (targetStateHash == ClosingState && IsInState(targetStateHash))
                DoorClosing?.Invoke();
            else if (targetStateHash == OpeningState && IsInState(targetStateHash))
                DoorOpening?.Invoke();

            while (IsInState(targetStateHash) &&
                   doorAnimator.GetCurrentAnimatorStateInfo(0).normalizedTime < 1f &&
                   Time.time < deadline)
            {
                yield return null;
            }

            if (Time.time >= deadline)
                Debug.LogWarning("[ElevatorDoor] Animation wait timed out.", this);

            IsAnimating = false;
        }

        // ═════════════════════════════════════════════════════════════════════
        //  AUTO-OPEN (after teleport)
        // ═════════════════════════════════════════════════════════════════════

        private IEnumerator AutoOpenSequence()
        {
            yield return new WaitForSeconds(autoOpenDelay);
            _autoOpenCoroutine = null;
            yield return RunOpen(null);
        }

        // ═════════════════════════════════════════════════════════════════════
        //  AUTO-CLOSE + PLAYER MONITORING
        //  Uses Physics.OverlapBox on the cabin trigger bounds so the
        //  DoorController does NOT need to be on the same GameObject as
        //  the trigger collider.
        // ═════════════════════════════════════════════════════════════════════

        private void StartPlayerMonitor()
        {
            StopPlayerMonitor();
            if (cabinTrigger != null)
                _playerMonitor = StartCoroutine(MonitorPlayerPresence());
        }

        private void StopPlayerMonitor()
        {
            if (_playerMonitor != null)
            {
                StopCoroutine(_playerMonitor);
                _playerMonitor = null;
            }
        }

        private IEnumerator MonitorPlayerPresence()
        {
            // Give physics a moment to settle after door opens.
            yield return new WaitForSeconds(0.5f);

            while (IsOpen)
            {
                bool playerInside = CheckPlayerInCabin();

                if (playerInside || _openHolds.Count > 0)
                {
                    CancelAutoClose();
                }
                else if (_autoCloseCoroutine == null)
                {
                    _autoCloseCoroutine = StartCoroutine(AutoCloseSequence());
                }

                yield return new WaitForSeconds(playerCheckInterval);
            }

            _playerMonitor = null;
        }

        private bool CheckPlayerInCabin()
        {
            if (cabinTrigger == null) return false;

            Collider[] hits = ElevatorTeleporter.FindCabinOverlaps(cabinTrigger, QueryTriggerInteraction.Ignore);

            foreach (Collider hit in hits)
            {
                if (hit == cabinTrigger) continue;
                if (IsPlayerCollider(hit)) return true;
            }

            return false;
        }

        private IEnumerator AutoCloseSequence()
        {
            yield return new WaitForSeconds(autoCloseDelay);
            _autoCloseCoroutine = null;

            if (IsOpen && _openHolds.Count == 0 && !CheckPlayerInCabin())
                yield return RunClose(null);
        }

        private bool IsPlayerCollider(Collider col)
        {
            if (col == null) return false;
            Transform t = col.transform;
            while (t != null)
            {
                if (t.CompareTag(playerTag)) return true;
                t = t.parent;
            }
            return false;
        }

        // ═════════════════════════════════════════════════════════════════════
        //  CANCEL HELPERS
        // ═════════════════════════════════════════════════════════════════════

        private void CancelAllPending()
        {
            CancelAutoOpen();
            CancelAutoClose();
            StopPlayerMonitor();
            if (_activeAnimation != null)
            {
                StopCoroutine(_activeAnimation);
                _activeAnimation = null;
            }
            IsAnimating = false;
        }

        private void CancelAutoOpen()
        {
            if (_autoOpenCoroutine == null) return;
            StopCoroutine(_autoOpenCoroutine);
            _autoOpenCoroutine = null;
        }

        private void CancelAutoClose()
        {
            if (_autoCloseCoroutine == null) return;
            StopCoroutine(_autoCloseCoroutine);
            _autoCloseCoroutine = null;
        }

        // ═════════════════════════════════════════════════════════════════════
        //  HELPERS
        // ═════════════════════════════════════════════════════════════════════

        private bool IsInState(int stateHash) =>
            doorAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash == stateHash;

        private bool ValidateAnimator()
        {
            if (doorAnimator != null) return true;
            Debug.LogWarning("[ElevatorDoor] No Animator assigned.", this);
            return false;
        }

        private void Reset()
        {
            doorAnimator = GetComponentInChildren<Animator>();
            cabinTrigger = GetComponentInParent<ElevatorTeleporter>()?.GetComponent<Collider>();
        }

        private void OnValidate()
        {
            if (doorAnimator == null)
                doorAnimator = GetComponentInChildren<Animator>();
        }

        private void OnDisable()
        {
            CancelAllPending();
            _openHolds.Clear();
            IsRideReserved = false;
            IsOpen = false;
        }
    }
}
