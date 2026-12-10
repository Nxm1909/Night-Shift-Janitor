using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.Save;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed partial class SmillyFirstEntryEncounter
    {
        private const int ScareStress = 25;
        private const float FlickerSeconds = 0.12f;
        private const float ScareFaceDistance = 1.65f;
        private const float MinimumScareSeconds = 0.45f;

        [Header("Classroom Light Scare")]
        [SerializeField] private PlayerController classroomPlayer;
        [SerializeField] private Camera classroomCamera;
        [SerializeField] private StressSystem classroomStress;
        [SerializeField] private StressEffectsController stressEffects;
        [SerializeField] private SleepyBlurController scareBlur;
        [SerializeField] private SmillyChaseEncounter hunt;
        [SerializeField] private Vector2 scareInterval = new(30f, 65f);
        [Tooltip("Most light scares per shift, by day (day 1 first; the last value holds for later days). " +
                 "Day 2 belongs to Marce, so Smilly only turns the lights off once there.")]
        [SerializeField] private int[] lightScaresPerDay = { 2, 1 };
        private int _lightScaresToday, _lightScareDay = -1;
        [SerializeField, Min(0.1f)] private float warningSeconds = 20f;
        [SerializeField, Min(0.1f)] private float stunSeconds = 3f;
        [SerializeField, Min(0.1f)] private float huntHideSeconds = 28f;
        [SerializeField, Range(1f, 1.5f)] private float scareFramingScale = 1.2f;
        [SerializeField] private AudioClip jumpscareSfx;
        [SerializeField] private AudioClip tinnitusSfx;
        [SerializeField, Range(0f, 1f)] private float tinnitusVolume = 0.3f;

        private BoxCollider _classroom;
        private CharacterController _playerBody;
        private PlayerLook _playerLook;
        private Transform _smillyHead;
        private PlayerItemUseController _playerItems;
        private Vector3 _smillyHome;
        private Quaternion _smillyHomeRotation;
        private Vector3 _smillyHomeScale;
        private Coroutine _lightScare;
        private EncounterCinematic _scareCinematic;
        private float _untilNextScare;
        private bool _warning;
        private bool _showingScare;
        private bool _stunned;
        private bool _huntScare;
        private bool _sweepScare;
        private bool _trackingSweepRoom;
        private Bounds _huntScareRoom;
        private Bounds? _huntRoom;
        private float _huntRoomTime;
        private bool _huntRoomScared;
        private LightSwitchInteract _cloudScareSwitch;
        private bool _cloudLightScare;

        public bool ShowLightWarning => _warning && GameplayRunning;
        public bool IsLightScareActive => _lightScare != null;

        private bool GameplayRunning => (shift == null || shift.CurrentPhase == ShiftPhase.IN_PROGRESS) &&
            (bootstrapper == null || bootstrapper.IsGameplayActive && !bootstrapper.IsGameplayPaused);

        private Vector3 SmillyFacePosition => _smillyHead != null ? _smillyHead.position : ResolveSmillyFocusPoint();

        private void CacheClassroom()
        {
            _classroom = GetComponent<BoxCollider>();
            if (classroomPlayer != null)
            {
                _playerBody = classroomPlayer.GetComponent<CharacterController>();
                _playerLook = classroomPlayer.GetComponent<PlayerLook>();
                _playerItems = classroomPlayer.GetComponent<PlayerItemUseController>();
            }
            if (smilly == null) return;
            _smillyHome = smilly.transform.localPosition;
            _smillyHomeRotation = smilly.transform.localRotation;
            _smillyHomeScale = smilly.transform.localScale;
            foreach (Transform bone in smilly.GetComponentsInChildren<Transform>(true))
                if (bone.name == "head") { _smillyHead = bone; break; }
        }

        /// <summary>The player stands in the classroom with its lights off: the building hum drops away.</summary>
        public bool PlayerInDarkClassroom => isActiveAndEnabled && classroomSwitch != null && !classroomSwitch.LightsOn &&
            PlayerInsideClassroom();

        private bool PlayerInsideClassroom()
        {
            if (classroomPlayer == null || _classroom == null) return false;
            Vector3 center = _playerBody != null ? _playerBody.bounds.center : classroomPlayer.transform.position;
            return new Bounds(_classroom.center, _classroom.size).Contains(transform.InverseTransformPoint(center));
        }

        private bool PlayerDefeated => stressEffects?.IsFaintSequenceStarted == true ||
            stressEffects?.IsGameOverVisible == true;

        private void Update()
        {
            if (classroomPlayer == null || classroomCamera == null || classroomSwitch == null || smilly == null) return;
            if (_lightScare != null && (PlayerDefeated ||
                (_huntScare || _sweepScare ? !PlayerInScareRoom() :
                    hunt?.IsActive == true || hunt?.IsLightSweepStage == true ||
                    (_cloudLightScare
                        ? (_cloudScareSwitch == null || _cloudScareSwitch.IsPowerInterrupted)
                        : classroomSwitch.IsPowerInterrupted)) ||
                (shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) ||
                (bootstrapper != null && !bootstrapper.IsGameplayActive)))
                CancelLightScare();

            if (!GameplayRunning || Time.deltaTime <= 0f) return;
            if (SnatcherPowerOutage.Active != null) return;
            if (IsMarceMeetingActive)
            {
                YieldToMarce();
                return;
            }
            UpdateDarkRoomScare();
            if (hunt?.IsActive == true) return;
            if (!_hasEntered && PlayerInsideClassroom()) TryEnterClassroom();
            if (!_hasEntered || _lightScare != null || classroomStress == null || PlayerDefeated ||
                hunt?.IsLightSweepStage == true) return;

            int day = bootstrapper != null ? bootstrapper.CurrentDay : 1;
            if (day != _lightScareDay) { _lightScareDay = day; _lightScaresToday = 0; }
            if (lightScaresPerDay != null && lightScaresPerDay.Length > 0 &&
                _lightScaresToday >= lightScaresPerDay[Mathf.Clamp(day - 1, 0, lightScaresPerDay.Length - 1)]) return;
            _untilNextScare -= Time.deltaTime;
            if (_untilNextScare <= 0f && classroomSwitch.LightsOn && PlayerInsideClassroom() &&
                !classroomPlayer.HasScriptedControls && (shift == null || shift.TryBeginEncounter(this)))
            {
                _lightScaresToday++;
                _lightScare = StartCoroutine(PlayLightScare());
            }
        }

        private void UpdateDarkRoomScare()
        {
            Bounds room = default;
            bool sweeping = hunt != null && hunt.TryGetDarkSweepRoom(out room);
            if (!sweeping && (hunt == null || !hunt.TryGetSmillyShelter(out room)))
            {
                ResetHuntRoom();
                return;
            }
            if (_huntRoom != room || _trackingSweepRoom != sweeping)
            {
                _huntRoom = room;
                _huntRoomTime = 0f;
                _huntRoomScared = false;
                _trackingSweepRoom = sweeping;
            }
            _huntRoomTime += Time.deltaTime;
            // This scare is a scripted phase of the current hunt, rather than a second hunt.
            bool partOfHunt = shift != null && shift.IsEncounterOwnedBy(hunt);
            if (_huntRoomScared || _huntRoomTime < huntHideSeconds || _lightScare != null ||
                classroomStress == null || PlayerDefeated || classroomPlayer.HasScriptedControls ||
                shift != null && !partOfHunt && !shift.CanStartEncounter(this) ||
                (!sweeping && !hunt.PrepareForSmillyScare())) return;
            if (shift != null && !partOfHunt && !shift.TryBeginEncounter(this)) return;

            _huntRoomScared = true;
            _huntScare = !sweeping;
            _sweepScare = sweeping;
            _huntScareRoom = room;
            _lightScare = StartCoroutine(PlayDarkRoomScare());
        }

        private void ResetHuntRoom()
        {
            _huntRoom = null;
            _huntRoomTime = 0f;
            _huntRoomScared = false;
        }

        private IEnumerator PlayDarkRoomScare()
        {
            yield return PlayCameraScare();
            FinishLightScare();
        }

        public bool SetCloudLightScareActive(bool active, out string reason)
        {
            reason = null;
            if (!active)
            {
                CancelLightScare();
                return true;
            }
            if (_lightScare != null) return true;
            if (!Application.isPlaying || !GameplayRunning || classroomPlayer == null || classroomStress == null || smilly == null)
            {
                reason = "Enter an active shift before starting this manual test.";
                return false;
            }
            if (PlayerDefeated) { reason = "Player is already defeated."; return false; }
            if (SnatcherPowerOutage.Active != null || hunt?.IsActive == true || IsMarceMeetingActive || classroomPlayer.HasScriptedControls)
            {
                reason = "Another encounter or cutscene is currently active.";
                return false;
            }
            LightSwitchInteract targetSwitch = FindNearestLightSwitch();
            if (targetSwitch == null)
            {
                reason = "No light switch found near the player.";
                return false;
            }
            if (shift != null && !shift.TryBeginEncounter(this))
            {
                reason = "Another encounter is currently active.";
                return false;
            }

            _cloudLightScare = true;
            _cloudScareSwitch = targetSwitch;
            _lightScare = StartCoroutine(PlayCloudLightScare(targetSwitch));
            return true;
        }

        private LightSwitchInteract FindNearestLightSwitch()
        {
            Vector3 playerPos = _playerBody != null ? _playerBody.bounds.center : classroomPlayer.transform.position;
            LightSwitchInteract bestOn = null, bestAny = null;
            float bestOnDist = 35f * 35f, bestAnyDist = 35f * 35f;
            foreach (var sw in FindObjectsByType<LightSwitchInteract>(FindObjectsSortMode.None))
            {
                if (sw == null || !sw.isActiveAndEnabled || sw.IsPowerInterrupted) continue;
                if (Mathf.Abs(sw.transform.position.y - playerPos.y) > 3f) continue;
                float d = (sw.transform.position - playerPos).sqrMagnitude;
                if (sw.LightsOn && d < bestOnDist) { bestOnDist = d; bestOn = sw; }
                if (d < bestAnyDist) { bestAnyDist = d; bestAny = sw; }
            }
            return bestOn != null ? bestOn : bestAny;
        }

        private IEnumerator PlayCloudLightScare(LightSwitchInteract targetSwitch)
        {
            if (!targetSwitch.LightsOn) targetSwitch.SetLights(true);
            for (int i = 0; i < 2; i++)
            {
                targetSwitch.SetSmillyBlackout(true);
                yield return new WaitForSeconds(FlickerSeconds);
                if (!targetSwitch.IsSmillyBlackout) { FinishLightScare(); yield break; }
                targetSwitch.SetSmillyBlackout(false);
                yield return new WaitForSeconds(FlickerSeconds);
                if (!targetSwitch.LightsOn) { FinishLightScare(); yield break; }
            }

            targetSwitch.SetSmillyBlackout(true);
            NightShiftJanitor.Audio.GameSfx.PlayAt(NightShiftJanitor.Audio.SfxId.LightsDie, targetSwitch.transform.position);
            FindAnyObjectByType<DayGuidance>()?.PreparePowerCheckOutline(targetSwitch);
            targetSwitch.GetComponent<GuidanceTarget>()?.SetHighlighted(true, allowUnlitSwitch: true);
            _warning = true;
            ShowLightScareThought();

            float remaining = warningSeconds;
            while (remaining > 0f && targetSwitch.IsSmillyBlackout)
            {
                if (GameplayRunning) remaining -= Time.deltaTime;
                yield return null;
            }
            _warning = false;
            targetSwitch.GetComponent<GuidanceTarget>()?.SetHighlighted(false);
            if (!targetSwitch.IsSmillyBlackout) _scareThought?.Clear();

            if (targetSwitch.IsSmillyBlackout && CanPlayCloudScare(targetSwitch)) yield return PlayCameraScare();
            FinishLightScare();
        }

        private IEnumerator PlayLightScare()
        {
            for (int i = 0; i < 2; i++)
            {
                classroomSwitch.SetSmillyBlackout(true);
                yield return new WaitForSeconds(FlickerSeconds);
                if (!classroomSwitch.IsSmillyBlackout || !PlayerInsideClassroom()) { FinishLightScare(); yield break; }
                classroomSwitch.SetSmillyBlackout(false);
                yield return new WaitForSeconds(FlickerSeconds);
                if (!classroomSwitch.LightsOn || !PlayerInsideClassroom()) { FinishLightScare(); yield break; }
            }

            classroomSwitch.SetSmillyBlackout(true);
            NightShiftJanitor.Audio.GameSfx.PlayAt(NightShiftJanitor.Audio.SfxId.LightsDie, classroomSwitch.transform.position);
            _warning = true;
            ShowLightScareThought();
            bool escaped = false;
            float remaining = warningSeconds;
            while (remaining > 0f && classroomSwitch.IsSmillyBlackout)
            {
                if (!PlayerInsideClassroom()) escaped = true;
                _warning = !escaped;
                if (GameplayRunning) remaining -= Time.deltaTime;
                yield return null;
            }
            _warning = false;
            if (!classroomSwitch.IsSmillyBlackout) _scareThought?.Clear();

            if (!escaped && CanPlayClassroomScare()) yield return PlayCameraScare();
            FinishLightScare();
        }

        private PlayerDialogueUI _scareThought;

        /// <summary>
        /// The player's own thoughts when the lights go out by themselves: a start, then what to do. The first time in a
        /// run they puzzle over it; afterwards they recognise it.
        /// </summary>
        private void ShowLightScareThought()
        {
            RunSaveData run = PlayerDataManager.Instance?.Data?.run;
            bool first = run == null || !run.smillyLightScareSeen;
            if (run != null) run.smillyLightScareSeen = true;
            _scareThought?.Clear();
            _scareThought = first
                ? PlayerDialogueUI.ShowThought("!!!",
                    GameLocalization.Pair("Đèn sao lại tự tắt vậy nhỉ?", "Why did the lights go off by themselves?"),
                    GameLocalization.Pair("Có lẽ mình nên bật đèn lên", "Maybe I should turn the lights back on"))
                : PlayerDialogueUI.ShowThought("!!!",
                    GameLocalization.Pair("Lại tắt nữa rồi!? ...Phải bật đèn lên ngay.",
                        "They went out again!? ...I need to turn them back on now."));
        }

        private bool CanPlayClassroomScare() => !PlayerDefeated && !classroomPlayer.HasScriptedControls &&
            classroomSwitch.IsSmillyBlackout && !classroomSwitch.IsPowerInterrupted &&
            hunt?.IsActive != true && hunt?.IsLightSweepStage != true && PlayerInsideClassroom();

        private bool CanPlayCloudScare(LightSwitchInteract targetSwitch) => !PlayerDefeated &&
            !classroomPlayer.HasScriptedControls && targetSwitch != null &&
            targetSwitch.IsSmillyBlackout && !targetSwitch.IsPowerInterrupted &&
            hunt?.IsActive != true && hunt?.IsLightSweepStage != true;

        private bool PlayerInScareRoom()
        {
            if (hunt == null) return false;
            bool inRoom = _sweepScare ? hunt.TryGetDarkSweepRoom(out Bounds room) : hunt.TryGetSmillyShelter(out room);
            return inRoom && room == _huntScareRoom;
        }

        private void LateUpdate()
        {
            if (_showingScare)
            {
                FrameScareFace();
                PoseScareHands(1f);
            }
        }

        private void FrameScareFace()
        {
            Transform view = classroomCamera.transform;
            Transform model = smilly.transform;
            // Place the face above center so the lower part of the frame holds the shoulders.
            Vector3 faceDirection = (view.forward + view.up * 0.025f).normalized;
            float distance = _scareDistance;
            // Keep the close-up readable when the player is looking at nearby scenery.
            if (Physics.Raycast(view.position, faceDirection, out RaycastHit hit, distance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                distance = Mathf.Max(classroomCamera.nearClipPlane + 0.12f, hit.distance - 0.1f);
            model.localScale = _smillyHomeScale * (scareFramingScale * distance / _scareDistance);
            model.rotation = Quaternion.LookRotation(-view.forward, _ceilingScare ? -view.up : view.up);
            model.position += view.position + faceDirection * distance - SmillyFacePosition;
            if (_rushAudio != null) _rushAudio.transform.position = SmillyFacePosition;
            UpdateScareLighting();
        }

        private IEnumerator PlayCameraScare()
        {
            NightShiftJanitor.Audio.GameAudioDirector.PlayCue(NightShiftJanitor.Audio.MusicCue.Scare);
            _scareCinematic = new EncounterCinematic(this, shift);
            _stunned = true;
            classroomPlayer.LockScriptedControls(this, blockInteraction: true);
            _playerItems?.SetCinematicFlashlightSuppressed(true);
            _playerLook?.CancelFocus();
            StopSmillySound();
            yield return PlayScareApproach();
            if (jumpscareSfx != null) sfxSource.PlayOneShot(jumpscareSfx);

            // The minimum also covers scenes without a jumpscare clip. Let the actual playback
            // finish before hiding the face, including when the game's pause menu suspends audio.
            yield return _scareCinematic.Wait(MinimumScareSeconds);
            while (!GameplayRunning || AudioListener.pause || sfxSource.isPlaying && !_scareCinematic.SkipRequested) yield return null;
            if (_scareCinematic.SkipRequested) sfxSource.Stop();

            _showingScare = false;
            RestoreScarePose();
            EndScareLighting();
            _playerItems?.SetCinematicFlashlightSuppressed(false);
            smilly.SetActive(false);
            classroomSwitch.SetSmillyBlackout(false);
            _cloudScareSwitch?.SetSmillyBlackout(false);
            _cloudScareSwitch?.GetComponent<GuidanceTarget>()?.SetHighlighted(false);
            if (_huntScare) classroomStress.ForceStress(classroomStress.CurrentStress + ScareStress, this);
            else classroomStress.SetStress(classroomStress.CurrentStress + ScareStress, this);
            if (stressEffects?.IsFaintSequenceStarted == true) yield break;
            classroomPlayer.SetScriptedControlPermissions(this, allowMovement: true);
            scareBlur?.SetScareBlur(true);
            if (tinnitusSfx != null) sfxSource.PlayOneShot(tinnitusSfx, tinnitusVolume);
            yield return _scareCinematic.Wait(stunSeconds);
        }

        private void CancelLightScare()
        {
            if (_lightScare != null)
            {
                StopCoroutine(_lightScare);
                FinishLightScare();
            }
            else ScheduleLightScare();
        }

        private void FinishLightScare()
        {
            _scareCinematic?.Dispose();
            _scareCinematic = null;
            shift?.EndEncounter(this);
            RestoreScarePose();
            EndScareLighting();
            _lightScare = null;
            _warning = false;
            _showingScare = false;
            _huntScare = false;
            _sweepScare = false;
            if (classroomSwitch != null) classroomSwitch.SetSmillyBlackout(false);
            if (_cloudScareSwitch != null)
            {
                _cloudScareSwitch.SetSmillyBlackout(false);
                _cloudScareSwitch.GetComponent<GuidanceTarget>()?.SetHighlighted(false);
            }
            _cloudScareSwitch = null;
            _cloudLightScare = false;
            if (_stunned)
            {
                _playerItems?.SetCinematicFlashlightSuppressed(false);
                classroomPlayer?.UnlockScriptedControls(this);
                scareBlur?.SetScareBlur(false);
                sfxSource.Stop();
                _stunned = false;
            }
            if (smilly != null)
            {
                smilly.SetActive(false);
                smilly.transform.SetLocalPositionAndRotation(_smillyHome, _smillyHomeRotation);
                smilly.transform.localScale = _smillyHomeScale;
            }
            ScheduleLightScare();
        }

        private void ScheduleLightScare()
        {
            float minimum = Mathf.Max(0.1f, scareInterval.x);
            _untilNextScare = Random.Range(minimum, Mathf.Max(minimum, scareInterval.y));
        }
    }
}
