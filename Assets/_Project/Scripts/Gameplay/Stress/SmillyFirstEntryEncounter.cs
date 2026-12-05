using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;
using System.Collections;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Guides the first dark-room visit with two thoughts and a look at the switch,
    /// then arms the recurring light scare. There is no first-visit Smilly appearance.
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

        private Coroutine _introRoutine;
        private PlayerDialogueUI _dialogue;
        private bool _arrivalPlayed;
        private ClassroomHidingDoor _entryDoor;
        public bool IsVisible => false; // The removed first appearance cannot be restored by old saves.
        internal bool IsIntroductionDialoguePlaying => _introRoutine != null;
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

        private void OnEnable() => ClassroomHidingDoor.PlayerOpened += OnClassroomDoorOpened;

        private void Start()
        {
            if (classroomSwitch == null || smilly == null)
                Debug.LogError("[Smilly] Assign the classroom switch and character.", this);
        }

        private void OnDisable()
        {
            ClassroomHidingDoor.PlayerOpened -= OnClassroomDoorOpened;
            StopIntroduction();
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

            RunSaveData run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            if (run?.smillyClassroomIntroductionSeen == true) { _hasEntered = true; return false; }
            if (!Application.isPlaying) { CompleteDarkRoomTutorial(); return true; }
            if (!PlayerInsideClassroom()) return false;
            TryPlayDarkArrival();
            return _arrivalPlayed;
        }

        internal void YieldToMarce()
        {
            if (_lightScare != null) CancelLightScare();
            StopIntroduction();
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
            StopIntroduction();
            _arrivalPlayed = false;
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
            StopIntroduction();
            CancelLightScare();
            Hide();
            var run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            // Saves from the old Smilly reveal may still carry visible=true; Smilly stays hidden on load.
            _hasEntered = data.introductionSeen || data.visible || run?.smillyClassroomIntroductionSeen == true;
            if (_hasEntered && run != null) run.smillyClassroomIntroductionSeen = true;
            _arrivalPlayed = _hasEntered;
            return true;
        }

        private void OnClassroomDoorOpened(ClassroomHidingDoor door)
        {
            if (!door || _classroom == null || classroomPlayer == null || !IsIntroductionPending) return;
            if (!_classroom.bounds.Contains(door.Center + door.Inward * .6f) ||
                Vector3.ProjectOnPlane(classroomPlayer.transform.position - door.Center, Vector3.up).sqrMagnitude > 16f) return;
            _entryDoor = door;
            TryPlayDarkArrival();
        }

        private void TryPlayDarkArrival()
        {
            if (_arrivalPlayed || !IsIntroductionPending || _introRoutine != null || IsMarceMeetingActive ||
                classroomSwitch.IsPowerInterrupted || !GameplayRunning || Time.timeScale <= 0f ||
                classroomPlayer == null || classroomPlayer.HasScriptedControls || _playerLook == null) return;
            _arrivalPlayed = true;
            if (classroomSwitch.LightsOn) { CompleteDarkRoomTutorial(); return; }
            _introRoutine = StartCoroutine(PlayDarkArrival());
        }

        private IEnumerator PlayDarkArrival()
        {
            classroomPlayer.LockScriptedControls(this, blockInteraction: true);
            while (_entryDoor && _entryDoor.IsOpening) yield return null;
            yield return Focus(ArrivalLookPoint(1f), .85f);
            _dialogue = PlayerDialogueUI.ShowThought(GameLocalization.Pair("Sao tối thế nhỉ...", "Why is it so dark in here..."));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            yield return Focus(SwitchFocusPoint, .65f);
            _dialogue = PlayerDialogueUI.ShowThought(GameLocalization.Pair("Mình nên bật đèn lên.", "I should turn the lights on."));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            var guide = classroomSwitch.GetComponent<GuidanceTarget>();
            guide?.ResetInteraction();
            guide?.SetHighlighted(true, allowUnlitSwitch: true);
            CompleteDarkRoomTutorial();
            _introRoutine = null;
            classroomPlayer?.UnlockScriptedControls(this);
        }

        private void CompleteDarkRoomTutorial()
        {
            _hasEntered = true;
            _arrivalPlayed = true;
            var run = Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;
            if (run != null) run.smillyClassroomIntroductionSeen = true;
            Hide();
        }

        private void StopIntroduction()
        {
            if (_introRoutine == null) return;
            StopCoroutine(_introRoutine);
            _introRoutine = null;
            _dialogue?.Clear();
            _playerLook?.CancelFocus();
            classroomPlayer?.UnlockScriptedControls(this);
            // A cancelled first visit remains eligible for the room tutorial.
            _arrivalPlayed = _hasEntered;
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
            point.y = classroomCamera.transform.position.y - 0.35f;
            return point;
        }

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
