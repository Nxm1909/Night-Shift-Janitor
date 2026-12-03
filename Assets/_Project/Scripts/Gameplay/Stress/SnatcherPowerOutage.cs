using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.AI;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DisallowMultipleComponent, DefaultExecutionOrder(300)]
    public sealed class SnatcherPowerOutage : MonoBehaviour
    {
        private enum Stage { Idle, AppearanceCue, CheckLights, CheckingDialogue, Repair }
        [SerializeField] private WeepingAngelEncounter snatcher;
        [SerializeField] private Transform restroomSpawn;
        [SerializeField] private ElectricalCabinetRepair cabinet;
        [SerializeField] private PlayerController player;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private AbnormalEventDirector director;
        [SerializeField] private StressSystem stress;
        [SerializeField] private SmillyChaseEncounter nightHunt;
        [SerializeField] private SmillyFirstEntryEncounter classroomIntroduction;
        [SerializeField] private MarceClassroomEncounter marceClassroom;
        [SerializeField] private MissionSystem mission;
        [SerializeField] private MissionHUD hud;
        [SerializeField] private LightSwitchInteract[] powerSwitches;
        [SerializeField] private Light[] fixtureLights;
        [SerializeField] private Transform powerRoot;
        [SerializeField] private GuidanceTarget cabinetGuidance;
        [Header("Once Per Shift")]
        [SerializeField] private bool automatic = true;
        [SerializeField, Range(18f, 30f)] private float startHour = 20f;
        [Header("Appearance Cue")]
        [SerializeField] private AudioSource appearanceSource;
        [SerializeField] private AudioClip appearanceSfx;
        [SerializeField, Min(0f), Tooltip("Seconds into snatcher_appeared at the final breaker slam. Uses the playing clip's sample position.")]
        private float breakerImpactSeconds = 1.42f;

        public static SnatcherPowerOutage Active { get; private set; }
        public bool IsRunning => _stage != Stage.Idle;
        public bool CanRepair => _stage == Stage.Repair && IsRunning;
        public bool HasStartedHunting { get; private set; }
        public int CompletedDay { get; private set; }
        public PlayerController Player => player;
        public Camera PlayerCamera => playerCamera;
        private Stage _stage;
        private int _activeDay;
        private bool[] _switchStates, _fixtureStates;
        private Coroutine _checkedDialogue;
        private PlayerDialogueUI _dialogue;
        private bool _cuePaused;
        private float _cueElapsed, _retryAt;
        private bool _powerWasCut;
        private bool _ending;
        private string _lastObjective;
        private int CurrentDay => PlayerDataManager.Instance?.Data?.run?.currentDay ?? bootstrapper?.CurrentDay ?? 1;
        private bool GameplayRunning => bootstrapper != null && bootstrapper.IsGameplayActive &&
            !bootstrapper.IsGameplayPaused && shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS && Time.timeScale > 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Active = null;

        private void Update()
        {
            if (IsRunning)
            {
                if (_activeDay != CurrentDay || bootstrapper == null || !bootstrapper.IsGameplayActive ||
                    shift == null || shift.CurrentPhase != ShiftPhase.IN_PROGRESS ||
                    stress == null || stress.CurrentLevel == StressLevel.Fainted || !GameplayOptions.SnatcherEnabled)
                { Cancel(); return; }
                if (!GameplayRunning)
                {
                    if (appearanceSource != null && appearanceSource.isPlaying) { appearanceSource.Pause(); _cuePaused = true; }
                    return;
                }
                if (_cuePaused) { appearanceSource.UnPause(); _cuePaused = false; }
                if (_stage == Stage.AppearanceCue)
                {
                    _cueElapsed += Time.deltaTime;
                    float cueTime = appearanceSource != null && appearanceSfx != null && appearanceSource.isPlaying
                        ? (float)appearanceSource.timeSamples / appearanceSfx.frequency : _cueElapsed;
                    if (cueTime >= EffectiveImpactTime) CutPower();
                }
                else if (!snatcher.IsActive) { Cancel(); return; }
                if (snatcher.IsKilling || player.HasScriptedControls || PlayerDialogueUI.IsInteractionActive)
                    cabinet.PauseRepair();
                else if (_stage == Stage.Repair)
                    cabinet.TickRepair(Time.deltaTime, playerCamera.transform.position, playerCamera.transform.forward);
                RefreshObjective();
                return;
            }
            if (!automatic || !GameplayRunning || CompletedDay == CurrentDay || Time.time < _retryAt ||
                !GameplayOptions.SnatcherEnabled || shift.CurrentGameHour < startHour ||
                nightHunt == null || !nightHunt.PlayerOnHuntFloor || nightHunt.HasBlackoutThisShift || nightHunt.IsActive ||
                player == null || player.HasScriptedControls || mission == null || !mission.IsAccepted ||
                classroomIntroduction != null && (classroomIntroduction.IsIntroductionPending || classroomIntroduction.IsVisible || classroomIntroduction.IsLightScareActive) ||
                marceClassroom != null && marceClassroom.BlocksSmilly) return;
            _retryAt = Time.time + 2f;
            TryBegin(out _);
        }

        public float EffectiveImpactTime => appearanceSfx != null
            ? Mathf.Clamp(breakerImpactSeconds, 0f, Mathf.Max(0f, appearanceSfx.length - .01f)) : 0f;

        public bool TryBegin(out string reason)
        {
            reason = null;
            if (IsRunning) return true;
            if (!GameplayRunning || CompletedDay == CurrentDay || !GameplayOptions.SnatcherEnabled ||
                snatcher == null || snatcher.IsActive || cabinet == null || restroomSpawn == null ||
                player == null || playerCamera == null || player.HasScriptedControls ||
                stress == null || stress.CurrentLevel == StressLevel.Fainted || director == null ||
                powerSwitches == null || powerSwitches.Length == 0 || fixtureLights == null ||
                PlayerDialogueUI.IsInteractionActive || marceClassroom != null && marceClassroom.BlocksSmilly ||
                classroomIntroduction != null && (classroomIntroduction.IsVisible || classroomIntroduction.IsLightScareActive) ||
                nightHunt != null && (nightHunt.IsActive || nightHunt.HasBlackoutThisShift))
            { reason = "The power outage cannot start in the current gameplay state."; return false; }
            foreach (var marce in FindObjectsByType<MarceLittleGame>(FindObjectsSortMode.None))
                if (marce.IsCloudAbnormalActive) { reason = "Marce's encounter is active."; return false; }
            if (!HasRestroomPath(out _))
            { reason = "The restroom spawn must have a complete NavMesh path to the player."; return false; }
            if (!director.TryReserveExternalEncounter(this, out reason)) return false;
            Active = this;
            _activeDay = CurrentDay;
            _stage = Stage.AppearanceCue;
            _cueElapsed = 0f;
            _powerWasCut = false;
            _cuePaused = false;
            HasStartedHunting = false;
            cabinet.ResetRepair();
            cabinetGuidance?.ResetInteraction();
            if (appearanceSource != null && appearanceSfx != null)
            {
                appearanceSource.clip = appearanceSfx;
                appearanceSource.loop = false;
                appearanceSource.Play();
            }
            return true;
        }

        private bool HasRestroomPath(out Vector3 spawn)
        {
            spawn = default;
            var filter = new NavMeshQueryFilter { agentTypeID = snatcher.AgentTypeId, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(restroomSpawn.position, out var from, 1.5f, filter) ||
                !NavMesh.SamplePosition(player.transform.position, out var to, 3f, filter)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(from.position, to.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) return false;
            spawn = from.position;
            return true;
        }

        private void CutPower()
        {
            if (!HasRestroomPath(out var spawn) || !snatcher.TrySpawnForPowerOutage(spawn, this, out _))
            { Cancel(); return; }
            // Include runtime ceiling/bounce lights too, before any switch disables its fixtures.
            if (powerRoot != null) fixtureLights = powerRoot.GetComponentsInChildren<Light>(true);
            _fixtureStates = new bool[fixtureLights.Length];
            for (int i = 0; i < fixtureLights.Length; i++)
                if (fixtureLights[i] != null) _fixtureStates[i] = fixtureLights[i].enabled;
            _switchStates = new bool[powerSwitches.Length];
            for (int i = 0; i < powerSwitches.Length; i++)
            {
                var lightSwitch = powerSwitches[i];
                if (lightSwitch == null) continue;
                _switchStates[i] = lightSwitch.SwitchOn;
                lightSwitch.SetLights(false);
                lightSwitch.SetPowerCut(true);
                lightSwitch.SetPowerCheckAvailable(true);
                lightSwitch.PowerChecked += OnPowerChecked;
            }
            for (int i = 0; i < fixtureLights.Length; i++)
                if (fixtureLights[i] != null) fixtureLights[i].enabled = false;
            _powerWasCut = true;
            _stage = Stage.CheckLights;
            _dialogue = PlayerDialogueUI.ShowThought(
                GameLocalization.Pair("Chuyện gì đây?", "What just happened?"),
                GameLocalization.Pair("Nghe như cầu dao tổng vừa bị gạt xuống...", "That sounded like the main breaker being switched off..."));
            RefreshObjective();
        }

        private void OnPowerChecked(GameObject interactor)
        {
            if (_stage != Stage.CheckLights || interactor != player.gameObject) return;
            _stage = Stage.CheckingDialogue;
            _checkedDialogue = StartCoroutine(ExplainCabinet());
        }

        private IEnumerator ExplainCabinet()
        {
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            _dialogue = PlayerDialogueUI.ShowThought(
                GameLocalization.Pair("Không bật được đèn... Có lẽ mình nên kiểm tra tủ điện tổng.",
                    "The lights won't turn on... I should check the main electrical panel."));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            _stage = Stage.Repair;
            _checkedDialogue = null;
            RefreshObjective();
        }

        public void OnRepairStarted()
        {
            if (!CanRepair || HasStartedHunting) return;
            HasStartedHunting = true;
            snatcher.BeginPowerOutageHunt(this);
        }

        private void LateUpdate()
        {
            if (!_powerWasCut || !IsRunning) return;
            foreach (var light in fixtureLights) if (light != null) light.enabled = false;
            cabinetGuidance?.SetHighlighted(CanRepair && PlayerInputs.Instance != null && PlayerInputs.Instance.IsInteractHeld);
        }

        private void RefreshObjective()
        {
            string text = _stage == Stage.CheckLights || _stage == Stage.CheckingDialogue
                ? GameLocalization.Pair("Kiểm tra đèn", "Check the lights")
                : _stage == Stage.Repair
                    ? !HasStartedHunting ? GameLocalization.Pair("Kiểm tra tủ điện tổng (giữ E để tìm)", "Check the main electrical panel (hold E to locate)")
                    : string.Format(GameLocalization.Pair("Sửa tủ điện tổng: {0:0}% ({1})", "Repair the main electrical panel: {0:0}% ({1})"),
                        Mathf.Floor(cabinet.NormalizedProgress * 100f), cabinet.IsRepairing
                            ? GameLocalization.Pair("đang sửa", "repairing") : GameLocalization.Pair("tạm dừng", "paused"))
                    : null;
            if (_lastObjective == text) return;
            _lastObjective = text;
            hud?.SetPowerOutageObjective(text);
        }

        public void CompleteRepair()
        {
            if (!CanRepair || snatcher.IsKilling) return;
            CompletedDay = _activeDay;
            End(restoreAllSwitchesOn: true);
            PlayerDialogueUI.ShowThought(GameLocalization.Pair("Có điện lại rồi...", "The power's back..."));
        }

        public void Cancel() => End(restoreAllSwitchesOn: false);

        private void End(bool restoreAllSwitchesOn)
        {
            if (_ending) return;
            _ending = true;
            if (_checkedDialogue != null) StopCoroutine(_checkedDialogue);
            _checkedDialogue = null;
            if (IsRunning) _dialogue?.Clear();
            _dialogue = null;
            cabinet?.PauseRepair();
            cabinetGuidance?.SetHighlighted(false);
            if (appearanceSource != null) appearanceSource.Stop();
            snatcher?.EndPowerOutage(this);
            if (_powerWasCut)
            {
                for (int i = 0; i < fixtureLights.Length; i++)
                    if (fixtureLights[i] != null) fixtureLights[i].enabled = _fixtureStates[i];
                for (int i = 0; i < powerSwitches.Length; i++)
                {
                    var lightSwitch = powerSwitches[i];
                    if (lightSwitch == null) continue;
                    lightSwitch.PowerChecked -= OnPowerChecked;
                    lightSwitch.SetPowerCheckAvailable(false);
                    lightSwitch.SetPowerCut(false);
                    lightSwitch.SetLights(restoreAllSwitchesOn || _switchStates[i]);
                }
            }
            _powerWasCut = false;
            _stage = Stage.Idle;
            if (Active == this) Active = null;
            director?.ReleaseExternalEncounter(this);
            _lastObjective = null;
            hud?.SetPowerOutageObjective(null);
            _ending = false;
        }

        public void RestoreCompletedDay(int day)
        {
            Cancel();
            CompletedDay = Mathf.Max(0, day);
            cabinet?.ResetRepair();
        }

        [ContextMenu("Start Snatcher Power Outage")]
        private void StartFromInspector()
        {
            if (!TryBegin(out string reason)) Debug.LogWarning("[Snatcher outage] " + reason, this);
        }
        private void OnDisable() => Cancel();
    }
}
