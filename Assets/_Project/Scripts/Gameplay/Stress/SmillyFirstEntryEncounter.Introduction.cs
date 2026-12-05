using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Day-one room tutorial: notice the darkness, then face the light switch.
    /// </summary>
    public sealed partial class SmillyFirstEntryEncounter
    {
        private const float LookAroundDistance = 6f;
        private const float LookAroundDrop = 0.35f;

        private Coroutine _introRoutine;
        private bool _arrivalPlayed;
        private bool _arrivalRevealReady;
        private bool _switchTargetForced;
        private bool _revealAwaitingSwitch;
        private ClassroomHidingDoor _entryDoor;

        private void OnClassroomDoorOpened(ClassroomHidingDoor door)
        {
            if(!door||_classroom==null||classroomPlayer==null||!IsIntroductionPending)return;
            if(!_classroom.bounds.Contains(door.Center+door.Inward*.6f)||
                Vector3.ProjectOnPlane(classroomPlayer.transform.position-door.Center,Vector3.up).sqrMagnitude>16f)return;
            _entryDoor=door;TryPlayDarkArrival();
        }

        /// <summary>True while the day-one introduction still owns the dark classroom's first visit.</summary>
        internal bool IsIntroductionPending => isActiveAndEnabled && !_hasEntered && classroomSwitch != null &&
            smilly != null && classroomPlayer != null && IntroductionAllowedForRun();

        private bool IntroductionAllowedForRun()
        {
            if (!Application.isPlaying) return true;
            RunSaveData run = PlayerDataManager.Instance?.Data?.run;
            return run?.smillyClassroomIntroductionSeen != true &&
                (run?.currentDay ?? bootstrapper?.CurrentDay ?? 1) == 1;
        }

        private bool CanStartIntroductionStep() =>
            IsIntroductionPending && _introRoutine == null && !IsMarceMeetingActive &&
            !classroomSwitch.IsPowerInterrupted && GameplayRunning && Time.timeScale > 0f &&
            !classroomPlayer.HasScriptedControls && (_playerLook != null || classroomCamera != null);

        private void TryPlayDarkArrival()
        {
            if (_arrivalPlayed || !CanStartIntroductionStep()) return;
            _arrivalPlayed = true;
            if (classroomSwitch.LightsOn) {CompleteDarkRoomTutorial();return;}
            _introRoutine = StartCoroutine(PlayDarkArrival());
        }

        private IEnumerator PlayDarkArrival()
        {
            _introductionControlsActive = true;
            classroomPlayer.LockScriptedControls(this, blockInteraction: true);

            while(_entryDoor&&_entryDoor.IsOpening)yield return null;
            yield return Focus(ArrivalLookPoint(1f), .85f);
            _dialogue = PlayerDialogueUI.ShowThought(GameLocalization.Pair("Sao tối thế nhỉ...", "Why is it so dark in here..."));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            yield return Focus(SwitchFocusPoint,.65f);
            _dialogue=PlayerDialogueUI.ShowThought(GameLocalization.Pair("Mình nên bật đèn lên.","I should turn the lights on."));
            while(_dialogue!=null&&_dialogue.IsPlaying)yield return null;
            var switchGuide = classroomSwitch.GetComponent<GuidanceTarget>();
            switchGuide?.ResetInteraction();
            switchGuide?.SetHighlighted(true, allowUnlitSwitch: true);
            CompleteDarkRoomTutorial();
            FinishIntroductionStep();
        }

        private void CompleteDarkRoomTutorial()
        {
            _hasEntered=true;_arrivalPlayed=true;_arrivalRevealReady=false;
            var run=Application.isPlaying?PlayerDataManager.Instance?.Data?.run:null;
            if(run!=null)run.smillyClassroomIntroductionSeen=true;
            Hide();
        }

        private void FinishRevealOnLightsOn()
        {
            if (_revealAwaitingSwitch) FinishIntroductionStep();
        }

        private Vector3 SwitchFocusPoint
        {
            get
            {
                Collider switchCollider = classroomSwitch.GetComponentInChildren<Collider>();
                return switchCollider != null ? switchCollider.bounds.center : classroomSwitch.transform.position;
            }
        }

        private Vector3 ArrivalLookPoint(float side)
        {
            Bounds room = _classroom.bounds;
            Vector3 forward = Vector3.ProjectOnPlane(classroomSwitch.transform.forward, Vector3.up).normalized;
            if (Vector3.Dot(forward, room.center - classroomSwitch.transform.position) < 0f) forward = -forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            float width = Mathf.Abs(right.x) * room.extents.x + Mathf.Abs(right.z) * room.extents.z;
            float depth = Mathf.Abs(forward.x) * room.extents.x + Mathf.Abs(forward.z) * room.extents.z;
            // First show the desks/interior, then the board wall beside the entry switch.
            // Two far corners would only pan a few degrees in this long classroom.
            Vector3 point = room.center + forward * (side < -0.5f ? depth * 0.2f : 0f);
            if (side > 0.5f)
            {
                Vector3 alongWall = Vector3.ProjectOnPlane(room.center - classroomSwitch.transform.position, forward);
                alongWall.y = 0f;
                if (alongWall.sqrMagnitude < 0.01f) alongWall = right;
                point = classroomSwitch.transform.position + alongWall.normalized * Mathf.Min(3f, width) + forward * 0.2f;
                point.x = Mathf.Clamp(point.x, room.min.x + 0.25f, room.max.x - 0.25f);
                point.z = Mathf.Clamp(point.z, room.min.z + 0.25f, room.max.z - 0.25f);
            }
            point.y = classroomCamera.transform.position.y - LookAroundDrop;
            return point;
        }

        private static Vector3 LookPoint(Transform view, Vector3 direction) =>
            view.position + direction * LookAroundDistance + Vector3.down * LookAroundDrop;

        private IEnumerator LookAlong(Transform view, Vector3 direction, float seconds) =>
            Focus(LookPoint(view, direction), seconds);

        private IEnumerator Focus(Vector3 point, float seconds)
        {
            if (_playerLook == null) yield break;
            _playerLook.FocusOn(point, seconds, interruptible: false);
            while (_playerLook.IsFocusing) yield return null;

            // The camera sits ahead of the body's pivot, so turning the body shifts it; for close
            // targets such as the switch, settle the aim with a short second pass.
            Transform view = _playerLook.PlayerCamera;
            if (view == null || Vector3.Dot(view.forward, (point - view.position).normalized) >= 0.995f) yield break;
            _playerLook.FocusOn(point, 0.12f, interruptible: false);
            while (_playerLook.IsFocusing) yield return null;
        }

        private void ForceSwitchTarget()
        {
            PlayerInteraction interaction = classroomPlayer != null
                ? classroomPlayer.GetComponent<PlayerInteraction>() : null;
            if (interaction == null) return;
            interaction.SetTemporaryTarget(classroomSwitch);
            _switchTargetForced = true;
        }

        private void FinishIntroductionStep()
        {
            if (_introRoutine != null)
            {
                StopCoroutine(_introRoutine);
                _introRoutine = null;
            }
            ReleaseIntroductionControls();
        }

        /// <summary>Stops whichever introduction step is running and hands the controls back.</summary>
        private void StopIntroduction(bool clearDialogue = true)
        {
            if (_introRoutine != null)
            {
                StopCoroutine(_introRoutine);
                _introRoutine = null;
            }
            if (clearDialogue && _introductionControlsActive) _dialogue?.Clear();
            ReleaseIntroductionControls();
        }
    }
}
