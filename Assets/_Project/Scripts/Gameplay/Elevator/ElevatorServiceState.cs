using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>One logical cabin shared by the two rendered elevator stops.</summary>
    [DisallowMultipleComponent]
    public sealed class ElevatorServiceState : MonoBehaviour
    {
        [SerializeField] private ElevatorTeleporter homeStop;
        [SerializeField] private ElevatorTeleporter otherStop;
        [SerializeField, Min(0f)] private float autoReturnDelaySeconds = 30f;
        [SerializeField] private ElevatorTeleporter currentLocation;
        [SerializeField] private bool moving;
        private float _returnRemaining;
        private ElevatorDoorController _returnSourceDoor, _returnHomeDoor;

        public ElevatorTeleporter CurrentLocation => currentLocation ? currentLocation : homeStop;
        public ElevatorTeleporter HomeStop => homeStop;
        public bool IsBusy => moving;
        public float ReturnRemainingSeconds => Mathf.Max(0f,_returnRemaining);
        public bool IsAt(ElevatorTeleporter stop) => CurrentLocation==stop;

        private void Awake()=>ResetToHome();
        public void ResetToHome()
        {
            StopAllCoroutines();ReleaseReturnDoors();moving=false;currentLocation=homeStop;_returnRemaining=autoReturnDelaySeconds;
        }
        internal bool TryReserve()
        {
            if(moving||!isActiveAndEnabled)return false;
            moving=true;return true;
        }
        internal void Release(){moving=false;_returnRemaining=autoReturnDelaySeconds;}
        internal void RecordArrival(ElevatorTeleporter stop){currentLocation=stop;_returnRemaining=autoReturnDelaySeconds;}
        internal void RestoreLocation(ElevatorTeleporter stop,float remaining)
        {currentLocation=stop;_returnRemaining=remaining;moving=false;}
        internal void InferLegacyOccupiedStop()
        {
            var player=NightShiftJanitor.Core.PlayerInputs.Instance;
            if(player&&player.TryGetComponent<CharacterController>(out var body)&&otherStop&&otherStop.IsInsideCabin(body.bounds.center))RecordArrival(otherStop);
        }
        private void Update()
        {
            if(moving||!CurrentLocation||CurrentLocation==homeStop||Time.deltaTime<=0f)return;
            var game=NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();
            if(game&&(!game.IsGameplayActive||game.IsGameplayPaused))return;
            if(CurrentLocation.HasActorsInCabin||CurrentLocation.DoorController?.HasAutomaticCloseHold==true)
            {_returnRemaining=autoReturnDelaySeconds;return;}
            _returnRemaining-=Time.deltaTime;
            if(_returnRemaining<=0f&&CurrentLocation.IsReadyToTravel&&
                CurrentLocation.DoorController?.IsAnimating!=true&&homeStop.DoorController?.IsAnimating!=true)
                StartCoroutine(ReturnHome());
        }
        private IEnumerator ReturnHome()
        {
            var source=CurrentLocation;
            if(!TryReserve())yield break;
            var sourceDoor=source.DoorController;
            var homeDoor=homeStop.DoorController;
            if(sourceDoor&&!sourceDoor.TryReserveRide()){Release();yield break;}
            _returnSourceDoor=sourceDoor;
            if(homeDoor&&!homeDoor.TryReserveRide()){ReleaseReturnDoors();Release();yield break;}
            _returnHomeDoor=homeDoor;
            if(_returnSourceDoor)yield return _returnSourceDoor.CloseDoorsRoutine();
            // Never take a player/NPC away just because an idle timer expired.
            if(source.HasActorsInCabin)
            {
                if(_returnSourceDoor)yield return _returnSourceDoor.OpenDoorsRoutine();
            }
            else
            {
                if(_returnHomeDoor)yield return _returnHomeDoor.CloseDoorsRoutine();
                source.TryRelocateUnattended();
            }
            ReleaseReturnDoors();Release();
        }
        private void ReleaseReturnDoors()
        {
            if(_returnSourceDoor)_returnSourceDoor.ReleaseRide();if(_returnHomeDoor)_returnHomeDoor.ReleaseRide();
            _returnSourceDoor=null;_returnHomeDoor=null;
        }
        private void OnDisable(){StopAllCoroutines();ReleaseReturnDoors();moving=false;}
    }
}
