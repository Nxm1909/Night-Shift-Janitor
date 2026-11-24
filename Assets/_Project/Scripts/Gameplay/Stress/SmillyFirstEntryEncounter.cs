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
        private const float SwitchApproachDistance = 2.2f;
        private const float SwitchSideTolerance = 1.25f;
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
        internal bool IsIntroductionDialoguePlaying => _visible && _dialogue?.IsPlaying == true;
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
            if (classroomSwitch != null) classroomSwitch.LightsChanged += OnLightsChanged;
        }

        private void Start()
        {
            if (classroomSwitch == null || smilly == null)
                Debug.LogError("[Smilly] Assign the classroom switch and character.", this);
            if (classroomSwitch != null && classroomSwitch.LightsOn) Hide();
        }

        private void OnDisable()
        {
            if (_introductionControlsActive) _dialogue?.Clear();
            ReleaseIntroductionControls();
            if (classroomSwitch != null) classroomSwitch.LightsChanged -= OnLightsChanged;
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

        public bool TryEnterClassroom()
        {
            if (!isActiveAndEnabled || _hasEntered || IsMarceMeetingActive || classroomSwitch == null ||
                classroomSwitch.IsPowerInterrupted || smilly == null) return false;
            if (Application.isPlaying && (Time.timeScale <= 0f ||
                (shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) ||
                (bootstrapper != null && (!bootstrapper.IsGameplayActive || bootstrapper.IsGameplayPaused)) ||
                (classroomPlayer != null && !PlayerHasReachedSwitch()))) return false;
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
            if (entrySfx != null) sfxSource.PlayOneShot(entrySfx);
            if (Application.isPlaying && playEntryDialogue)
            {
                Collider switchCollider = classroomSwitch.GetComponent<Collider>();
                Vector3 switchFocusPoint = switchCollider != null ? switchCollider.bounds.center : classroomSwitch.transform.position;
                Vector3 smillyFocusPoint = SmillyFacePosition;
                _introductionControlsActive = true;
                classroomPlayer?.LockScriptedControls(this, blockInteraction: true);
                _playerItems?.SetCinematicFlashlightSuppressed(true);
                _dialogue = PlayerDialogueUI.ShowWithCameraTargets(smillyFocusPoint, switchFocusPoint, classroomSwitch,
                    FinishSwitchFocus, ReleaseIntroductionControls,
                    GameLocalization.Pair("Gì thế nhỉ?", "What is that?"),
                    GameLocalization.Pair("Mình cần bật đèn...", "I should turn on the light..."));
            }
            return true;
        }

        private bool PlayerHasReachedSwitch()
        {
            if (!PlayerInsideClassroom()) return false;
            Transform lightSwitch = classroomSwitch.transform;
            Vector3 offset = classroomPlayer.transform.position - lightSwitch.position;
            offset.y = 0f;
            return offset.sqrMagnitude <= SwitchApproachDistance * SwitchApproachDistance &&
                Vector3.Dot(offset, lightSwitch.forward) >= 0.25f &&
                Mathf.Abs(Vector3.Dot(offset, lightSwitch.right)) <= SwitchSideTolerance;
        }

        internal void YieldToMarce(bool beforeDialogue = true)
        {
            if (_lightScare != null) CancelLightScare();
            if (_visible)
            {
                _playerLook?.CancelFocus();
                if (beforeDialogue) _dialogue?.Clear();
                _dialogue = null;
                ReleaseIntroductionControls();
                Hide();
            }
        }

        private void FinishSwitchFocus()
        {
            if (!_introductionControlsActive) return;
            classroomPlayer?.SetScriptedControlPermissions(this, allowLook: true, scriptedInteraction: classroomSwitch);
        }

        private void ReleaseIntroductionControls()
        {
            if (!_introductionControlsActive) return;
            _introductionControlsActive = false;
            _playerLook?.CancelFocus();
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
            if (_introductionControlsActive) _dialogue?.Clear();
            ReleaseIntroductionControls();
            CancelLightScare();
            ResetHuntRoom();
            _hasEntered = false;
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
            if (_introductionControlsActive) _dialogue?.Clear();
            ReleaseIntroductionControls();
            CancelLightScare();
            Hide();
            var run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            _hasEntered = data.introductionSeen || data.visible || run?.smillyClassroomIntroductionSeen == true;
            if (_hasEntered && run != null) run.smillyClassroomIntroductionSeen = true;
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
