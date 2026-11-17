using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;
using NightShiftJanitor.UI;
using System.Collections;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Shows the authored Smilly once on the first dark classroom visit.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider), typeof(AudioSource))]
    public sealed class SmillyFirstEntryEncounter : MonoBehaviour
    {
        [SerializeField] private string encounterId = "smilly-classroom-first-entry";
        [SerializeField] private GameObject smilly;
        [SerializeField] private LightSwitchInteract classroomSwitch;
        [SerializeField] private AudioSource sfxSource;
        [SerializeField] private AudioClip entrySfx;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private bool playEntryDialogue = true;

        private bool _hasEntered;
        private bool _visible;
        private PlayerDialogueUI _dialogue;
        private Coroutine _sfxFade;
        private float _sfxVolume;

        public string EncounterId => encounterId;
        public bool HasEntered => _hasEntered;
        public bool IsVisible => _visible;

        private void Awake()
        {
            if (sfxSource == null) sfxSource = GetComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
            _sfxVolume = sfxSource.volume;
            ResetEncounter();
        }

        private void OnEnable()
        {
            if (classroomSwitch != null) classroomSwitch.LightsChanged += OnLightsChanged;
        }

        private void Start()
        {
            if (classroomSwitch == null || smilly == null || entrySfx == null)
                Debug.LogError("[Smilly] Assign the classroom switch, character and entry SFX.", this);
            if (classroomSwitch != null && classroomSwitch.LightsOn) Hide();
        }

        private void OnDisable()
        {
            if (_dialogue != null) _dialogue.Clear();
            if (classroomSwitch != null) classroomSwitch.LightsChanged -= OnLightsChanged;
            Hide();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null || other.GetComponentInParent<PlayerController>() == null) return;
            TryEnterClassroom();
        }

        private void OnTriggerStay(Collider other)
        {
            // Entering during the menu/pre-shift must not consume the first encounter.
            if (!_hasEntered && other != null && other.GetComponentInParent<PlayerController>() != null)
                TryEnterClassroom();
        }

        public bool TryEnterClassroom()
        {
            if (_hasEntered || classroomSwitch == null || smilly == null || entrySfx == null) return false;
            if (Application.isPlaying && (Time.timeScale <= 0f ||
                (shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) ||
                (bootstrapper != null && !bootstrapper.IsGameplayActive))) return false;
            // Run state survives day checkpoints, which reset scene-local world data.
            RunSaveData run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            if (run != null && run.smillyClassroomVisited)
            {
                _hasEntered = true;
                return false;
            }
            _hasEntered = true;
            if (run != null) run.smillyClassroomVisited = true;
            // A first visit with the lights already on also consumes this encounter.
            if (classroomSwitch.LightsOn) return false;

            _visible = true;
            smilly.SetActive(true);
            sfxSource.PlayOneShot(entrySfx);
            if (Application.isPlaying && playEntryDialogue)
            {
                Collider switchCollider = classroomSwitch.GetComponent<Collider>();
                Vector3 switchFocusPoint = switchCollider != null ? switchCollider.bounds.center : classroomSwitch.transform.position;
                Vector3 smillyFocusPoint = ResolveSmillyFocusPoint();
                _dialogue = PlayerDialogueUI.ShowWithCameraTargets(smillyFocusPoint, switchFocusPoint, classroomSwitch,
                    "gì thế nhỉ", "mình cần bật đèn...");
            }
            return true;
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
            if (lightsOn) Hide(true);
        }

        private void Hide(bool fadeSound = false)
        {
            _visible = false;
            if (smilly != null) smilly.SetActive(false);
            if (_sfxFade != null) { StopCoroutine(_sfxFade); _sfxFade = null; }
            if (sfxSource == null) return;
            if (fadeSound && Application.isPlaying && isActiveAndEnabled && sfxSource.isPlaying)
                _sfxFade = StartCoroutine(FadeSound());
            else { sfxSource.Stop(); sfxSource.volume = _sfxVolume; }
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
            if (_dialogue != null) _dialogue.Clear();
            _hasEntered = false;
            Hide();
        }

        public SmillyEncounterSaveData CaptureSaveData() => new SmillyEncounterSaveData
        {
            encounterId = encounterId,
            hasEntered = _hasEntered,
            visible = _visible
        };

        public bool CanRestoreSaveData(SmillyEncounterSaveData data) =>
            data != null && data.encounterId == encounterId && (!data.visible || data.hasEntered);

        public bool RestoreSaveData(SmillyEncounterSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            Hide();
            _hasEntered = data.hasEntered;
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
