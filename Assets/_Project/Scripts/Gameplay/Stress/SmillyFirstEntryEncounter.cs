using NightShiftJanitor.Core;
using UnityEngine;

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

        private bool _hasEntered;
        private bool _visible;

        public string EncounterId => encounterId;
        public bool HasEntered => _hasEntered;
        public bool IsVisible => _visible;

        private void Awake()
        {
            if (sfxSource == null) sfxSource = GetComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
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
            if (classroomSwitch != null) classroomSwitch.LightsChanged -= OnLightsChanged;
            Hide();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null || other.GetComponentInParent<PlayerController>() == null) return;
            TryEnterClassroom();
        }

        public bool TryEnterClassroom()
        {
            if (_hasEntered || classroomSwitch == null || smilly == null || entrySfx == null) return false;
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
            return true;
        }

        private void OnLightsChanged(bool lightsOn)
        {
            if (lightsOn) Hide();
        }

        private void Hide()
        {
            _visible = false;
            if (smilly != null) smilly.SetActive(false);
            if (sfxSource != null) sfxSource.Stop();
        }

        public void ResetEncounter()
        {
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
