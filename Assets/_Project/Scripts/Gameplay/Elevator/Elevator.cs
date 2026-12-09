using System;
using UnityEngine;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Save;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Elevator trigger — handles the start-of-shift mechanic:
    ///   Player walks INTO the trigger  → recorded, nothing happens.
    ///   Player walks BACK OUT after accepting the day's mission
    ///                                  → OnPlayerExited raised once.
    ///
    /// Day transition is now handled automatically by DayTransitionController
    /// via ShiftEventChannel.OnShiftEnded — no elevator interaction required.
    ///
    /// Setup:
    ///   1. Attach a Collider with Is Trigger = true.
    ///   2. Ensure the Player has the tag set in <see cref="playerTag"/>.
    ///   3. Give this GameObject the "shiftStarter" tag so ShiftTimeManager discovers it.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/TimeShift/Elevator")]
    [RequireComponent(typeof(Collider))]
    public sealed class Elevator : MonoBehaviour
    {
        [Tooltip("Tag on the Player GameObject (default: 'Player').")]
        [SerializeField] private string playerTag = "Player";

        /// <summary>Raised once when the player exits the elevator trigger (starts the shift).</summary>
        public event Action OnPlayerExited;

        private bool _playerInside;
        private bool _fired;
        private MissionSystem _missionSystem;
        private CharacterController _exitingPlayer;
        private bool _exitPending;

        public string PersistentId => PersistentWorldObject.EnsureIdentity(gameObject).StableId;

        public void CaptureSaveData(ElevatorSaveData data)
        {
            if (data == null) return;
            data.stableId = PersistentId;
            data.playerInside = _playerInside || _exitPending;
            data.fired = _fired;
        }

        public bool CanRestoreSaveData(ElevatorSaveData data) => data != null && data.stableId == PersistentId && (!data.fired || !data.playerInside);

        public bool RestoreSaveData(ElevatorSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            _playerInside = data.playerInside;
            _fired = data.fired;
            _exitPending=false;
            _exitingPlayer=_playerInside?NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Core.PlayerController>()?.GetComponent<CharacterController>():null;
            return true;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!other.CompareTag(playerTag)) return;
            _exitingPlayer=other.GetComponentInParent<CharacterController>();
            if(_exitingPlayer&&CabinBounds().Contains(_exitingPlayer.bounds.center))
            {_playerInside=true;_exitPending=false;}
        }

        private void OnTriggerExit(Collider other)
        {
            if (!other.CompareTag(playerTag)) return;
            if (!_playerInside || _fired) return;

            _playerInside = false;
            if (!HasAcceptedMission()) return;
            _exitingPlayer=other.GetComponentInParent<CharacterController>();
            _exitPending=true;
        }
        private void Update()
        {
            if(_fired||!_exitingPlayer||!_exitingPlayer.enabled||Time.timeScale<=0)return;
            var bounds=CabinBounds();
            if(bounds.Contains(_exitingPlayer.bounds.center)){_playerInside=true;_exitPending=false;return;}
            if(!_exitPending&&!_playerInside)return;
            var door=GetComponentInParent<ElevatorDoorController>();
            if(door&&(!door.IsOpen||door.IsAnimating||door.IsRideReserved))return;
            bounds.Expand(.3f);
            if(bounds.Intersects(_exitingPlayer.bounds)||!HasAcceptedMission())return;
            _exitPending=false;_playerInside=false;_fired=true;
            OnPlayerExited?.Invoke();
            Debug.Log("[Elevator] Player fully exited through open doors — OnPlayerExited raised.");
        }
        private Bounds CabinBounds()
        {
            var door=GetComponentInParent<ElevatorDoorController>();
            var teleporter=door?door.GetComponentInChildren<ElevatorTeleporter>():null;
            return teleporter?teleporter.GetComponent<Collider>().bounds:GetComponent<Collider>().bounds;
        }

        /// <summary>
        /// Manually trigger the exit (bypasses the collider check).
        /// </summary>
        public void ActivateExit()
        {
            if (_fired || !HasAcceptedMission()) return;
            _playerInside = false;
            _exitPending = false;
            _fired = true;
            OnPlayerExited?.Invoke();
            Debug.Log("[Elevator] ActivateExit() called manually.");
        }

        private bool HasAcceptedMission()
        {
            if (_missionSystem == null)
                _missionSystem = NightShiftJanitor.Core.SceneLookup.Find<MissionSystem>();

            return _missionSystem != null && _missionSystem.IsAccepted;
        }

        private void OnValidate()
        {
            if (TryGetComponent<Collider>(out var col) && !col.isTrigger)
                Debug.LogWarning("[Elevator] Collider should have Is Trigger = true.", this);
        }
    }
}
