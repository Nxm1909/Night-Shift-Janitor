using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed partial class SmillyFirstEntryEncounter
    {
        private const int ScareStress = 25;
        private const float FlickerSeconds = 0.12f;
        private const float RushSeconds = 0.65f;
        private const float ScareReactionSeconds = 0.45f;
        private const float RushStopDistance = 2.2f;
        private const float MinimumHuntStopDistance = 1.5f;

        [Header("Classroom Light Scare")]
        [SerializeField] private PlayerController classroomPlayer;
        [SerializeField] private Camera classroomCamera;
        [SerializeField] private StressSystem classroomStress;
        [SerializeField] private StressEffectsController stressEffects;
        [SerializeField] private SleepyBlurController scareBlur;
        [SerializeField] private SmillyChaseEncounter hunt;
        [SerializeField] private Vector2 scareInterval = new(30f, 65f);
        [SerializeField, Min(0.1f)] private float warningSeconds = 8f;
        [SerializeField, Min(0.1f)] private float stunSeconds = 3f;
        [SerializeField, Min(0.1f)] private float huntHideSeconds = 20f;
        [SerializeField] private AudioClip jumpscareSfx;

        private BoxCollider _classroom;
        private CharacterController _playerBody;
        private PlayerLook _playerLook;
        private Transform _smillyHead;
        private Light _smillyLight;
        private Vector3 _smillyHome;
        private Quaternion _smillyHomeRotation;
        private Coroutine _lightScare;
        private float _untilNextScare;
        private bool _warning;
        private bool _stunned;
        private bool _huntScare;
        private bool _sweepScare;
        private bool _trackingSweepRoom;
        private Bounds _huntScareRoom;
        private Bounds? _huntRoom;
        private float _huntRoomTime;
        private bool _huntRoomScared;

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
            }
            if (smilly == null) return;
            _smillyHome = smilly.transform.localPosition;
            _smillyHomeRotation = smilly.transform.localRotation;
            foreach (Transform bone in smilly.GetComponentsInChildren<Transform>(true))
                if (bone.name == "head") { _smillyHead = bone; break; }
        }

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
                    hunt?.IsActive == true || hunt?.IsLightSweepStage == true || classroomSwitch.IsPowerInterrupted) ||
                (shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) ||
                (bootstrapper != null && !bootstrapper.IsGameplayActive)))
                CancelLightScare();

            if (!GameplayRunning || Time.deltaTime <= 0f) return;
            if (IsMarceMeetingActive)
            {
                YieldToMarce(beforeDialogue: false);
                return;
            }
            UpdateDarkRoomScare();
            if (hunt?.IsActive == true)
            {
                if (_visible) Hide(true);
                return;
            }
            if (!_hasEntered && PlayerInsideClassroom()) TryEnterClassroom();
            if (_visible)
            {
                FaceSmillyTowards(classroomCamera.transform.position);
                UpdateSmillyLight();
                return;
            }
            if (!_hasEntered || _lightScare != null || classroomStress == null || PlayerDefeated ||
                hunt?.IsLightSweepStage == true) return;

            _untilNextScare -= Time.deltaTime;
            if (_untilNextScare <= 0f && classroomSwitch.LightsOn && PlayerInsideClassroom() &&
                !classroomPlayer.HasScriptedControls)
                _lightScare = StartCoroutine(PlayLightScare());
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
            if (_huntRoomScared || _huntRoomTime < huntHideSeconds || _lightScare != null || _visible ||
                classroomStress == null || PlayerDefeated ||
                !TryFindRushStart(room, MinimumHuntStopDistance, out var start) ||
                (sweeping ? classroomPlayer.HasScriptedControls : !hunt.PrepareForSmillyRush())) return;

            _huntRoomScared = true;
            _huntScare = !sweeping;
            _sweepScare = sweeping;
            _huntScareRoom = room;
            _lightScare = StartCoroutine(PlayDarkRoomScare(start));
        }

        private void ResetHuntRoom()
        {
            _huntRoom = null;
            _huntRoomTime = 0f;
            _huntRoomScared = false;
        }

        private IEnumerator PlayDarkRoomScare(Vector3 start)
        {
            yield return RushAtPlayer(start);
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
            _warning = true;
            bool escaped = false;
            float remaining = warningSeconds;
            while (remaining > 0f && classroomSwitch.IsSmillyBlackout)
            {
                if (!PlayerInsideClassroom()) escaped = true;
                _warning = !escaped;
                remaining -= Time.deltaTime;
                yield return null;
            }
            _warning = false;

            if (!escaped && CanScarePlayer() && TryFindRushStart(_classroom.bounds, RushStopDistance, out var start))
                yield return RushAtPlayer(start);
            FinishLightScare();
        }

        private bool CanScarePlayer()
        {
            if (PlayerDefeated || classroomPlayer.HasScriptedControls) return false;
            if (_huntScare || _sweepScare) return PlayerInScareRoom();
            return classroomSwitch.IsSmillyBlackout && !classroomSwitch.IsPowerInterrupted &&
                hunt?.IsActive != true && hunt?.IsLightSweepStage != true && PlayerInsideClassroom();
        }

        private bool PlayerInScareRoom()
        {
            if (hunt == null) return false;
            bool inRoom = _sweepScare ? hunt.TryGetDarkSweepRoom(out Bounds room) : hunt.TryGetSmillyShelter(out room);
            return inRoom && room == _huntScareRoom;
        }

        private bool TryFindRushStart(Bounds room, float stopDistance, out Vector3 start)
        {
            start = default;
            Vector3 eyes = classroomCamera.transform.position;
            // Cast from the player toward open space so the charge begins on the visible side of walls and furniture.
            Vector3 forward = classroomPlayer.transform.forward;
            float best = 0f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 direction = Quaternion.AngleAxis(45f * i, Vector3.up) * forward;
                float distance = 5.5f;
                if (Physics.Raycast(eyes, direction, out RaycastHit hit, distance,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    distance = hit.distance - 0.5f;
                while (distance > stopDistance + 0.6f && !room.Contains(eyes + direction * distance))
                    distance -= 0.4f;
                if (distance <= stopDistance + 0.6f) continue;
                float score = distance + Vector3.Dot(direction, forward) * 0.65f;
                if (score <= best) continue;
                best = score;
                start = eyes + direction * distance;
            }
            return best > 0f;
        }

        private void FaceSmillyTowards(Vector3 target)
        {
            Vector3 direction = Vector3.ProjectOnPlane(target - smilly.transform.position, Vector3.up);
            if (direction.sqrMagnitude > 0.01f) smilly.transform.rotation = Quaternion.LookRotation(direction);
        }

        private IEnumerator RushAtPlayer(Vector3 start)
        {
            smilly.SetActive(true);
            Vector3 approach = start - classroomCamera.transform.position;
            Vector3 direction = approach.normalized;
            float stopDistance = Mathf.Min(RushStopDistance, approach.magnitude - 0.6f);
            smilly.transform.position += start - SmillyFacePosition;
            FaceSmillyTowards(classroomCamera.transform.position);
            SetSmillyLight(true);
            _playerLook?.FocusOn(start, 0.2f, interruptible: true);

            for (float elapsed = 0f; elapsed < RushSeconds; elapsed += Time.deltaTime)
            {
                if (!CanScarePlayer()) yield break;
                Vector3 target = classroomCamera.transform.position + direction * stopDistance;
                FaceSmillyTowards(classroomCamera.transform.position);
                smilly.transform.position += Vector3.Lerp(start, target, elapsed / RushSeconds) - SmillyFacePosition;
                UpdateSmillyLight();
                yield return null;
            }
            if (!CanScarePlayer()) yield break;

            _stunned = true;
            classroomPlayer.LockScriptedControls(this, blockInteraction: true);
            Vector3 face = classroomCamera.transform.position + direction * stopDistance;
            smilly.transform.position += face - SmillyFacePosition;
            UpdateSmillyLight();
            _playerLook?.FocusOn(face, 0.15f);
            if (jumpscareSfx != null) sfxSource.PlayOneShot(jumpscareSfx);
            yield return new WaitForSeconds(ScareReactionSeconds);

            SetSmillyLight(false);
            smilly.SetActive(false);
            classroomSwitch.SetSmillyBlackout(false);
            if (_huntScare) classroomStress.ForceStress(classroomStress.CurrentStress + ScareStress, this);
            else classroomStress.SetStress(classroomStress.CurrentStress + ScareStress, this);
            if (stressEffects?.IsFaintSequenceStarted == true) yield break;
            scareBlur?.SetScareBlur(true);
            yield return new WaitForSeconds(stunSeconds);
        }

        private void SetSmillyLight(bool lit)
        {
            if (lit && _smillyLight == null && Application.isPlaying)
            {
                var lightObject = new GameObject("Smilly face light");
                lightObject.transform.SetParent(transform);
                _smillyLight = lightObject.AddComponent<Light>();
                _smillyLight.type = LightType.Point;
                _smillyLight.range = 2.2f;
                _smillyLight.intensity = 2f;
                _smillyLight.color = new Color(0.82f, 0.87f, 1f);
            }
            if (_smillyLight == null) return;
            _smillyLight.enabled = lit;
            if (lit) UpdateSmillyLight();
        }

        private void UpdateSmillyLight()
        {
            if (_smillyLight == null || !_smillyLight.enabled) return;
            Vector3 face = SmillyFacePosition;
            Vector3 view = classroomCamera != null ? classroomCamera.transform.position : face + Vector3.forward;
            _smillyLight.transform.position = face + (view - face).normalized * 0.55f;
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
            _lightScare = null;
            _warning = false;
            _huntScare = false;
            _sweepScare = false;
            if (classroomSwitch != null) classroomSwitch.SetSmillyBlackout(false);
            if (_stunned)
            {
                classroomPlayer?.UnlockScriptedControls(this);
                scareBlur?.SetScareBlur(false);
                sfxSource.Stop();
                _stunned = false;
            }
            SetSmillyLight(false);
            if (smilly != null)
            {
                smilly.SetActive(false);
                smilly.transform.SetLocalPositionAndRotation(_smillyHome, _smillyHomeRotation);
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
