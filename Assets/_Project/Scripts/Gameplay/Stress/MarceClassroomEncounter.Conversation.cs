using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.AI;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed partial class MarceClassroomEncounter
    {
        private IDisposable _conversationHud;
        private EncounterCinematic _marceCinematic;
        private ClassroomHidingDoor _departureDoor;
        private bool _departureDoorAccess;
        private Transform _lookHead, _lookNeck;
        private Quaternion _lookHeadBase, _lookNeckBase, _lookHeadApplied, _lookNeckApplied;
        private bool _lookPoseApplied;
        private float _conversationLookWeight;

        private void RestoreConversationLookPose()
        {
            if (!_lookPoseApplied) return;
            if (_lookHead && Quaternion.Angle(_lookHead.localRotation, _lookHeadApplied) < .01f)
                _lookHead.localRotation = _lookHeadBase;
            if (_lookNeck && Quaternion.Angle(_lookNeck.localRotation, _lookNeckApplied) < .01f)
                _lookNeck.localRotation = _lookNeckBase;
            _lookPoseApplied = false;
        }

        private void UpdateConversationLook()
        {
            RestoreConversationLookPose();
            if (!_marce) { _lookHead = _lookNeck = null; _conversationLookWeight = 0; return; }
            if (!_lookHead || !_lookHead.IsChildOf(_marce.transform))
            {
                _lookHead = FindChild(_marce, "YMr Head");
                _lookNeck = FindChild(_marce, "YMr Neck");
            }
            var target = _controlledPlayer ? _controlledPlayer.GetComponent<PlayerLook>()?.PlayerCamera : null;
            bool talking = target && !IsDeparting;
            _conversationLookWeight = Mathf.MoveTowards(_conversationLookWeight, talking ? 1 : 0, Time.deltaTime * 4);
            if (!_lookHead || !_lookNeck || _conversationLookWeight <= 0) return;
            // Keep the final gaze while blending back to the animated pose after dialogue.
            if (talking)
            {
                Vector3 direction = _marce.transform.InverseTransformDirection(target.position - _lookHead.position);
                _conversationLookYaw = Mathf.Clamp(Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg, -55, 55);
                _conversationLookPitch = Mathf.Clamp(Mathf.Atan2(direction.y, new Vector2(direction.x, direction.z).magnitude) * Mathf.Rad2Deg, -15, 45);
            }
            _lookHeadBase = _lookHead.localRotation;
            _lookNeckBase = _lookNeck.localRotation;
            float yaw = _conversationLookYaw * _conversationLookWeight, pitch = _conversationLookPitch * _conversationLookWeight;
            _lookNeck.rotation = Quaternion.AngleAxis(yaw * .35f, Vector3.up) *
                Quaternion.AngleAxis(-pitch * .35f, _marce.transform.right) * _lookNeck.rotation;
            _lookHead.rotation = Quaternion.AngleAxis(yaw * .65f, Vector3.up) *
                Quaternion.AngleAxis(-pitch * .65f, _marce.transform.right) * _lookHead.rotation;
            _lookHeadApplied = _lookHead.localRotation;
            _lookNeckApplied = _lookNeck.localRotation;
            _lookPoseApplied = true;
        }
        private float _conversationLookYaw, _conversationLookPitch;
        public bool IsDeparting {get;private set;}
        public bool BlocksSave=>_conversation!=null||IsDeparting;
        private void BeginMarceConversation(PlayerController player)
        {
            if(_controlledPlayer!=null&&_controlledPlayer!=player)ReleasePlayer();
            shift?.TryBeginEncounter(this);
            _marceCinematic ??= new EncounterCinematic(this, shift);
            _controlledPlayer=player;_controlledPlayer?.LockScriptedControls(this,true);
            if(spawnAudio&&searchCallSfx&&spawnAudio.clip==searchCallSfx)spawnAudio.Stop();
            _conversationHud??=PlayerDialogueUI.BeginInteraction();
        }
        private IEnumerator InvitationDialogue(InventorySystem inventory,bool theft)
        {
            if(inventory==null){_conversation=null;yield break;}
            BeginMarceConversation(inventory.GetComponent<PlayerController>());
            if(_marce)FaceMarce(1);
            _dialogue=PlayerDialogueUI.ShowConversation((GameLocalization.Pair("Marce: Chú có muốn chơi với cháu không?","Marce: Would you like to play with me?"),false));
            while(_dialogue&&_dialogue.IsPlaying){FaceMarce(Time.deltaTime);yield return null;}
            int choice=-2;
            _dialogue=PlayerDialogueUI.ShowChoices(index=>choice=index,
                PlayerDialogueUI.Bilingual("Chơi với con bé một chút vậy","I'll play with her for a little while."),
                PlayerDialogueUI.Bilingual("Không rảnh","I'm busy."));
            while(choice==-2)yield return null;
            if(choice<0){ReleasePlayer();_conversation=null;yield break;}
            bool accept=choice==0;
            _dialogue=PlayerDialogueUI.ShowConversation((accept
                ?GameLocalization.Pair("Thôi được rồi, nhưng chỉ một chút thôi, chú còn phải làm việc.","All right, but only for a little while. I still have work to do.")
                :GameLocalization.Pair("Biến đi chỗ khác để người ta còn làm việc.","Go somewhere else. I've got work to do."),true));
            while(_dialogue&&_dialogue.IsPlaying)yield return null;
            if(accept)
            {
                if(theft)AcceptTheftInvitation();
                PlayWithMarce(inventory,!theft);
            }
            else
            {
                RecordRejection(false);
                if(theft)_theftPlayed=true;
                yield return WalkMarceOut();
                if(!theft)ScheduleNextVisit();
                ReleasePlayer();_dialogue=null;_conversation=null;
            }
        }
        private void FaceMarce(float seconds)
        {
            if(!_controlledPlayer||!_marce||seconds<=0)return;
            var look=_controlledPlayer.GetComponent<PlayerLook>();if(!look||!look.PlayerCamera)return;
            var head=FindChild(_marce,"Ymr-Head");
            Vector3 point=head&&head.TryGetComponent(out Renderer face)?face.bounds.center:_marce.transform.position+Vector3.up*(modelScale*1.15f);
            Vector3 direction=point-look.PlayerCamera.position,flat=Vector3.ProjectOnPlane(direction,Vector3.up);
            if(flat.sqrMagnitude<.001f)return;
            float t=1-Mathf.Exp(-7*seconds);
            _controlledPlayer.transform.rotation=Quaternion.Slerp(_controlledPlayer.transform.rotation,Quaternion.LookRotation(flat),t);
            float pitch=-Mathf.Asin(Mathf.Clamp(direction.normalized.y,-1,1))*Mathf.Rad2Deg;
            look.RestoreCameraPitch(Mathf.Lerp(look.CameraPitch,pitch,t));
        }
        private IEnumerator WalkMarceOut()
        {
            if(!_marce)yield break;
            IsDeparting=true;shift?.SetCinematicPaused(this,true);
            _controlledPlayer?.LockScriptedControls(this,true);
            bool finished=false;
            try
            {
            if(_marce.TryGetComponent(out Collider hitbox))hitbox.enabled=false;
            if(!TryBuildExit(out var points,out var door))
            {
                Debug.LogWarning("[Marce] No safe exit path; fading this visit without moving through geometry.",this);
                NightShiftJanitor.Utilities.ModelFadeOut.Hide(_marce,.6f);yield return _marceCinematic.Wait(.65f);
            }
            else
            {
                bool access=door&&door.MarceAccess;
                _departureDoor=door;_departureDoorAccess=access;
                if(door)door.MarceAccess=true;
                var walk=_marce.AddComponent<MarceExitWalk>();walk.Initialize();
                float floorOffset=_marce.transform.position.y-_marcePosition.y;
                for(int pointIndex=0;pointIndex<points.Length;pointIndex++)
                {
                    var corner=points[pointIndex];
                    Vector3 target=corner+Vector3.up*floorOffset;
                    while(_marce&&Vector3.Distance(_marce.transform.position,target)>.035f)
                    {
                        if(Time.deltaTime<=0){yield return null;continue;}
                        Vector3 before=_marce.transform.position;
                        _marce.transform.position=Vector3.MoveTowards(before,target,1.9f*(_marceCinematic?.DeltaTime ?? Time.deltaTime));
                        Vector3 direction=Vector3.ProjectOnPlane(target-before,Vector3.up);
                        if(direction.sqrMagnitude>.001f)_marce.transform.rotation=Quaternion.RotateTowards(_marce.transform.rotation,Quaternion.LookRotation(direction),Time.deltaTime*240);
                        walk.Travelled(Vector3.Distance(before,_marce.transform.position));FaceMarce(Time.deltaTime);yield return null;
                    }
                    // The final three points are the inside approach, threshold and outside.
                    // Reach the approach before opening a closed door.
                    if(door&&pointIndex==points.Length-3)
                    {
                        while(door.IsOpening){FaceMarce(Time.deltaTime);yield return null;}
                        if(!door.IsOpen)yield return door.SwingBoth(true,.65f);
                    }
                }
                if(door)door.MarceAccess=access;
                _departureDoor=null;
                if(_marce)NightShiftJanitor.Utilities.ModelFadeOut.Hide(_marce,.6f);
                float fade=.65f;while(fade>0){FaceMarce(Time.deltaTime);fade-=(_marceCinematic?.DeltaTime ?? Time.deltaTime);yield return null;}
            }
            RemoveMarce();finished=true;
            }
            finally
            {
                ReleasePlayer();
                if(!finished)_conversation=null;
            }
        }
        private bool TryBuildExit(out Vector3[] corners,out ClassroomHidingDoor exit)
        {
            corners=null;exit=null;if(!_marce)return false;
            Vector3 floor=_marcePosition;
            if(!NavMesh.SamplePosition(floor,out var start,1.5f,NavMesh.AllAreas))return false;
            float best=float.PositiveInfinity;var path=new NavMeshPath();
            foreach(var door in FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None))
            {
                if(!door.IsPrimaryLeaf||!door.HasPairedLeaf||door.IsBlockedInside||!door.BelongsToRoomAt(floor)||Mathf.Abs(door.ThresholdCenter.y-floor.y)>5)continue;
                Vector3 inside=door.TransitCenter+door.Inward*1.4f;inside.y=floor.y;
                if(!NavMesh.SamplePosition(inside,out var entry,1.3f,NavMesh.AllAreas)||
                    !NavMesh.CalculatePath(start.position,entry.position,NavMesh.AllAreas,path)||path.status!=NavMeshPathStatus.PathComplete)continue;
                var list=new List<Vector3>(path.corners);list.Add(inside);
                Vector3 threshold=door.TransitCenter;threshold.y=floor.y;list.Add(threshold);
                Vector3 outside=threshold-door.Inward*Mathf.Max(2.5f,door.OutsideTransitClearance(.3f)+.7f);
                if(NavMesh.SamplePosition(outside,out var end,1.2f,NavMesh.AllAreas))outside=end.position;
                else continue;
                list.Add(outside);float length=0;for(int i=1;i<list.Count;i++)length+=Vector3.Distance(list[i-1],list[i]);
                if(length>=best)continue;best=length;corners=list.ToArray();exit=door;
            }
            if(corners!=null)return true;
            // Hallway visits are already outside a classroom: leave along a clear navmesh path.
            if(!IsInsideClassroom(floor))
                for(int i=0;i<12;i++)
                {
                    Vector3 target=floor+Quaternion.Euler(0,i*30,0)*Vector3.forward*7;
                    if(NavMesh.SamplePosition(target,out var end,2,NavMesh.AllAreas)&&NavMesh.CalculatePath(start.position,end.position,NavMesh.AllAreas,path)&&path.status==NavMeshPathStatus.PathComplete&&Vector3.Distance(end.position,floor)>4)
                    {corners=path.corners;return true;}
                }
            return false;
        }
    }
}
