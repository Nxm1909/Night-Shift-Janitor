using System.Collections;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public sealed partial class CampusArrivalCutscene
    {
        [Header("Guard boarding reminders")]
        [SerializeField, Min(1f)] private float boardingMaximumDistance = 15f;
        [SerializeField, Min(1f)] private float boardingPatienceSeconds = 20f;
        [SerializeField, Min(1f)] private float guardChaseSpeed = 5.2f;
        private bool boardingWaitActive, draggingPlayer;
        private float boardingWaitElapsed;
        private Transform draggedWrist;

        private bool PlayerFullyInsideBoardingCabin()
        {
            if(!boardingElevator||!capsule)return false;
            var cabin=boardingElevator.GetComponent<Collider>().bounds;
            var body=capsule.bounds;
            return boardingElevator.IsInsideCabin(body.center)&&
                body.min.x>=cabin.min.x+.03f&&body.max.x<=cabin.max.x-.03f&&
                body.min.z>=cabin.min.z+.03f&&body.max.z<=cabin.max.z-.03f;
        }

        private void UpdateBoardingWait()
        {
            if(!boardingWaitActive||!boardingElevator||!boardingDoor||Time.timeScale<=0f)return;
            if(PlayerFullyInsideBoardingCabin())
            {
                StartBoardedRide();return;
            }
            boardingWaitElapsed+=Time.deltaTime;
            bool tooFar=Vector3.ProjectOnPlane(player.transform.position-boardingElevator.transform.position,Vector3.up).magnitude>boardingMaximumDistance;
            if(!tooFar&&boardingWaitElapsed<boardingPatienceSeconds)return;
            boardingWaitActive=false;
            sequence=StartCoroutine(RetrievePlayer(tooFar));
        }

        private void StartBoardedRide()
        {
            var button=RideButton(boardingElevator);
            if(!button||!boardingDoor.IsOpen||boardingDoor.IsAnimating||boardingDoor.IsRideReserved)return;
            button.Interact(player.gameObject);
            if(button.IsRiding)boardingWaitActive=false;
        }

        private IEnumerator RetrievePlayer(bool wanderedAway)
        {
            Stage="GuardRetrievingPlayer";
            dialogue=PlayerDialogueUI.ShowConversation(GuardName,(wanderedAway?
                GameLocalization.Pair("Ê đi đâu đó! Không đi làm à","Hey, where are you going? Aren't you here to work?"):
                GameLocalization.Pair("Vào nhanh lên để còn làm việc","Get in, we've got work to do."),false));
            var route=new GuardRoutePlanner(guardCapsule,player.transform);
            float stalled=0f;
            while(Vector3.ProjectOnPlane(player.transform.position-guard.transform.position,Vector3.up).magnitude>1.15f)
            {
                Vector3 previous=guard.transform.position;
                if(route.Next(player.transform.position,out var point))
                {
                    Vector3 delta=Vector3.ProjectOnPlane(point-previous,Vector3.up);
                    if(delta.sqrMagnitude>.001f)guard.transform.rotation=Quaternion.LookRotation(delta);
                    guardCapsule.Move(Vector3.ClampMagnitude(delta,guardChaseSpeed*Time.deltaTime)+Vector3.down*2f*Time.deltaTime);
                }
                float distance=Vector3.ProjectOnPlane(guard.transform.position-previous,Vector3.up).magnitude;
                guard.SetWalking(distance/Mathf.Max(.001f,Time.deltaTime));
                stalled=distance<.001f?stalled+Time.deltaTime:0f;
                if(stalled>10f){Abort();yield break;}
                yield return null;
            }
            LockArrivalControls();keepGuardInFrame=false;
            player.SetScriptedControlPermissions(this,allowLook:true);
            look.SetScriptedFreeLook(true);
            var rig=player.GetComponentInChildren<Animator>();
            if(rig&&rig.isHuman)
            {
                draggedWrist=rig.GetBoneTransform(HumanBodyBones.LeftHand);
                guard.SetGrabPartner(player.transform,rig.GetBoneTransform(HumanBodyBones.LeftUpperArm),
                    rig.GetBoneTransform(HumanBodyBones.LeftLowerArm),draggedWrist);
            }
            draggingPlayer=true;Stage="GuardDraggingPlayer";
            dialogue?.Clear();
            dialogue=PlayerDialogueUI.ShowConversation(GuardName,
                (GameLocalization.Pair("Cái cậu này...","For crying out loud."),false),
                (GameLocalization.Pair("Có muốn đi làm không vậy?","Do you want to work or not?"),false));
            escortTrail.Clear();escortTrailCursor=1;
            // Rejoin the authored route at its closest point, then take the same
            // obstacle-aware route into the cabin. No teleport back to the guard.
            int nearest=0;
            for(int i=1;i<elevatorPath.Length;i++)
                if((elevatorPath[i]-guard.transform.position).sqrMagnitude<(elevatorPath[nearest]-guard.transform.position).sqrMagnitude)nearest=i;
            for(int i=nearest;i<elevatorPath.Length;i++)
            {yield return EscortLeg(elevatorPath[i],true,true);if(!IsPlaying)yield break;}
            yield return EscortTo(GuardCabinFloor(boardingElevator),true);
            if(!IsPlaying)yield break;
            Vector3 cabinFloor=boardingElevator.GetComponent<Collider>().bounds.center;
            Vector3 awayFromGuard=Vector3.ProjectOnPlane(cabinFloor-guard.transform.position,Vector3.up).normalized;
            cabinFloor+=awayFromGuard*.85f;
            cabinFloor.y=boardingElevator.transform.position.y;
            yield return WalkPlayer(cabinFloor);
            if(!IsPlaying)yield break;
            draggingPlayer=false;guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            guard.SetGrabPartner(null,null,null,null);
            while(dialogue&&dialogue.IsPlaying)yield return null;
            FinishInteractiveStage("AwaitElevator");
            boardingWaitActive=true;
            StartBoardedRide();
        }

        private void UpdateDragGrip()
        {
            if(draggingPlayer&&guard&&player)
                guard.SetGesture(GuardPresentation.Gesture.Grab,
                    draggedWrist?draggedWrist.position:player.transform.position+Vector3.up);
        }
    }
}
