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
        [Tooltip("Days with the Snatcher power cut. Day 2 is Marce's night: no second outage in a row.")]
        [SerializeField] private int[] outageDays = { 1, 3 };
        private bool OutageDay => outageDays == null || outageDays.Length == 0 || System.Array.IndexOf(outageDays, CurrentDay) >= 0;
        [SerializeField, Range(18f, 30f)] private float startHour = 20.5f;
        [SerializeField, Range(18f, 30f)] private float latestStartHour = 21f;
        [SerializeField, Min(0f)] private float maximumEventGameMinutes = 30f;
        public float ScheduledStartHour
        {
            get
            {
                int seed = PlayerDataManager.Instance?.Data?.run?.canScheduleSeed ?? 0;
                var random = new System.Random(unchecked(seed * 397 ^ CurrentDay * 7919));
                return Mathf.Lerp(startHour, Mathf.Max(startHour, latestStartHour), (float)random.NextDouble());
            }
        }
        [Header("Repair Hunt")]
        [SerializeField, Range(.1f, 1f), Tooltip("Snatcher speed during this outage only; normal/night hunts keep their own speed.")]
        private float repairHuntSpeedMultiplier = .55f;
        [Header("Appearance Cue")]
        [SerializeField] private AudioSource appearanceSource;
        [SerializeField] private AudioClip appearanceSfx;
        [SerializeField, Min(0f), Tooltip("Seconds into snatcher_appeared at the final breaker slam. Uses the playing clip's sample position.")]
        private float breakerImpactSeconds = 1.42f;

        public static SnatcherPowerOutage Active { get; private set; }
        public bool IsRunning => _stage != Stage.Idle;
        public bool HasPowerCut => _powerWasCut;
        public ElectricalCabinetRepair Cabinet => cabinet;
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
        private ClassroomHidingDoor[] _roomDoors;
        private NavMeshPath _switchPath;
        private LightSwitchInteract _guidedSwitch;
        private float _nextSwitchSearch;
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
            if (!automatic || !OutageDay || !GameplayRunning || CompletedDay == CurrentDay || Time.time < _retryAt ||
                !GameplayOptions.SnatcherEnabled || shift.CurrentGameHour < ScheduledStartHour ||
                nightHunt == null || !nightHunt.PlayerOnHuntFloor || nightHunt.HasBlackoutThisShift || nightHunt.IsActive ||
                player == null || player.HasScriptedControls || mission == null || !mission.IsAccepted ||
                classroomIntroduction != null && (classroomIntroduction.IsIntroductionPending || classroomIntroduction.IsLightScareActive) ||
                marceClassroom != null && marceClassroom.BlocksSmilly) return;
            _retryAt = Time.time + 2f;
            TryBegin(out _);
        }

        public bool HasPendingScheduledOutage => isActiveAndEnabled && automatic && OutageDay && !IsRunning &&
            GameplayOptions.SnatcherEnabled && CompletedDay != CurrentDay && shift != null &&
            shift.CurrentPhase == ShiftPhase.IN_PROGRESS && shift.CurrentGameHour >= ScheduledStartHour;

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
                classroomIntroduction != null && classroomIntroduction.IsLightScareActive ||
                nightHunt != null && (nightHunt.IsActive || nightHunt.HasBlackoutThisShift))
            { reason = "The power outage cannot start in the current gameplay state."; return false; }
            foreach (var marce in FindObjectsByType<MarceLittleGame>(FindObjectsSortMode.None))
                if (marce.IsCloudAbnormalActive) { reason = "Marce's encounter is active."; return false; }
            if (!TryFindClassroomSpawn(out var spawn, requireOutOfView: false) && !HasRestroomPath(out spawn, requireOutOfView: false))
            { reason = "No unlocked classroom or restroom spawn has a complete NavMesh path to the player."; return false; }
            foreach (var lightSwitch in powerSwitches)
                if (lightSwitch != null && lightSwitch.IsSmillyBlackout)
                { reason = "A classroom light scare is still active."; return false; }
            if (!director.TryReserveExternalEncounter(this, out reason)) return false;
            shift.BeginEventTimeBudget(this, maximumEventGameMinutes);
            HudVisibility.HideClock(this);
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

        private bool TryFindClassroomSpawn(out Vector3 spawn, bool requireOutOfView = true)
        {
            spawn = default;
            var filter = new NavMeshQueryFilter { agentTypeID = snatcher.AgentTypeId, areaMask = NavMesh.AllAreas };
            Vector3 playerPos = player.transform.position;
            if (!NavMesh.SamplePosition(playerPos, out var to, 3f, filter)) return false;
            var candidates = new System.Collections.Generic.List<Vector3>();
            var doors = FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None);
            foreach (var door in doors)
            {
                if (door == null || !door.IsPrimaryLeaf || door.IsLocked) continue;
                string doorName = door.name;
                if (doorName.IndexOf("Laboratory", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    doorName.IndexOf("Computer", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Bounds room = door.Shelter;
                if (room.size == Vector3.zero) continue;
                Vector3 playerAtRoomY = new Vector3(playerPos.x, room.center.y, playerPos.z);
                if (door.BelongsToRoomAt(playerPos) || room.Contains(playerAtRoomY)) continue;
                Vector3 center = new Vector3(room.center.x, playerPos.y, room.center.z);
                if (candidates.Exists(p => (p - center).sqrMagnitude < 4f)) continue;
                candidates.Add(center);
            }
            if (candidates.Count == 0) return false;
            var path = new NavMeshPath();
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int swap = UnityEngine.Random.Range(0, i + 1);
                (candidates[i], candidates[swap]) = (candidates[swap], candidates[i]);
            }
            Vector3 camForward = Vector3.ProjectOnPlane(playerCamera.transform.forward, Vector3.up);
            Vector3? tier2 = null, tier3 = null, anyValid = null;
            foreach (var candidate in candidates)
            {
                if (!NavMesh.SamplePosition(candidate, out var from, 4f, filter)) continue;
                if (!NavMesh.CalculatePath(from.position, to.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                anyValid ??= from.position;
                bool inView = snatcher.IsPointInPlayerView(from.position);
                if (inView) continue;
                Vector3 toSpawn = Vector3.ProjectOnPlane(from.position - playerPos, Vector3.up);
                float dist = toSpawn.magnitude;
                float forwardDot = camForward.sqrMagnitude > 0.001f && dist > 0.01f
                    ? Vector3.Dot(camForward.normalized, toSpawn / dist) : 0f;
                if (dist >= 10f && forwardDot <= 0.2f)
                {
                    spawn = from.position;
                    return true;
                }
                if (dist >= 6f) tier2 ??= from.position;
                tier3 ??= from.position;
            }
            Vector3? chosen = tier2 ?? tier3 ?? (requireOutOfView ? null : anyValid);
            if (!chosen.HasValue) return false;
            spawn = chosen.Value;
            return true;
        }

        private bool HasRestroomPath(out Vector3 spawn, bool requireOutOfView = true)
        {
            spawn = default;
            var filter = new NavMeshQueryFilter { agentTypeID = snatcher.AgentTypeId, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(restroomSpawn.position, out var from, 1.5f, filter) ||
                !NavMesh.SamplePosition(player.transform.position, out var to, 3f, filter)) return false;
            if (requireOutOfView && snatcher.IsPointInPlayerView(from.position)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(from.position, to.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) return false;
            spawn = from.position;
            return true;
        }

        private void CutPower()
        {
            if ((!TryFindClassroomSpawn(out var spawn, requireOutOfView: true) &&
                 !HasRestroomPath(out spawn, requireOutOfView: true) &&
                 !TryFindClassroomSpawn(out spawn, requireOutOfView: false) &&
                 !HasRestroomPath(out spawn, requireOutOfView: false)) ||
                !snatcher.TrySpawnForPowerOutage(spawn, this, out _))
            { Cancel(); return; }
            snatcher.SetSpeedMultiplier(repairHuntSpeedMultiplier);
            // Include runtime ceiling/bounce lights too, before any switch disables its fixtures.
            if (powerRoot != null) fixtureLights = powerRoot.GetComponentsInChildren<Light>(true);
            mission?.SetPowerOutageActive(true);
            _fixtureStates = new bool[fixtureLights.Length];
            for (int i = 0; i < fixtureLights.Length; i++)
                if (fixtureLights[i] != null) _fixtureStates[i] = fixtureLights[i].enabled;
            _switchStates = new bool[powerSwitches.Length];
            var dayGuidance = NightShiftJanitor.Core.SceneLookup.Find<DayGuidance>();
            for (int i = 0; i < powerSwitches.Length; i++)
            {
                var lightSwitch = powerSwitches[i];
                if (lightSwitch == null) continue;
                _switchStates[i] = lightSwitch.SwitchOn;
                lightSwitch.SetLights(false);
                lightSwitch.SetPowerCut(true);
                lightSwitch.SetPowerCheckAvailable(true);
                dayGuidance?.PreparePowerCheckOutline(lightSwitch);
                if (lightSwitch.TryGetComponent(out GuidanceTarget target)) target.ResetInteraction();
                lightSwitch.PowerChecked += OnPowerChecked;
            }
            for (int i = 0; i < fixtureLights.Length; i++)
                if (fixtureLights[i] != null) fixtureLights[i].enabled = false;
            _powerWasCut = true;
            _stage = Stage.CheckLights;
            _roomDoors = FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None);
            _switchPath ??= new NavMeshPath();
            _nextSwitchSearch = 0f;
            _dialogue = PlayerDialogueUI.ShowThought(
                GameLocalization.Pair("Chuyện gì đây?", "What just happened?"),
                GameLocalization.Pair("Nghe như cầu dao tổng vừa bị gạt xuống...", "That sounded like the main breaker being switched off..."));
            RefreshObjective();
        }

        private void OnPowerChecked(GameObject interactor)
        {
            if (_stage != Stage.CheckLights || interactor != player.gameObject) return;
            _stage = Stage.CheckingDialogue;
            foreach (var lightSwitch in powerSwitches)
                if (lightSwitch != null) lightSwitch.SetPowerCheckAvailable(false);
            RefreshGuidance();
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
            RefreshGuidance();
        }

        public bool ShouldHighlight(GuidanceTarget target)
        {
            if (!_powerWasCut || target == null) return false;
            if (target == cabinetGuidance) return _stage == Stage.CheckingDialogue || CanRepair;
            return _stage == Stage.CheckLights && _guidedSwitch != null &&
                target.TryGetComponent(out LightSwitchInteract lightSwitch) && lightSwitch == _guidedSwitch;
        }

        private void RefreshGuidance()
        {
            if (_stage == Stage.CheckLights && (Time.time >= _nextSwitchSearch || _guidedSwitch == null))
            {
                _guidedSwitch = FindClosestSwitch();
                _nextSwitchSearch = Time.time + .25f;
            }
            else if (_stage != Stage.CheckLights) _guidedSwitch = null;
            cabinetGuidance?.SetHighlighted(_stage == Stage.CheckingDialogue || CanRepair);
            foreach (var lightSwitch in powerSwitches)
                if (lightSwitch != null && lightSwitch.TryGetComponent(out GuidanceTarget target))
                    target.SetHighlighted(lightSwitch == _guidedSwitch);
        }

        private LightSwitchInteract FindClosestSwitch()
        {
            Vector3 playerPosition = player.transform.position;
            bool onNavMesh = NavMesh.SamplePosition(playerPosition, out var start, 2.5f, NavMesh.AllAreas);
            LightSwitchInteract nearest = null;
            LightSwitchInteract closestWithPath = null;
            float nearestDistance = float.PositiveInfinity;
            float bestPath = float.PositiveInfinity;
            foreach (var candidate in powerSwitches)
            {
                if (candidate == null || !candidate.isActiveAndEnabled || !candidate.CanCheckPower ||
                    !candidate.TryGetComponent(out GuidanceTarget _) ||
                    !CanEnterSwitchRoom(candidate, playerPosition)) continue;

                Vector3 target = candidate.transform.position;
                float distance = Vector3.Distance(playerPosition, target);
                if (distance < nearestDistance)
                {
                    nearest = candidate;
                    nearestDistance = distance;
                }
                if (!onNavMesh || !NavMesh.SamplePosition(target, out var end, 2.5f, NavMesh.AllAreas) ||
                    !NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, _switchPath) ||
                    _switchPath.status != NavMeshPathStatus.PathComplete) continue;

                float length = Vector3.Distance(end.position, target);
                Vector3 previous = start.position;
                foreach (var corner in _switchPath.corners)
                {
                    length += Vector3.Distance(previous, corner);
                    previous = corner;
                }
                if (length >= bestPath) continue;
                bestPath = length;
                closestWithPath = candidate;
            }
            return closestWithPath != null ? closestWithPath : nearest;
        }

        private bool CanEnterSwitchRoom(LightSwitchInteract lightSwitch, Vector3 playerPosition)
        {
            bool inClassroom = false;
            foreach (var door in _roomDoors)
            {
                if (door == null || !door.IsPrimaryLeaf || !door.BelongsToRoomAt(lightSwitch.transform.position)) continue;
                inClassroom = true;
                if (!door.IsLocked && (door.BelongsToRoomAt(playerPosition) || door.IsOpen || !door.IsBlockedInside))
                    return true;
            }
            return !inClassroom;
        }

        private void RefreshObjective()
        {
            string text = _stage == Stage.CheckLights || _stage == Stage.CheckingDialogue
                ? GameLocalization.Pair("Kiểm tra đèn", "Check the lights")
                : _stage == Stage.Repair
                    ? GameLocalization.Pair("Sửa tủ điện tổng", "Repair the main electrical panel")
                    : null;
            if (_lastObjective == text) return;
            _lastObjective = text;
            hud?.SetPowerOutageObjective(text);
        }

        public void CompleteRepair()
        {
            if (!CanRepair || snatcher.IsKilling) return;
            CompletedDay = _activeDay;
            End();
            PlayerDialogueUI.ShowThought(GameLocalization.Pair("Có điện lại rồi...", "The power's back..."));
        }

        public void Cancel() => End();

        private void End()
        {
            if (_ending) return;
            _ending = true;
            if (_checkedDialogue != null) StopCoroutine(_checkedDialogue);
            _checkedDialogue = null;
            if (IsRunning) _dialogue?.Clear();
            _dialogue = null;
            cabinet?.PauseRepair();
            if (cabinetGuidance != null) cabinetGuidance.SetHighlighted(false);
            if (appearanceSource != null) appearanceSource.Stop();
            snatcher?.EndPowerOutage(this);
            if (_powerWasCut)
            {
                for (int i = 0; i < powerSwitches.Length; i++)
                {
                    var lightSwitch = powerSwitches[i];
                    if (lightSwitch == null) continue;
                    lightSwitch.PowerChecked -= OnPowerChecked;
                    if (lightSwitch.TryGetComponent(out GuidanceTarget target)) target.SetHighlighted(false);
                    lightSwitch.SetPowerCheckAvailable(false);
                    lightSwitch.SetPowerCut(false);
                    lightSwitch.SetLights(_switchStates[i]);
                }
                for (int i = 0; i < fixtureLights.Length; i++)
                    if (fixtureLights[i] != null) fixtureLights[i].enabled = _fixtureStates[i];
            }
            _powerWasCut = false;
            mission?.SetPowerOutageActive(false);
            _stage = Stage.Idle;
            if (Active == this) Active = null;
            shift?.EndEventTimeBudget(this);
            HudVisibility.ShowClock(this);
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
