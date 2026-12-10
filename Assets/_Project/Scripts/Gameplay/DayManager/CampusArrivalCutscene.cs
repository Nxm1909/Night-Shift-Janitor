using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [DefaultExecutionOrder(200)]
    public sealed partial class CampusArrivalCutscene : MonoBehaviour
    {
        [SerializeField] private PlayerController player;
        [SerializeField] private GuardPresentation guard;
        [SerializeField] private ShiftNotebook notebook;
        [SerializeField] private Vector3[] entrancePath, escortPath;
        [SerializeField] private Vector3 notebookStandPoint;
        [SerializeField, Min(.2f)] private float walkSpeed=2.4f;
        [Tooltip("The guard's walking pace when he leads the player or steps around (a brisk adult walk). The Walk clip is " +
                 "built for GuardPresentation.WalkClipSpeed, so pace far from it makes the steps hurried or slow.")]
        [SerializeField, Min(.5f)] private float guardWalkSpeed=GuardPresentation.WalkClipSpeed;
        private const float GuardAcceleration=4f,GuardDeceleration=5f;
        private float escortPace;
        private Coroutine sequence;
        private PlayerLook look;
        private PlayerMovement movement;
        private CharacterController capsule,guardCapsule;
        private PlayerDialogueUI dialogue;
        private System.IDisposable dialogueHud;
        private bool keepGuardInFrame;
        public bool IsPlaying => sequence!=null||IsIntroPlaying;
        public bool Completed { get; private set; }
        public string Stage { get; private set; }
        public Vector3[] EntrancePath=>entrancePath;
        public Vector3[] EscortPath=>escortPath;
        public bool CanBegin => player&&guard&&notebook&&entrancePath!=null&&entrancePath.Length>=2&&escortPath!=null&&escortPath.Length>=2;

        public bool TryBegin()
        {
            var data=PlayerDataManager.Instance?.Data;
            if(!CanBegin)return false;
            InitializeOrientation();
            if(data?.run!=null&&data.run.currentDay==1&&data.run.guardOrientationStep>0){RestoreOrientation();return false;}
            if(IsPlaying||!CanBegin||!ShouldPlay(data))return false;
            if(ShouldPlayIntro(data)){_introRoutine=StartCoroutine(PlayIntro());return true;}
            Begin();return true;
        }
        public static bool ShouldPlay(PlayerSaveData data) => data?.run!=null&&data.gameplay?.hasResumeState!=true&&
            (data.run.currentDay==1?!data.run.campusArrivalSeen:data.run.campusArrivalDay!=data.run.currentDay);
        public void Begin()
        {
            if(IsPlaying||!CanBegin)return;
            PrepareArrival();
            Completed=false;LockArrivalControls();dialogueHud=PlayerDialogueUI.BeginInteraction();sequence=StartCoroutine(Play());
        }
        private void PrepareArrival()
        {
            InitializeOrientation();
            look=player.GetComponent<PlayerLook>();movement=player.GetComponent<PlayerMovement>();
            capsule=player.GetComponent<CharacterController>();guardCapsule=guard.GetComponent<CharacterController>();
        }
        private void ResolveNotebookApproach()
        {
            if (!notebook || !guardCapsule || entrancePath == null || entrancePath.Length == 0) return;
            Vector3 focus = notebook.FocusPoint;
            float floor = entrancePath[0].y;
            float scale = guardCapsule.transform.lossyScale.y;
            float radius = guardCapsule.radius * Mathf.Max(guardCapsule.transform.lossyScale.x, guardCapsule.transform.lossyScale.z) + .12f;
            float height = guardCapsule.height * scale;
            float best = float.PositiveInfinity;
            for (int i=0;i<24;i++)
            {
                float angle=i*Mathf.PI/12f;
                Vector3 candidate=focus+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*2.1f;
                candidate.y=floor;
                if (!Physics.Raycast(candidate+Vector3.up*.6f,Vector3.down,out var ground,1.4f,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)||ground.normal.y<.65f) continue;
                candidate.y=ground.point.y;
                bool blocked=false;
                foreach(var hit in Physics.OverlapCapsule(candidate+Vector3.up*(radius+.3f),
                    candidate+Vector3.up*(height-radius),radius,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    if(!hit.transform.IsChildOf(guard.transform)&&!hit.transform.IsChildOf(player.transform)&&hit.bounds.max.y>candidate.y+.3f)
                    {blocked=true;break;}
                Vector3 eye=candidate+Vector3.up*(height*.75f);
                Vector3 view=focus-eye;
                foreach(var hit in Physics.RaycastAll(eye,view.normalized,view.magnitude,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    if(!hit.transform.IsChildOf(notebook.transform)&&!hit.transform.IsChildOf(guard.transform)&&
                        !hit.transform.IsChildOf(player.transform)){blocked=true;break;}
                if(blocked)continue;
                float score=Vector3.Distance(candidate,guard.transform.position);
                if(score<best){best=score;notebookStandPoint=candidate;}
            }
        }
        private IEnumerator Play()
        {
            if(_arriveStanding)
            {
                // After the intro film the player already stands inside the gate: look around from there.
                _arriveStanding=false;_arrivedFromIntro=true;
                yield return LookAroundAfterArrival();
                yield break;
            }
            _arrivedFromIntro=false;
            Stage="EnterGate";
            float bottom=capsule.center.y-capsule.height*.5f;
            capsule.enabled=false;player.transform.position=entrancePath[0]-Vector3.up*bottom;capsule.enabled=true;
            Vector3 forward=Vector3.ProjectOnPlane(entrancePath[1]-entrancePath[0],Vector3.up).normalized;
            player.transform.rotation=Quaternion.LookRotation(forward);
            LightingModeController.NotifyTeleported(player.transform);
            for(int i=1;i<entrancePath.Length;i++){yield return WalkPlayer(entrancePath[i]);if(!IsPlaying)yield break;}
            yield return LookAroundAfterArrival();
        }
        private IEnumerator LookAroundAfterArrival()
        {
            Stage="LookAround";
            Vector3 eye=look.PlayerCamera.position,front=player.transform.forward;
            dialogue=PlayerDialogueUI.ShowThought(Run?.currentDay>1?
                GameLocalization.Pair("Không biết hôm nay làm gì nhỉ?","Wonder what I'll be doing today."):
                GameLocalization.Pair("Cuối cùng cũng đến nơi.","Finally. Made it."));
            yield return Focus(eye+front*9-player.transform.right*6,.8f);
            yield return Focus(eye+front*9+player.transform.right*6,1.2f);
            yield return Focus(eye+front*10,.7f);
            yield return ContinueAfterGate();
        }
        private IEnumerator ContinueAfterGate()
        {
            Stage="GuardApproach";
            yield return null;
            if(Run!=null&&Run.currentDay>1)
            {
                while(dialogue&&dialogue.IsPlaying)yield return null;
                Run.campusArrivalDay=Run.currentDay;Completed=true;Stage="Complete";Release();sequence=null;yield break;
            }
            // The guard approaches from outside the player's view, then reaches the shoulder.
            PlaceGuard(player.transform.position+player.transform.right*1.05f-player.transform.forward*.35f,
                Quaternion.LookRotation(-player.transform.right));
            while(dialogue&&dialogue.IsPlaying)yield return null;
            yield return new WaitForSeconds(1f);
            Stage="ShoulderTap";
            Vector3 shoulder=look.PlayerCamera.position+player.transform.right*.35f-Vector3.up*.35f;
            // The replacement rig has a different arm span. Approach within reach before
            // the player turns around, keeping the feet on the same floor.
            Vector3 reachDelta=shoulder-guard.RightShoulderPosition;
            float reach=guard.ArmReach*.92f;
            float horizontalReach=Mathf.Sqrt(Mathf.Max(.01f,reach*reach-reachDelta.y*reachDelta.y));
            Vector3 horizontal=Vector3.ProjectOnPlane(reachDelta,Vector3.up);
            if(horizontal.magnitude>horizontalReach)
                PlaceGuard(guard.transform.position+horizontal.normalized*(horizontal.magnitude-horizontalReach),guard.transform.rotation);
            guard.SetGesture(GuardPresentation.Gesture.ShoulderTap,shoulder);
            yield return new WaitForSeconds(.45f);
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            yield return StepBackAfterTap();
            yield return FocusGuard(.8f);
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            dialogue=PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Bảo vệ","Guard"),(GameLocalization.Pair(
                "Cậu kia, cậu là ai? Giờ này đến đây có việc gì?",
                "You there. Who are you, and what brings you here at this hour?"),false));
            while(dialogue&&dialogue.IsPlaying)yield return null;
            yield return ChooseIdentity();
            if(!IsPlaying)yield break;
            if(_identityChoice!=0){yield return EjectFromCampus();yield break;}
            yield return GuardSays(("À, cậu là lao công ca đêm mới hả?","Oh, you're the new night janitor?"),("Đây đây, theo tôi.","Right. Come with me."));
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            Stage="Escort";
            escortTrail.Clear();escortTrailCursor=1;
            dialogue=PlayerDialogueUI.ShowConversation(GuardName,(GameLocalization.Pair("Sau này đi làm, cứ tới góc này.","When you come in for work, head over to this corner."),false));
            ResolveNotebookApproach();
            yield return EscortTo(notebookStandPoint,true);if(!IsPlaying)yield break;
            guard.SetWalking(0);movement.RestoreVelocity(Vector3.zero);
            Stage="Notebook";
            yield return EscortTo(notebookStandPoint,false);if(!IsPlaying)yield break;
            guard.SetWalking(0);
            Vector3 bookDirection=Vector3.ProjectOnPlane(notebook.FocusPoint-guard.transform.position,Vector3.up);
            if(bookDirection.sqrMagnitude>.01f)guard.transform.rotation=Quaternion.LookRotation(bookDirection);
            // Finish within notebook interaction range regardless of the chosen view direction.
            Vector3 fromBook=Vector3.ProjectOnPlane(player.transform.position-notebook.FocusPoint,Vector3.up);
            if(fromBook.magnitude>2.2f)
            {
                yield return WalkPlayer(notebook.FocusPoint+fromBook.normalized*2.2f);
                if(!IsPlaying)yield break;
            }
            guard.SetGesture(GuardPresentation.Gesture.Point,notebook.FocusPoint);
            yield return Focus(notebook.FocusPoint,.7f);
            dialogue=PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Bảo vệ","Guard"),(GameLocalization.Pair(
                "Cậu đọc công việc hằng ngày ở đây.","Your daily jobs are listed here."),false),
                (GameLocalization.Pair("Đọc xong rồi thì nói chuyện với tôi, tôi dẫn cậu đi tới chỗ thang máy.","Read it and sign in, then come talk to me. I'll show you the elevators."),false));
            while(dialogue&&dialogue.IsPlaying)yield return null;
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            yield return StepAsideFromNotebook();
            var run=Run;if(run!=null){run.campusArrivalSeen=true;run.campusArrivalDay=run.currentDay;run.guardOrientationStep=1;}
            Completed=true;Stage="AwaitNotebook";Release();sequence=null;
        }
        private IEnumerator StepBackAfterTap()
        {
            // The tap needs contact distance; conversation needs room for the camera.
            guard.SetWalking(walkSpeed);
            for(float elapsed=0f;elapsed<1f;elapsed+=Time.deltaTime)
            {
                Vector3 away=Vector3.ProjectOnPlane(guard.transform.position-player.transform.position,Vector3.up);
                if(away.magnitude>=1.65f)break;
                if(away.sqrMagnitude<.01f)away=player.transform.right;
                guardCapsule.Move(away.normalized*Mathf.Min(walkSpeed*Time.deltaTime,1.65f-away.magnitude)+Vector3.down*2f*Time.deltaTime);
                yield return null;
            }
            guard.SetWalking(0f);FacePlayer();
        }
        private IEnumerator WalkPlayer(Vector3 floorPoint)
        {
            keepGuardInFrame=false;
            float stalled=0;Vector3 previous=player.transform.position;
            var navigation=new GuardRoutePlanner(capsule,guard.transform);
            while(Vector3.ProjectOnPlane(floorPoint-player.transform.position,Vector3.up).magnitude>.16f)
            {
                navigation.Next(floorPoint,out var steeringPoint);
                Vector3 delta=Vector3.ProjectOnPlane(steeringPoint-player.transform.position,Vector3.up);
                if(delta.sqrMagnitude>.001f)
                    player.transform.rotation=Quaternion.Slerp(player.transform.rotation,Quaternion.LookRotation(delta),Time.deltaTime*5);
                MovePlayer(delta,Mathf.Min(walkSpeed,delta.magnitude/Mathf.Max(.001f,Time.deltaTime)));
                if(Stage=="Evicted")FollowEvictedPlayer();
                stalled=Vector3.Distance(previous,player.transform.position)<.001f?stalled+Time.deltaTime:0;previous=player.transform.position;
                if(stalled>3){Debug.LogError("Arrival route is blocked; controls returned to the player.",this);Abort();yield break;}
                yield return null;
            }
            movement.RestoreVelocity(Vector3.zero);
        }
        private IEnumerator EscortTo(Vector3 floorPoint,bool followPlayer)=>EscortLeg(floorPoint,followPlayer,false);
        /// <param name="continueRoute">Another leg of the same route follows: keep walking through this point
        /// instead of stopping on it (stopping on every stair waypoint dropped the guard into Idle each step).</param>
        private IEnumerator EscortLeg(Vector3 floorPoint,bool followPlayer,bool continueRoute)
        {
            keepGuardInFrame=false;
            float stalled=0,elapsed=0;Vector3 previous=guard.transform.position;
            var navigation=new GuardRoutePlanner(guardCapsule,player.transform);
            // Pulling the player along by the hand is hurried (the Run clip); leading is a brisk walk.
            float cruise=draggingPlayer?walkSpeed:guardWalkSpeed;
            float timeout=Vector3.Distance(floorPoint,previous)/cruise*3+12;
            while(Vector3.ProjectOnPlane(floorPoint-guard.transform.position,Vector3.up).magnitude>.18f)
            {
                bool hasRoute=navigation.Next(floorPoint,out var steeringPoint);
                Vector3 direction=Vector3.ProjectOnPlane(steeringPoint-guard.transform.position,Vector3.up).normalized;
                float separation=Vector3.ProjectOnPlane(guard.transform.position-player.transform.position,Vector3.up).magnitude;
                if(followPlayer)
                {
                    // The view follows the guard himself, not the route heading (which left him at the edge of the frame).
                    look.SetScriptedLookTarget(guard.Head);
                    look.SetScriptedLookHeading(guard.transform.position-player.transform.position);
                }
                // A person leading someone eases off as they fall behind and waits once they are well back, rather than
                // stopping dead at an exact distance (which flickered walk/stop every frame on the stairs).
                float pace=!hasRoute?0f:cruise*(followPlayer?1f-Mathf.InverseLerp(3.3f,4.6f,separation):1f);
                // Slow into sharp turns instead of sliding sideways while the body comes round.
                float turn=direction.sqrMagnitude>.001f?Vector3.Angle(guard.transform.forward,direction):0f;
                pace*=Mathf.Lerp(1f,.35f,Mathf.InverseLerp(30f,100f,turn));
                if(!continueRoute)pace=Mathf.Min(pace,Mathf.Sqrt(2f*GuardDeceleration*Vector3.ProjectOnPlane(floorPoint-guard.transform.position,Vector3.up).magnitude)+.5f);
                escortPace=Mathf.MoveTowards(escortPace,pace,(pace>escortPace?GuardAcceleration:GuardDeceleration)*Time.deltaTime);
                float speed=escortPace;
                if(direction.sqrMagnitude>.001f)guard.transform.rotation=Quaternion.RotateTowards(guard.transform.rotation,
                    Quaternion.Slerp(guard.transform.rotation,Quaternion.LookRotation(direction),Time.deltaTime*8),360f*Time.deltaTime);
                Vector3 step=Vector3.ClampMagnitude(direction*speed*Time.deltaTime,Vector3.ProjectOnPlane(steeringPoint-guard.transform.position,Vector3.up).magnitude);
                guardCapsule.Move(step+Vector3.down*2*Time.deltaTime);
                guard.SetWalking(Vector3.ProjectOnPlane(guard.transform.position-previous,Vector3.up).magnitude/Mathf.Max(.001f,Time.deltaTime),allowRun:draggingPlayer);
                Vector3 trailTarget=FollowEscortTrail(draggingPlayer?1.25f:2.2f);
                Vector3 follow=(followPlayer?trailTarget:guard.transform.position-direction*1.65f)-player.transform.position;
                float gap=Vector3.ProjectOnPlane(follow,Vector3.up).magnitude;
                if(followPlayer&&gap>.12f)
                {
                    // Keep pace with the guard and close any gap gently (no stop-go behind him).
                    MovePlayer(follow,Mathf.Min(walkSpeed*1.08f,speed+gap*1.5f));
                }
                else movement.ProcessMovement(Vector2.zero,false,false);
                Vector3 view=Vector3.ProjectOnPlane(guard.transform.position-player.transform.position,Vector3.up);
                if(view.sqrMagnitude>.01f)player.transform.rotation=Quaternion.Slerp(player.transform.rotation,Quaternion.LookRotation(view),Time.deltaTime*4);
                stalled=Vector3.Distance(previous,guard.transform.position)<.001f&&(speed>.05f||!hasRoute)?stalled+Time.deltaTime:0;previous=guard.transform.position;
                if(stalled>15){Debug.LogWarning("Guard could not find a clear route; controls returned to the player.",this);Abort();yield break;}
                elapsed+=speed>.05f?Time.deltaTime:0f;if(elapsed>timeout){Debug.LogError("Guard escort timed out; controls returned to the player.",this);Abort();yield break;}
                yield return null;
            }
            if(!continueRoute)StopArrivalMotion();
        }
        private void MovePlayer(Vector3 direction,float speed)
        {
            Vector3 local=player.transform.InverseTransformDirection(Vector3.ProjectOnPlane(direction,Vector3.up).normalized);
            movement.ProcessMovement(new Vector2(local.x,local.z)*Mathf.Clamp01(speed/4f),false,false);
        }
        private void StopArrivalMotion()
        {
            movement?.RestoreVelocity(Vector3.zero);
            player.GetComponent<NightShiftJanitor.Core.Animation.PlayerAnimationPresenter>()?.StopLocomotion();
            guard.SetWalking(0f);escortPace=0f;
        }
        private IEnumerator Focus(Vector3 point,float seconds)
        {
            StopArrivalMotion();
            keepGuardInFrame=false;
            look.CancelFocus();Vector3 direction=point-look.PlayerCamera.position;
            Quaternion from=player.transform.rotation,to=Quaternion.LookRotation(Vector3.ProjectOnPlane(direction,Vector3.up));
            float pitch=look.CameraPitch,targetPitch=-Mathf.Asin(Mathf.Clamp(direction.normalized.y,-1,1))*Mathf.Rad2Deg;
            float elapsed=0;
            while(elapsed<seconds)
            {
                elapsed+=Time.deltaTime;float t=Mathf.SmoothStep(0,1,Mathf.Clamp01(elapsed/seconds));
                player.transform.rotation=Quaternion.Slerp(from,to,t);look.RestoreCameraPitch(Mathf.Lerp(pitch,targetPitch,t));yield return null;
            }
            player.transform.rotation=to;look.RestoreCameraPitch(targetPitch);
        }
        private IEnumerator FocusGuard(float seconds)
        {
            yield return Focus(guard.FacePosition,seconds);
            keepGuardInFrame=true;
        }
        private void LateUpdate()
        {
            UpdateDragGrip();
            if(!keepGuardInFrame||!IsPlaying||!guard||!look||Time.timeScale<=0f)return;
            Transform camera=look.PlayerCamera;
            // Body rotation moves the animated eye socket. Resolve that offset before
            // aiming from the actual eye position, after animation and head look.
            look.RestoreCameraPitch(look.CameraPitch);
            for(int i=0;i<4;i++)
            {
                Vector3 horizontal=Vector3.ProjectOnPlane(guard.FacePosition-camera.position,Vector3.up);
                if(horizontal.sqrMagnitude>.0001f)player.transform.rotation=Quaternion.LookRotation(horizontal);
            }
            Vector3 direction=guard.FacePosition-camera.position;
            if(direction.sqrMagnitude<.0001f)return;
            look.RestoreCameraPitch(-Mathf.Atan2(direction.y,Vector3.ProjectOnPlane(direction,Vector3.up).magnitude)*Mathf.Rad2Deg);
            camera.rotation=Quaternion.LookRotation(direction,Vector3.up);
        }
        private void PlaceGuard(Vector3 position,Quaternion rotation,bool usePointFloor=false)
        {
            bool enabledBefore=guardCapsule.enabled;guardCapsule.enabled=false;
            float floor=usePointFloor?position.y:player.transform.position.y+capsule.center.y-capsule.height*.5f;
            position.y=floor-guardCapsule.center.y*guard.transform.lossyScale.y+guardCapsule.height*guard.transform.lossyScale.y*.5f+.02f;
            guard.transform.SetPositionAndRotation(position,rotation);guardCapsule.enabled=enabledBefore;
        }
        public void Abort()
        {_consumeEscapeUntilReleased=false;_skipHeldSeconds=0f;if(sequence!=null)StopCoroutine(sequence);sequence=null;ReleaseBoardingDoor();dialogue?.Clear();if(look)look.CancelFocus();Stage="Cancelled";Release();}
        private void Release()
        {draggingPlayer=false;keepGuardInFrame=false;HideSkipHint();dialogueHud?.Dispose();dialogueHud=null;if(guard){guard.SetWalking(0);guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);guard.SetGrabPartner(null,null,null,null);}if(changedStepOffsets){if(capsule)capsule.stepOffset=originalPlayerStep;if(guardCapsule)guardCapsule.stepOffset=originalGuardStep;changedStepOffsets=false;}if(player){player.UnlockScriptedControls(this);if(look)look.SetScriptedFreeLook(false);}shift?.SetCinematicPaused(this,false);movement?.RestoreVelocity(Vector3.zero);}
        private void OnDisable(){_consumeEscapeUntilReleased=false;StopIntro();if(IsPlaying)Abort();ReleaseBoardingDoor();UnsubscribeOrientation();}
    }
}
