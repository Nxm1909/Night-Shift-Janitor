using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Records the player's first visit to the classroom and then runs Smilly's recurring light scare there.
    /// Smilly does not appear on that first visit; DayGuidance shows the dark-room thought until the lights are on.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider), typeof(AudioSource))]
    public sealed partial class SmillyFirstEntryEncounter : MonoBehaviour
    {
        [SerializeField] private string encounterId = "smilly-classroom-first-entry";
        [SerializeField] private GameObject smilly;
        [SerializeField] private LightSwitchInteract classroomSwitch;
        [SerializeField] private AudioSource sfxSource;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private MarceClassroomEncounter marceClassroom;

        private bool _hasEntered;
        private float _sfxVolume;

        public string EncounterId => encounterId;
        public bool HasEntered => _hasEntered;
        internal bool IsMarceMeetingActive => marceClassroom?.BlocksSmilly == true;

        /// <summary>Day one, before the first visit to the dark classroom (other events wait for it).</summary>
        internal bool IsIntroductionPending => isActiveAndEnabled && !_hasEntered && classroomSwitch != null &&
            IntroductionAllowedForRun();

        private bool IntroductionAllowedForRun()
        {
            if (!Application.isPlaying) return true;
            RunSaveData run = PlayerDataManager.Instance?.Data?.run;
            return run?.smillyClassroomIntroductionSeen != true &&
                (run?.currentDay ?? bootstrapper?.CurrentDay ?? 1) == 1;
        }

        private void Awake()
        {
            if (sfxSource == null) sfxSource = GetComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
            _sfxVolume = sfxSource.volume;
            CacheClassroom();
            ResetEncounter();
        }

        private void Start()
        {
            if (classroomSwitch == null || smilly == null)
                Debug.LogError("[Smilly] Assign the classroom switch and character.", this);
        }

        private void OnDisable()
        {
            EndScareLighting();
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
            // Entering during the menu/pre-shift must not consume the first visit.
            if (!_hasEntered) OnTriggerEnter(other);
        }

        /// <summary>Marks the first visit during a running shift; the light scare is armed from then on.</summary>
        public bool TryEnterClassroom()
        {
            if (!isActiveAndEnabled || _hasEntered || IsMarceMeetingActive || classroomSwitch == null ||
                classroomSwitch.IsPowerInterrupted) return false;
            if (Application.isPlaying && (Time.timeScale <= 0f || !GameplayRunning)) return false;

            _hasEntered = true;
            // Run state survives day checkpoints, which reset scene-local world data.
            RunSaveData run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            if (run != null) run.smillyClassroomIntroductionSeen = true;
            return true;
        }

        internal void YieldToMarce()
        {
            if (_lightScare != null) CancelLightScare();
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

        private void Hide()
        {
            if (smilly != null) smilly.SetActive(false);
            if (sfxSource != null) StopSmillySound();
        }

        private void StopSmillySound()
        {
            sfxSource.Stop();
            sfxSource.volume = _sfxVolume;
        }

        public void ResetEncounter()
        {
            CancelLightScare();
            ResetHuntRoom();
            _hasEntered = false;
            Hide();
        }

        public SmillyEncounterSaveData CaptureSaveData() => new SmillyEncounterSaveData
        {
            encounterId = encounterId,
            hasEntered = _hasEntered,
            visible = false,
            introductionSeen = _hasEntered
        };

        public bool CanRestoreSaveData(SmillyEncounterSaveData data) =>
            data != null && data.encounterId == encounterId && (!data.visible || data.hasEntered);

        public bool RestoreSaveData(SmillyEncounterSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            CancelLightScare();
            Hide();
            var run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            // Saves from the old Smilly reveal may still carry visible=true; Smilly stays hidden on load.
            _hasEntered = data.introductionSeen || data.visible || run?.smillyClassroomIntroductionSeen == true;
            if (_hasEntered && run != null) run.smillyClassroomIntroductionSeen = true;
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
