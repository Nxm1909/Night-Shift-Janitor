using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using UnityEngine;
using NightShiftJanitor.UI;
using System.Collections;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Introduces Smilly in the classroom and manages its recurring light scare.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider), typeof(AudioSource))]
    public sealed partial class SmillyFirstEntryEncounter : MonoBehaviour
    {
        private const float SwitchLookDot = 0.92f;
        [SerializeField, Min(0.2f)] private float introductionSwitchDistance = 1.6f;
        [SerializeField] private string encounterId = "smilly-classroom-first-entry";
        [SerializeField] private GameObject smilly;
        [SerializeField] private LightSwitchInteract classroomSwitch;
        [SerializeField] private AudioSource sfxSource;
        [SerializeField] private AudioClip entrySfx;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private bool playEntryDialogue = true;
        [SerializeField] private MarceClassroomEncounter marceClassroom;

        private bool _hasEntered;
        private bool _visible;
        private PlayerDialogueUI _dialogue;
        private Coroutine _sfxFade;
        private float _sfxVolume;
        private bool _introductionControlsActive;

        public string EncounterId => encounterId;
        public bool HasEntered => _hasEntered;
        public bool IsVisible => _visible;
        internal bool IsIntroductionDialoguePlaying => _introRoutine != null;
        internal bool IsMarceMeetingActive => marceClassroom?.BlocksSmilly == true;

        private void Awake()
        {
            if (sfxSource == null) sfxSource = GetComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
            _sfxVolume = sfxSource.volume;
            CacheClassroom();
            ResetEncounter();
        }

        private void OnEnable()
        {
            if (classroomSwitch != null)
            {
                classroomSwitch.LightsChanged += OnLightsChanged;
                classroomSwitch.InteractionRequested += TryInterceptIntroductionSwitch;
            }
        }

        private void Start()
        {
            if (classroomSwitch == null || smilly == null)
                Debug.LogError("[Smilly] Assign the classroom switch and character.", this);
            if (classroomSwitch != null && classroomSwitch.LightsOn) Hide();
        }

        private void OnDisable()
        {
            EndScareLighting();
            StopIntroduction();
            if (classroomSwitch != null)
            {
                classroomSwitch.LightsChanged -= OnLightsChanged;
                classroomSwitch.InteractionRequested -= TryInterceptIntroductionSwitch;
            }
            CancelLightScare();
            ResetHuntRoom();
            Hide();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null || other.GetComponentInParent<PlayerController>() == null) return;
            if (classroomPlayer == null || PlayerInsideClassroom()) TryEnterClassroom();
        }

        private void OnTriggerStay(Collider other)
        {
            // Entering during the menu/pre-shift must not consume the first encounter.
            if (!_hasEntered) OnTriggerEnter(other);
        }

        public bool TryEnterClassroom() => TryEnterClassroom(false);

        private bool TryEnterClassroom(bool switchWasPressed)
        {
            if (!isActiveAndEnabled || _hasEntered || IsMarceMeetingActive || classroomSwitch == null ||
                classroomSwitch.IsPowerInterrupted || smilly == null) return false;
            if (Application.isPlaying && (Time.timeScale <= 0f ||
                (shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) ||
                (bootstrapper != null && (!bootstrapper.IsGameplayActive || bootstrapper.IsGameplayPaused)) ||
                // The board/noise reveal follows entry automatically; later manual presses
                // still obey the normal switch reach and gaze checks.
                (classroomPlayer != null && (!_arrivalPlayed || _introRoutine != null || !PlayerInsideClassroom() ||
                    (!_arrivalRevealReady && (!PlayerWithinSwitchReach() || (!switchWasPressed && !PlayerHasReachedSwitch()))))))) return false;
            // Run state survives day checkpoints, which reset scene-local world data.
            RunSaveData run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            if (run?.smillyClassroomIntroductionSeen == true)
            {
                _hasEntered = true;
                return false;
            }
            if (Application.isPlaying && ((run?.currentDay ?? bootstrapper?.CurrentDay ?? 1) != 1 ||
                (classroomPlayer != null && classroomPlayer.HasScriptedControls))) return false;

            if (classroomSwitch.LightsOn) classroomSwitch.SetLights(false);
            _hasEntered = true;
            if (run != null) run.smillyClassroomIntroductionSeen = true;

            _visible = true;
            smilly.SetActive(true);
            if (classroomCamera != null) FaceSmillyTowards(classroomCamera.transform.position);
            PlayEntryNoise();
            if (Application.isPlaying && playEntryDialogue)
            {
                StopIntroduction();
                _introRoutine = StartCoroutine(PlaySmillyReveal());
            }
            return true;
        }

        private bool PlayerHasReachedSwitch()
        {
            if (!PlayerInsideClassroom() || !PlayerWithinSwitchReach() || classroomCamera == null) return false;
            Vector3 direction = SwitchFocusPoint - classroomCamera.transform.position;
            if (direction.sqrMagnitude < 0.001f) return true;
            if (Vector3.Dot(classroomCamera.transform.forward, direction.normalized) < SwitchLookDot) return false;
            if (!Physics.Raycast(classroomCamera.transform.position, direction.normalized, out var hit,
                    direction.magnitude + 0.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide)) return true;
            return hit.collider.GetComponentInParent<LightSwitchInteract>() == classroomSwitch;
        }

        private bool PlayerWithinSwitchReach() => classroomCamera != null &&
            Vector3.Distance(classroomCamera.transform.position, SwitchFocusPoint) <= introductionSwitchDistance;

        private bool TryInterceptIntroductionSwitch(GameObject interactor)
        {
            if (!Application.isPlaying || !IsIntroductionPending || IsMarceMeetingActive || !GameplayRunning ||
                interactor != classroomPlayer.gameObject || !PlayerInsideClassroom()) return false;
            if (!PlayerWithinSwitchReach()) return true;
            if (_introRoutine != null) return true;
            if (!_arrivalPlayed) TryPlayDarkArrival();
            // An actual press already came through PlayerInteraction's raycast. Do not reject it
            // because a held item or a different physics mask obstructs the cinematic's gaze check.
            return _introRoutine != null || TryEnterClassroom(true);
        }

        internal void YieldToMarce(bool beforeDialogue = true)
        {
            if (_lightScare != null) CancelLightScare();
            if (_visible || _introRoutine != null)
            {
                _playerLook?.CancelFocus();
                StopIntroduction(clearDialogue: beforeDialogue);
                _dialogue = null;
                if (_visible) Hide();
            }
        }

        private void FinishSwitchFocus()
        {
            if (!_introductionControlsActive) return;
            classroomPlayer?.SetScriptedControlPermissions(this, allowLook: true, scriptedInteraction: classroomSwitch);
        }

        private void ReleaseIntroductionControls()
        {
            _revealAwaitingSwitch = false;
            if (!_introductionControlsActive) return;
            _introductionControlsActive = false;
            _playerLook?.CancelFocus();
            if (_switchTargetForced)
            {
                _switchTargetForced = false;
                // The player may already be destroyed while leaving play mode.
                if (classroomPlayer != null && classroomPlayer.TryGetComponent(out PlayerInteraction interaction))
                    interaction.ClearTemporaryTarget(classroomSwitch);
            }
            classroomPlayer?.UnlockScriptedControls(this);
            _playerItems?.SetCinematicFlashlightSuppressed(false);
        }

        private Vector3 ResolveSmillyFocusPoint()
        {
            Renderer[] renderers = smilly.GetComponentsInChildren<Renderer>(true);
            Bounds visibleBounds = default;
            bool hasVisibleBounds = false;
            foreach (Renderer targetRenderer in renderers)
            {
                if (targetRenderer == null || !targetRenderer.enabled || !targetRenderer.gameObject.activeInHierarchy) continue;
                if (!hasVisibleBounds)
                {
                    visibleBounds = targetRenderer.bounds;
                    hasVisibleBounds = true;
                }
                else visibleBounds.Encapsulate(targetRenderer.bounds);
            }
            return hasVisibleBounds ? visibleBounds.center : smilly.transform.position;
        }

        private void OnLightsChanged(bool lightsOn)
        {
            if (lightsOn && _visible) Hide(true);
            if (lightsOn) FinishRevealOnLightsOn();
        }

        private void Hide(bool fadeSound = false)
        {
            _visible = false;
            if (smilly != null) smilly.SetActive(false);
            if (_introductionControlsActive) _playerItems?.SetCinematicFlashlightSuppressed(false);
            if (sfxSource == null) return;
            if (fadeSound && Application.isPlaying && isActiveAndEnabled && sfxSource.isPlaying)
            {
                if (_sfxFade != null) StopCoroutine(_sfxFade);
                _sfxFade = StartCoroutine(FadeSound());
            }
            else
                StopSmillySound();
        }

        private void StopSmillySound()
        {
            if (_entryAudio != null) _entryAudio.Stop();
            if (_sfxFade != null) { StopCoroutine(_sfxFade); _sfxFade = null; }
            sfxSource.Stop();
            sfxSource.volume = _sfxVolume;
        }

        private IEnumerator FadeSound()
        {
            float startingVolume = sfxSource.volume;
            float elapsed = 0f;
            while (elapsed < 0.8f)
            {
                elapsed += Time.unscaledDeltaTime;
                sfxSource.volume = Mathf.Lerp(startingVolume, 0f, elapsed / 0.8f);
                yield return null;
            }
            sfxSource.Stop();
            sfxSource.volume = _sfxVolume;
            _sfxFade = null;
        }

        public void ResetEncounter()
        {
            StopIntroduction();
            CancelLightScare();
            ResetHuntRoom();
            _hasEntered = false;
            _arrivalPlayed = false;
            _arrivalRevealReady = false;
            Hide();
        }

        public SmillyEncounterSaveData CaptureSaveData() => new SmillyEncounterSaveData
        {
            encounterId = encounterId,
            hasEntered = _hasEntered,
            visible = _visible,
            introductionSeen = _hasEntered
        };

        public bool CanRestoreSaveData(SmillyEncounterSaveData data) =>
            data != null && data.encounterId == encounterId && (!data.visible || data.hasEntered);

        public bool RestoreSaveData(SmillyEncounterSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            StopIntroduction();
            CancelLightScare();
            Hide();
            var run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            _hasEntered = data.introductionSeen || data.visible || run?.smillyClassroomIntroductionSeen == true;
            if (_hasEntered && run != null) run.smillyClassroomIntroductionSeen = true;
            // A save taken before Smilly appeared replays the look-around on load.
            _arrivalPlayed = _hasEntered;
            _visible = data.visible && classroomSwitch != null && !classroomSwitch.LightsOn;
            if (smilly != null) smilly.SetActive(_visible);
            // Restoring an ongoing encounter never replays its one-shot sound.
            return true;
        }

        private void OnDrawGizmosSelected()
        {
            BoxCollider box = GetComponent<BoxCollider>();
            if (box == null) return;
            Matrix4x4 previous = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.9f, 0.2f, 0.5f, 0.7f);
            Gizmos.DrawWireCube(box.center, box.size);
            Gizmos.matrix = previous;
        }
    }
}
