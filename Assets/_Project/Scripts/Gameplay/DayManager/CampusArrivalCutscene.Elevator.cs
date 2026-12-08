using System.Collections;
using System.Linq;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public sealed partial class CampusArrivalCutscene
    {
        private ElevatorTeleporter boardingElevator;
        private ElevatorDoorController boardingDoor;
        private Vector3 authoredCartPosition;
        private Quaternion authoredCartRotation;
        private bool hasHallwayLookPoint;
        private Vector3 hallwayLookPoint;
        public ElevatorTeleporter EscortElevator => boardingElevator ? boardingElevator : SelectLobbyElevator();

        private void Awake()
        {
            if(cart){authoredCartPosition=cart.transform.position;authoredCartRotation=cart.transform.rotation;}
        }
        private void MigrateElevatorTutorial()
        {
            if(Run==null||Run.guardElevatorTutorialVersion>=1)return;
            if(Run.guardOrientationStep>=4){Run.guardAccompaniedToWork=true;Run.guardReturnedFromWork=true;}
            if(cart&&authoredCartPosition.x < -500f&&cart.transform.position.x > -500f)
            {
                cart.Release();cart.transform.SetPositionAndRotation(authoredCartPosition,authoredCartRotation);
                if(cart.TryGetComponent<Rigidbody>(out var body)){body.position=authoredCartPosition;body.rotation=authoredCartRotation;}
                Physics.SyncTransforms();
            }
            Run.guardElevatorTutorialVersion=1;
        }
        private ElevatorTeleporter SelectLobbyElevator()
        {
            Vector3 end=elevatorPath!=null&&elevatorPath.Length>0?elevatorPath[elevatorPath.Length-1]:player.transform.position;
            return groundElevators?.Where(e=>e).OrderBy(e=>Vector3.Distance(e.transform.position,end)).FirstOrDefault();
        }
        private Vector3 GuardCabinFloor(ElevatorTeleporter elevator)
        {
            var bounds=elevator.GetComponent<Collider>().bounds;
            Vector3 inward=Vector3.ProjectOnPlane(bounds.center-elevatorPath[elevatorPath.Length-1],Vector3.up).normalized;
            if(inward.sqrMagnitude<.01f)inward=elevator.transform.forward;
            Vector3 point=bounds.center+Vector3.Cross(Vector3.up,inward)*.5f;
            point.y=elevator.transform.position.y+.04f;
            return point;
        }
        private void EnsureGuardPassenger()
        {
            if(!guard.GetComponent<ElevatorPassenger>())guard.gameObject.AddComponent<ElevatorPassenger>();
        }
        private static ElevatorButtonInteract RideButton(ElevatorTeleporter elevator) =>
            FindObjectsByType<ElevatorButtonInteract>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                .FirstOrDefault(b=>b.ControlledElevator==elevator);

        private IEnumerator BoardLobbyElevator()
        {
            boardingElevator=SelectLobbyElevator();
            if(!boardingElevator||!boardingElevator.DoorController){Debug.LogError("Orientation elevator is missing.",this);Abort();yield break;}
            Stage="GuardBoarding";EnsureGuardPassenger();
            boardingDoor=boardingElevator.DoorController;
            boardingDoor.HoldAutomaticClose(this,true);
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            var call=FindObjectsByType<ElevatorCallButtonInteract>(FindObjectsSortMode.None).FirstOrDefault(b=>b.ControlledDoor==boardingDoor);
            var callShape=call?call.GetComponentInChildren<Collider>():null;
            Vector3 pressPoint=callShape?callShape.bounds.center:boardingElevator.GetComponent<Collider>().bounds.center+boardingElevator.ExitDirection*4f;
            pressPoint+=boardingElevator.ExitDirection*Mathf.Max(.9f,guardCapsule.radius*guard.transform.lossyScale.x+.5f);
            pressPoint.y=boardingElevator.transform.position.y;
            yield return EscortTo(pressPoint,false);
            if(!IsPlaying)yield break;
            if(call){call.Interact(guard.gameObject);while(call.IsCalling)yield return null;}
            else yield return boardingElevator.DoorController.OpenDoorsRoutine();
            yield return GuardSays(("Tôi dẫn cậu lên tầng","I'll take you upstairs."),
                ("Sau này tự đi lên mà dọn đấy","Next time, head upstairs and clean on your own."));
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            yield return EscortTo(GuardCabinFloor(boardingElevator),false);
            if(!IsPlaying)yield break;
            StopArrivalMotion();FacePlayer();Completed=true;
            boardingWaitElapsed=0f;boardingWaitActive=true;
            FinishInteractiveStage("AwaitElevator");
        }
        private void ReleaseBoardingDoor()
        {
            if(boardingDoor)boardingDoor.HoldAutomaticClose(this,false);
            boardingDoor=null;
        }
        private void OrientPlayerToExit(ElevatorTeleporter elevator)
        {
            look.SetScriptedFreeLook(false);look.CancelFocus();StopArrivalMotion();
            player.transform.rotation=Quaternion.LookRotation(elevator.ExitDirection);
            look.RestoreCameraPitch(0f);
        }
        public Vector3 HallwayLookPoint
        {
            get
            {
                if(hasHallwayLookPoint)return hallwayLookPoint;
                Vector3 eye=look.PlayerCamera.position;
                var room=FindObjectsByType<NightShiftJanitor.Gameplay.Stress.ClassroomHidingDoor>(FindObjectsSortMode.None)
                    .Where(r=>Vector3.ProjectOnPlane(r.Center-eye,Vector3.up).magnitude>=4f&&
                        Vector3.ProjectOnPlane(r.Center-eye,Vector3.up).magnitude<80f)
                    .OrderBy(r=>Vector3.ProjectOnPlane(r.Center-eye,Vector3.up).sqrMagnitude).FirstOrDefault();
                var point=room?room.Center:eye+arrivedWorkElevator.ExitDirection*10f;
                point.y=eye.y;hallwayLookPoint=point;hasHallwayLookPoint=true;return point;
            }
        }
        private void RestoreGuardInLobbyCabin()
        {
            boardingElevator=SelectLobbyElevator();EnsureGuardPassenger();
            if(boardingElevator)
            {
                PlaceGuard(GuardCabinFloor(boardingElevator),Quaternion.identity,true);
                boardingDoor=boardingElevator.DoorController;
                if(boardingDoor){boardingDoor.HoldAutomaticClose(this,true);boardingDoor.OpenDoors();}
                boardingWaitElapsed=0f;boardingWaitActive=Run?.guardFlashlightGiven==true;
            }
        }
        private void RestoreGuardOnWorkFloor()
        {
            arrivedWorkElevator=groundElevators?.Where(e=>e&&e.DestinationElevator).Select(e=>e.DestinationElevator)
                .OrderBy(e=>Vector3.Distance(e.transform.position,player.transform.position)).FirstOrDefault();
            if(!arrivedWorkElevator)return;
            guard.gameObject.SetActive(true);EnsureGuardPassenger();
            PlaceGuard(GuardCabinFloor(arrivedWorkElevator),Quaternion.identity,true);
            OrientPlayerToExit(arrivedWorkElevator);
            if(arrivedWorkElevator.DoorController&&!arrivedWorkElevator.DoorController.IsOpen)arrivedWorkElevator.DoorController.ScheduleAutoOpen();
            sequence=StartCoroutine(WaitForExitAndReturn());
        }
        private IEnumerator WaitForExitAndReturn()
        {
            yield return null;
            var upstairs=arrivedWorkElevator;
            var door=upstairs.DoorController;
            boardingDoor=door;
            if(door)door.HoldAutomaticClose(this,true);
            while(door&&(door.IsRideReserved||!door.IsOpen))yield return null;
            Stage="AwaitPlayerExit";
            var cabin=upstairs.GetComponent<Collider>();
            while(cabin.bounds.Intersects(capsule.bounds))yield return null;
            Stage="GuardFarewell";
            keepGuardInFrame=false;
            guard.SetWalking(0f);FacePlayer();
            // The player keeps control outside. Hold the door only for these two lines,
            // then let the NPC ride close it immediately rather than waiting for auto-close.
            dialogue=PlayerDialogueUI.ShowConversation(GuardName,
                (GameLocalization.Pair("Tôi dẫn cậu tới đây thôi.","This is as far as I'll take you."),false),
                (GameLocalization.Pair("làm việc chăm chỉ nhá","Work hard, alright?"),false));
            while(dialogue&&dialogue.IsPlaying)yield return null;
            while(cabin.bounds.Intersects(capsule.bounds))yield return null;
            ReleaseBoardingDoor();
            Stage="GuardReturning";
            bool atLobby=groundElevators.Any(e=>e&&e.IsInsideCabin(guardCapsule.bounds.center));
            if(!atLobby)
            {
                // Cabins have different footprints. If a door animation nudged the NPC
                // out of the trigger, seat him safely behind the closed doors first.
                if(!upstairs.IsInsideCabin(guardCapsule.bounds.center))
                    PlaceGuard(GuardCabinFloor(upstairs),guard.transform.rotation,true);
                var button=RideButton(upstairs);
                if(!button){Debug.LogError("Guard return elevator button is missing.",this);sequence=null;yield break;}
                while(button&&!button.TryRideWithNpc(guard.transform))yield return new WaitForSeconds(.25f);
                // TryTravel has moved the guard downstairs once the upstairs doors are shut.
                // His destination arrival timer must not delay the player's hallway thought.
                while(button&&button.IsRiding&&!groundElevators.Any(e=>e&&e.IsInsideCabin(guardCapsule.bounds.center)))yield return null;
                if(!groundElevators.Any(e=>e&&e.IsInsideCabin(guardCapsule.bounds.center)))
                {Debug.LogError("Guard did not reach the lobby.",this);sequence=null;yield break;}
            }
            guard.SetWalking(0f);guard.gameObject.SetActive(false);
            Run.guardReturnedFromWork=true;
            Completed=true;Stage="Complete";sequence=null;
            workFloorLookPending=!Run.firstWorkFloorLookSeen;
            if(workFloorLookPending&&CanLookAroundWorkFloor())
            {workFloorLookPending=false;PlayWorkFloorThought();}
        }
    }
}
