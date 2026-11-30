using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Day-one classroom introduction: the player first looks around the dark room, then hears
    /// something behind them at the light switch, turns to see Smilly and hurries back to the switch.
    /// </summary>
    public sealed partial class SmillyFirstEntryEncounter
    {
        private const float LookAroundYaw = 55f;
        private const float LookAroundDistance = 6f;
        private const float LookAroundDrop = 0.35f;
        private const float RevealNoticeDelay = 0.55f;
        private const float RevealTurnSeconds = 0.9f;
        private const float RevealStareSeconds = 1.1f;
        private const float RevealTurnBackSeconds = 0.35f;
        private const float RevealLineSeconds = 2.2f;
        private const float RevealSwitchHoldSeconds = 1f;

        private Coroutine _introRoutine;
        private bool _arrivalPlayed;
        private bool _switchTargetForced;
        private bool _revealAwaitingSwitch;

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
            // Nothing to react to when the room is already lit; the switch reveal handles the rest.
            if (classroomSwitch.LightsOn) return;
            _introRoutine = StartCoroutine(PlayDarkArrival());
        }

        private IEnumerator PlayDarkArrival()
        {
            _introductionControlsActive = true;
            classroomPlayer.LockScriptedControls(this, blockInteraction: true);

            Transform view = classroomCamera != null ? classroomCamera.transform : _playerLook.PlayerCamera;
            Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.ProjectOnPlane(classroomPlayer.transform.forward, Vector3.up);
            forward.Normalize();

            yield return new WaitForSeconds(0.25f);
            yield return LookAlong(view, Quaternion.Euler(0f, -LookAroundYaw, 0f) * forward, 0.85f);
            yield return new WaitForSeconds(0.35f);
            yield return LookAlong(view, Quaternion.Euler(0f, LookAroundYaw, 0f) * forward, 1.2f);
            yield return new WaitForSeconds(0.35f);
            yield return LookAlong(view, forward, 0.7f);

            // Controls come back from the dialogue's own completion so they are free the moment it ends.
            Vector3 lookPoint = LookPoint(view, forward);
            _dialogue = PlayerDialogueUI.ShowWithCameraTargets(lookPoint, SwitchFocusPoint, null, null,
                FinishIntroductionStep,
                GameLocalization.Pair("Sao tối vậy ta...", "Why is it so dark in here..."),
                GameLocalization.Pair("Phải bật công tắc đèn lên mới được.", "I need to flip the light switch."));
        }

        private IEnumerator PlaySmillyReveal()
        {
            _introductionControlsActive = true;
            classroomPlayer?.LockScriptedControls(this, blockInteraction: true);
            _playerItems?.SetCinematicFlashlightSuppressed(true);

            _dialogue = PlayerDialogueUI.ShowForSeconds(RevealNoticeDelay + RevealTurnSeconds + RevealStareSeconds,
                GameLocalization.Pair("Tiếng gì vậy?", "What was that noise?"));
            yield return new WaitForSeconds(RevealNoticeDelay);
            yield return Focus(SmillyFacePosition, RevealTurnSeconds);
            yield return new WaitForSeconds(RevealStareSeconds);

            _dialogue = PlayerDialogueUI.ShowForSeconds(RevealLineSeconds,
                GameLocalization.Pair("Mình phải mở đèn nhanh mới được!", "I have to turn the lights on, quick!"));
            ForceSwitchTarget();
            yield return Focus(SwitchFocusPoint, RevealTurnBackSeconds);
            FinishSwitchFocus();

            // Facing the switch: the player may look and press it, but stays put until the line ends.
            // Turning the lights on (OnLightsChanged) hands the controls back straight away.
            _revealAwaitingSwitch = true;
            float hold = RevealSwitchHoldSeconds;
            while (hold > 0f || (_dialogue != null && _dialogue.IsPlaying))
            {
                hold -= Time.deltaTime;
                yield return null;
            }
            FinishIntroductionStep();
        }

        private void FinishRevealOnLightsOn()
        {
            if (_revealAwaitingSwitch) FinishIntroductionStep();
        }

        private Vector3 SwitchFocusPoint
        {
            get
            {
                Collider switchCollider = classroomSwitch.GetComponent<Collider>();
                return switchCollider != null ? switchCollider.bounds.center : classroomSwitch.transform.position;
            }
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
