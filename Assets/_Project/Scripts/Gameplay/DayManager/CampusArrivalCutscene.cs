using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public sealed class CampusArrivalCutscene : MonoBehaviour
    {
        [SerializeField] private PlayerController player;
        [SerializeField] private GuardPresentation guard;
        [SerializeField] private ShiftNotebook notebook;
        [SerializeField] private Vector3[] entrancePath, escortPath;
        [SerializeField] private Vector3 notebookStandPoint;
        [SerializeField, Min(.2f)] private float walkSpeed=2.4f;
        private Coroutine sequence;
        private PlayerLook look;
        private PlayerMovement movement;
        private CharacterController capsule,guardCapsule;
        private PlayerDialogueUI dialogue;
        private System.IDisposable dialogueHud;
        public bool IsPlaying => sequence!=null;
        public bool Completed { get; private set; }
        public string Stage { get; private set; }
        public Vector3[] EntrancePath=>entrancePath;
        public Vector3[] EscortPath=>escortPath;
        public bool CanBegin => player&&guard&&notebook&&entrancePath!=null&&entrancePath.Length>=2&&escortPath!=null&&escortPath.Length>=2;

        public bool TryBegin()
        {
            var data=PlayerDataManager.Instance?.Data;
            if(IsPlaying||!CanBegin||!ShouldPlay(data))return false;
            Begin();return true;
        }
        public static bool ShouldPlay(PlayerSaveData data) => data?.run!=null&&data.run.currentDay==1&&
            !data.run.campusArrivalSeen&&data.gameplay?.hasResumeState!=true;
        public void Begin()
        {
            if(IsPlaying||!CanBegin)return;
            look=player.GetComponent<PlayerLook>();movement=player.GetComponent<PlayerMovement>();
            capsule=player.GetComponent<CharacterController>();guardCapsule=guard.GetComponent<CharacterController>();
            Completed=false;player.LockScriptedControls(this,true);dialogueHud=PlayerDialogueUI.BeginInteraction();sequence=StartCoroutine(Play());
        }
        private IEnumerator Play()
        {
            Stage="EnterGate";
            float bottom=capsule.center.y-capsule.height*.5f;
            capsule.enabled=false;player.transform.position=entrancePath[0]-Vector3.up*bottom;capsule.enabled=true;
            Vector3 forward=Vector3.ProjectOnPlane(entrancePath[1]-entrancePath[0],Vector3.up).normalized;
            player.transform.rotation=Quaternion.LookRotation(forward);look.RestoreCameraPitch(0);
            LightingModeController.NotifyTeleported(player.transform);
            for(int i=1;i<entrancePath.Length;i++){yield return WalkPlayer(entrancePath[i]);if(!IsPlaying)yield break;}
            Stage="LookAround";
            Vector3 eye=look.PlayerCamera.position,front=player.transform.forward;
            dialogue=PlayerDialogueUI.ShowThought(GameLocalization.Pair("Cuối cùng cũng đến nơi.","Finally. Made it."));
            yield return Focus(eye+front*9-player.transform.right*6,.8f);
            yield return Focus(eye+front*9+player.transform.right*6,1.2f);
            yield return Focus(eye+front*10,.7f);
            // The guard approaches from outside the player's view, then reaches the shoulder.
            PlaceGuard(player.transform.position+player.transform.right*1.05f-player.transform.forward*.35f,
                Quaternion.LookRotation(-player.transform.right));
            while(dialogue&&dialogue.IsPlaying)yield return null;
            yield return new WaitForSeconds(1f);
            Stage="ShoulderTap";
            Vector3 shoulder=look.PlayerCamera.position+player.transform.right*.35f-Vector3.up*.35f;
            guard.SetGesture(GuardPresentation.Gesture.ShoulderTap,shoulder);
            yield return new WaitForSeconds(.45f);
            yield return Focus(guard.FacePosition,.8f);
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            dialogue=PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Bảo vệ","Guard"),(GameLocalization.Pair(
                "Ơ, mày là ai mà đi vào đây? Mặt mày như này chắc không phải sinh viên rồi.",
                "Hey, who are you? What are you doing here? You don't look like a student."),false));
            while(dialogue&&dialogue.IsPlaying)yield return null;
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            Stage="Escort";
            for(int i=0;i<escortPath.Length;i++){yield return EscortTo(escortPath[i],i>0);if(!IsPlaying)yield break;}
            guard.SetWalking(0);movement.RestoreVelocity(Vector3.zero);
            Stage="Notebook";
            yield return EscortTo(notebookStandPoint,false);if(!IsPlaying)yield break;
            guard.SetWalking(0);
            Vector3 bookDirection=Vector3.ProjectOnPlane(notebook.transform.position-guard.transform.position,Vector3.up);
            if(bookDirection.sqrMagnitude>.01f)guard.transform.rotation=Quaternion.LookRotation(bookDirection);
            guard.SetGesture(GuardPresentation.Gesture.Point,notebook.transform.position);
            yield return Focus(notebook.transform.position,.7f);
            dialogue=PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Bảo vệ","Guard"),(GameLocalization.Pair(
                "Đây này, mày coi công việc mỗi ngày ở đây. Đọc cho kỹ rồi làm đủ, không là trừ lương đấy.",
                "Here. Your daily jobs are in this logbook. Read it carefully and finish everything, or it'll come out of your pay."),false));
            while(dialogue&&dialogue.IsPlaying)yield return null;
            guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            var run=PlayerDataManager.Instance?.Data?.run;if(run!=null)run.campusArrivalSeen=true;
            Completed=true;Stage="Complete";Release();sequence=null;
        }
        private IEnumerator WalkPlayer(Vector3 floorPoint)
        {
            float stalled=0;Vector3 previous=player.transform.position;
            while(Vector3.ProjectOnPlane(floorPoint-player.transform.position,Vector3.up).magnitude>.16f)
            {
                Vector3 delta=Vector3.ProjectOnPlane(floorPoint-player.transform.position,Vector3.up);
                player.transform.rotation=Quaternion.Slerp(player.transform.rotation,Quaternion.LookRotation(delta),Time.deltaTime*5);
                MovePlayer(delta,Mathf.Min(walkSpeed,delta.magnitude/Mathf.Max(.001f,Time.deltaTime)));
                stalled=Vector3.Distance(previous,player.transform.position)<.001f?stalled+Time.deltaTime:0;previous=player.transform.position;
                if(stalled>3){Debug.LogError("Arrival route is blocked; controls returned to the player.",this);Abort();yield break;}
                yield return null;
            }
            movement.RestoreVelocity(Vector3.zero);
        }
        private IEnumerator EscortTo(Vector3 floorPoint,bool followPlayer)
        {
            float stalled=0,elapsed=0;Vector3 previous=guard.transform.position;
            float timeout=Vector3.Distance(floorPoint,previous)/walkSpeed*3+12;
            while(Vector3.ProjectOnPlane(floorPoint-guard.transform.position,Vector3.up).magnitude>.18f)
            {
                Vector3 direction=Vector3.ProjectOnPlane(floorPoint-guard.transform.position,Vector3.up).normalized;
                float separation=Vector3.ProjectOnPlane(guard.transform.position-player.transform.position,Vector3.up).magnitude;
                float speed=followPlayer&&separation>3?0:walkSpeed;
                guard.transform.rotation=Quaternion.Slerp(guard.transform.rotation,Quaternion.LookRotation(direction),Time.deltaTime*5);
                Vector3 step=Vector3.ClampMagnitude(direction*speed*Time.deltaTime,Vector3.ProjectOnPlane(floorPoint-guard.transform.position,Vector3.up).magnitude);
                guardCapsule.Move(step+Vector3.down*2*Time.deltaTime);guard.SetWalking(speed);
                Vector3 follow=guard.transform.position-direction*1.65f-player.transform.position;
                if(followPlayer&&Vector3.ProjectOnPlane(follow,Vector3.up).magnitude>.12f)MovePlayer(follow,walkSpeed*1.08f);
                else movement.ProcessMovement(Vector2.zero,false,false);
                Vector3 view=Vector3.ProjectOnPlane(guard.transform.position-player.transform.position,Vector3.up);
                if(view.sqrMagnitude>.01f)player.transform.rotation=Quaternion.Slerp(player.transform.rotation,Quaternion.LookRotation(view),Time.deltaTime*4);
                stalled=Vector3.Distance(previous,guard.transform.position)<.001f&&speed>0?stalled+Time.deltaTime:0;previous=guard.transform.position;
                if(stalled>3){Debug.LogError("Guard escort route is blocked; controls returned to the player.",this);Abort();yield break;}
                elapsed+=Time.deltaTime;if(elapsed>timeout){Debug.LogError("Guard escort timed out; controls returned to the player.",this);Abort();yield break;}
                yield return null;
            }
        }
        private void MovePlayer(Vector3 direction,float speed)
        {
            Vector3 local=player.transform.InverseTransformDirection(Vector3.ProjectOnPlane(direction,Vector3.up).normalized);
            movement.ProcessMovement(new Vector2(local.x,local.z)*Mathf.Clamp01(speed/4f),false,false);
        }
        private IEnumerator Focus(Vector3 point,float seconds)
        {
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
        private void PlaceGuard(Vector3 position,Quaternion rotation)
        {
            bool enabledBefore=guardCapsule.enabled;guardCapsule.enabled=false;
            float floor=player.transform.position.y+capsule.center.y-capsule.height*.5f;
            position.y=floor-guardCapsule.center.y*guard.transform.lossyScale.y+guardCapsule.height*guard.transform.lossyScale.y*.5f+.02f;
            guard.transform.SetPositionAndRotation(position,rotation);guardCapsule.enabled=enabledBefore;
        }
        public void Abort()
        {if(sequence!=null)StopCoroutine(sequence);sequence=null;dialogue?.Clear();look?.CancelFocus();Stage="Cancelled";Release();}
        private void Release()
        {dialogueHud?.Dispose();dialogueHud=null;if(guard){guard.SetWalking(0);guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);}if(player)player.UnlockScriptedControls(this);movement?.RestoreVelocity(Vector3.zero);}
        private void OnDisable(){if(IsPlaying)Abort();}
    }
}
