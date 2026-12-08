using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Gameplay.Interactables;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Save
{
    /// <summary>Captures and restores scene-owned state at the save boundary.</summary>
    public sealed class GameplaySaveBridge : MonoBehaviour
    {
        private DayBootstrapper _bootstrapper;
        private PlayerController _player;
        private PlayerMovement _movement;
        private PlayerLook _look;
        private PlayerInteraction _interaction;
        private PlayerEffectManager _effects;
        private StressEffectsController _stressEffects;
        private InventorySystem _inventory;
        private MissionSystem _mission;
        private ShiftTimeManager _clock;
        private ShiftStressProgression _stressProgression;
        private StressSystem _stress;
        private StressSaveBridge _stressSaveBridge;
        private AbnormalEventDirector _abnormalDirector;
        private ItemDataSO[] _itemCatalog;
        private readonly Dictionary<string, GameObject> _sceneObjects = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, LightSwitchInteract> _switches = new Dictionary<string, LightSwitchInteract>(StringComparer.Ordinal);
        private readonly Dictionary<string, BleedingFloorStain> _stains = new Dictionary<string, BleedingFloorStain>(StringComparer.Ordinal);
        private readonly Dictionary<string, Elevator> _elevators = new Dictionary<string, Elevator>(StringComparer.Ordinal);
        private readonly Dictionary<string, ElevatorTeleporter> _teleporters = new Dictionary<string, ElevatorTeleporter>(StringComparer.Ordinal);
        private readonly Dictionary<string, SmillyFirstEntryEncounter> _smillyEncounters = new Dictionary<string, SmillyFirstEntryEncounter>(StringComparer.Ordinal);
        private readonly Dictionary<string, MarceLittleGame> _marceGames = new Dictionary<string, MarceLittleGame>(StringComparer.Ordinal);
        private string _scenePath;
        private bool _progressRecordingSuppressed;

        public void Initialize(DayBootstrapper bootstrapper)
        {
            _bootstrapper = bootstrapper;
            _player = FindAnyObjectByType<PlayerController>();
            _movement = _player != null ? _player.GetComponent<PlayerMovement>() : null;
            _look = _player != null ? _player.GetComponent<PlayerLook>() : null;
            _interaction = _player != null ? _player.GetComponent<PlayerInteraction>() : null;
            _effects = _player != null ? _player.GetComponent<PlayerEffectManager>() : null;
            _stressEffects = FindAnyObjectByType<StressEffectsController>();
            _inventory = FindAnyObjectByType<InventorySystem>();
            _mission = FindAnyObjectByType<MissionSystem>();
            _clock = FindAnyObjectByType<ShiftTimeManager>();
            _stressProgression = FindAnyObjectByType<ShiftStressProgression>();
            _stress = FindAnyObjectByType<StressSystem>();
            _stressSaveBridge = FindAnyObjectByType<StressSaveBridge>();
            _abnormalDirector = FindAnyObjectByType<AbnormalEventDirector>();
            _itemCatalog = Resources.FindObjectsOfTypeAll<ItemDataSO>();
            _scenePath = SceneManager.GetActiveScene().path;
            CacheSceneObjects();
            SubscribeMissionProgress();
            if (_bootstrapper != null) _bootstrapper.GameplaySessionStarted += OnGameplaySessionStarted;
        }

        private void OnDisable()
        {
            UnsubscribeMissionProgress();
            if (_bootstrapper != null) _bootstrapper.GameplaySessionStarted -= OnGameplaySessionStarted;
        }

        private void OnEnable()
        {
            SubscribeMissionProgress();
            if (_bootstrapper != null) _bootstrapper.GameplaySessionStarted += OnGameplaySessionStarted;
        }

        private void OnDestroy()
        {
            UnsubscribeMissionProgress();
            if (_bootstrapper != null) _bootstrapper.GameplaySessionStarted -= OnGameplaySessionStarted;
        }

        private void SubscribeMissionProgress()
        {
            if (_mission == null) return;
            _mission.MissionAccepted -= OnMissionProgressChanged;
            _mission.OnObjectiveUpdated -= OnObjectiveProgressChanged;
            _mission.StateRestored -= OnMissionProgressChanged;
            _mission.MissionAccepted += OnMissionProgressChanged;
            _mission.OnObjectiveUpdated += OnObjectiveProgressChanged;
            _mission.StateRestored += OnMissionProgressChanged;
        }

        private void UnsubscribeMissionProgress()
        {
            if (_mission == null) return;
            _mission.MissionAccepted -= OnMissionProgressChanged;
            _mission.OnObjectiveUpdated -= OnObjectiveProgressChanged;
            _mission.StateRestored -= OnMissionProgressChanged;
        }

        private void OnMissionProgressChanged() => RecordCurrentDayProgress();
        private void OnObjectiveProgressChanged(MissionObjectiveState _) => RecordCurrentDayProgress();
        private void OnGameplaySessionStarted() => RecordCurrentDayProgress();

        public void RecordCurrentDayProgress()
        {
            if (_progressRecordingSuppressed || _mission == null || !_mission.IsAccepted ||
                _bootstrapper == null || !_bootstrapper.IsGameplayActive || PlayerDataManager.Instance == null ||
                PlayerDataManager.Instance.IsRestorePending) return;
            RunSaveData run = PlayerDataManager.Instance.Data?.run;
            RecordCurrentDayProgress(run);
        }

        private void RecordCurrentDayProgress(RunSaveData run)
        {
            if (run == null || run.dailyMissionProgress == null || run.dailyMissionProgress.Length != 5 ||
                _mission == null || !_mission.IsAccepted || _bootstrapper == null) return;
            int dayIndex = Mathf.Clamp(_bootstrapper.CurrentDay - 1, 0, 4);
            run.dailyMissionProgress[dayIndex] = _mission.NormalizedProgress;
        }

        public float CampaignProgressPercent
        {
            get
            {
                RunSaveData run = PlayerDataManager.Instance?.Data?.run;
                if (run?.dailyMissionProgress == null) return 0f;
                float sum = 0f;
                for (int i = 0; i < Mathf.Min(5, run.dailyMissionProgress.Length); i++)
                    if (!float.IsNaN(run.dailyMissionProgress[i]) && !float.IsInfinity(run.dailyMissionProgress[i]))
                        sum += Mathf.Clamp01(run.dailyMissionProgress[i]);
                return Mathf.Clamp(sum * 20f, 0f, 100f);
            }
        }

        public bool CanSave(out string reason)
        {
            reason = null;
            if (_bootstrapper == null || !_bootstrapper.IsGameplayActive)
                reason = "Saving is only available during gameplay.";
            else if (FindAnyObjectByType<NightShiftJanitor.Gameplay.CampusArrivalCutscene>()?.IsPlaying == true)
                reason = "Wait for the arrival cutscene to finish before saving.";
            else if (_clock == null || (_clock.CurrentPhase != ShiftPhase.PREPARING && _clock.CurrentPhase != ShiftPhase.IN_PROGRESS))
                reason = "Saving is unavailable during this shift transition.";
            else if (FindAnyObjectByType<DayTransitionController>()?.IsTransitioning == true)
                reason = "The next day is loading. Wait for the transition to finish.";
            else if (ElevatorRideInProgress())
                reason = "Wait for the elevator to reach its destination before saving.";
            else if (_stressEffects != null && (_stressEffects.IsFaintSequenceStarted || _stressEffects.IsGameOverVisible))
                reason = "Saving is unavailable during a faint or Game Over sequence.";
            else if (FindAnyObjectByType<RushJumpscareOverlay>()?.IsPlaying == true)
                reason = "Saving is unavailable during a jumpscare.";
            else if (FindAnyObjectByType<SmillyFirstEntryEncounter>()?.IsLightScareActive == true)
                reason = "Saving is unavailable during Smilly's light scare.";
            else if (FindAnyObjectByType<SmillyChaseEncounter>()?.BlocksSave == true)
                reason = "Saving is unavailable during a chase.";
            else if (FindAnyObjectByType<MarceClassroomEncounter>()?.IsTheftBlackoutActive == true)
                reason = "Wait for the lights to return before saving.";
            else if (FindAnyObjectByType<MarceClassroomEncounter>()?.BlocksSave == true)
                reason = "Finish Marce's conversation or departure before saving.";
            else if (_abnormalDirector != null && !_abnormalDirector.IsStableForSaveForDay(
                PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data.run.currentDay : 1))
                reason = "Saving is unavailable while an abnormal event is active or resetting.";
            else if (FindAnyObjectByType<DeferredJumpscareInteractable>() is DeferredJumpscareInteractable deferred && deferred.IsBusy)
                reason = "Saving is unavailable while an interaction is resolving.";
            else if (_interaction != null && _interaction.IsInteractionInProgress)
                reason = "Finish or cancel the current interaction before saving.";
            else if (!HasRequiredSystems())
                reason = "A gameplay system required for a complete save is unavailable.";
            else if (!ValidateSceneIdentity(out reason))
                return false;

            return string.IsNullOrEmpty(reason);
        }

        private bool ElevatorRideInProgress()
        {
            foreach (ElevatorTeleporter teleporter in _teleporters.Values)
                if (teleporter != null && (teleporter.DoorController?.IsRideReserved == true||teleporter.ServiceState?.IsBusy==true)) return true;
            return false;
        }

        public bool TryCapture(PlayerSaveData data, out string error)
        {
            if (data == null || data.gameplay == null || data.stress == null)
            {
                error = "The save data is not initialized.";
                return false;
            }
            if (!CanSave(out error)) return false;
            RecordCurrentDayProgress();
            RecordCurrentDayProgress(data.run);

            PlayerRuntimeSaveData player = data.gameplay.player;
            player.captured = true;
            player.position = _player.transform.position;
            player.rotation = _player.transform.rotation;
            player.cameraPitch = _look.CameraPitch;
            player.motorVelocity = _movement.CurrentVelocity;
            player.hidingInClassroom = FindAnyObjectByType<SmillyChaseEncounter>()?.IsHidingInClassroom == true;
            _clock.CaptureState(data.gameplay.clock);
            _inventory.CaptureSaveData(data.gameplay.inventory);
            _mission.CaptureSaveData(data.gameplay.mission);
            _effects.CaptureSaveData(data.gameplay.effects);
            _stress.CaptureSaveData(data.stress);
            _stressProgression.CaptureSaveData(data.stress);
            if (!_abnormalDirector.TryCaptureSaveData(data.gameplay.abnormal, data.run.currentDay, out error)) return false;
            if (!CaptureWorld(data.gameplay.world, out error)) return false;

            data.gameplay.hasResumeState = player.captured && data.gameplay.clock.captured &&
                data.gameplay.inventory.captured && data.gameplay.mission.captured &&
                data.gameplay.effects.captured && data.gameplay.abnormal.captured && data.gameplay.world.captured;
            if (!data.gameplay.hasResumeState)
            {
                error = "A required gameplay system did not provide a complete snapshot.";
                return false;
            }
            error = null;
            return true;
        }

        public bool TryRestore(PlayerSaveData data, out string error)
        {
            if (!ValidateSnapshot(data, out error)) return false;

            _progressRecordingSuppressed = true;
            _stressSaveBridge?.SetSynchronizationSuspended(true);
            try
            {
                return TryRestoreValidated(data, out error);
            }
            finally
            {
                _stressSaveBridge?.SetSynchronizationSuspended(false);
                _progressRecordingSuppressed = false;
            }
        }

        private bool TryRestoreValidated(PlayerSaveData data, out string error)
        {

            GameplaySaveData gameplay = data.gameplay;
            if (!_clock.RestoreState(gameplay.clock))
            {
                error = "The saved shift clock could not be restored.";
                return false;
            }
            if (!RestoreWorld(gameplay.world, out error)) return false;
            if (!_mission.RestoreSaveData(gameplay.mission))
            {
                error = "The mission system rejected the saved state.";
                return false;
            }

            CharacterController controller = _player.GetComponent<CharacterController>();
            bool wasEnabled = controller != null && controller.enabled;
            if (controller != null) controller.enabled = false;
            _player.transform.SetPositionAndRotation(gameplay.player.position, gameplay.player.rotation);
            if (controller != null) controller.enabled = wasEnabled;
            _movement.RestoreVelocity(gameplay.player.motorVelocity);
            _look.RestoreCameraPitch(gameplay.player.cameraPitch);
            Physics.SyncTransforms();
            if (!_inventory.RestoreSaveData(gameplay.inventory, _itemCatalog) ||
                !_effects.RestoreSaveData(gameplay.effects) || !_stress.RestoreSaveData(data.stress) ||
                !_stressProgression.RestoreSaveData(data.stress))
            {
                error = "A gameplay system rejected the saved state.";
                return false;
            }
            if (!_abnormalDirector.RestoreSaveData(gameplay.abnormal, data.run.currentDay))
            {
                error = "The abnormal-event scheduler rejected the saved state.";
                return false;
            }
            if (gameplay.player.hidingInClassroom)
                FindAnyObjectByType<SmillyChaseEncounter>()?.RestoreHidingSpot();
            foreach(var saved in gameplay.world.teleporters)
                if(!saved.hasCabinState&&_teleporters.TryGetValue(saved.stableId,out var stop))stop.ServiceState?.InferLegacyOccupiedStop();
            error = null;
            return true;
        }

        public void ResetForNewGame()
        {
            foreach(var service in FindObjectsByType<ElevatorServiceState>(FindObjectsSortMode.None))service.ResetToHome();
            FindAnyObjectByType<SnatcherPowerOutage>()?.RestoreCompletedDay(0);
            _progressRecordingSuppressed = true;
            RunSaveData newGameRun = PlayerDataManager.Instance?.Data?.run;
            if (newGameRun?.dailyMissionProgress != null)
                Array.Clear(newGameRun.dailyMissionProgress, 0, newGameRun.dailyMissionProgress.Length);
            _progressRecordingSuppressed = false;
            PersistentWorldObject.ClearRemovedIds();
            foreach (LightSwitchInteract lightSwitch in FindSceneObjects<LightSwitchInteract>())
                lightSwitch.ResetToAuthoredState();
            foreach (SmillyFirstEntryEncounter encounter in FindSceneObjects<SmillyFirstEntryEncounter>())
                encounter.ResetEncounter();
            foreach (MarceLittleGame encounter in FindSceneObjects<MarceLittleGame>())
                encounter.ResetEncounter();
            foreach (SmillyChaseEncounter encounter in FindSceneObjects<SmillyChaseEncounter>())
                encounter.ResetEncounter();
            foreach (WorldItemPickup pickup in FindSceneObjects<WorldItemPickup>())
            {
                if (!string.IsNullOrEmpty(pickup.RuntimeSaveId)) Destroy(pickup.PersistenceRoot);
            }
        }

        private bool HasRequiredSystems()
        {
            return _player != null && _movement != null && _look != null && _inventory != null && _mission != null &&
                   _clock != null && _effects != null && _stress != null && _stressProgression != null &&
                   _abnormalDirector != null;
        }

        private bool ValidateSnapshot(PlayerSaveData data, out string error)
        {
            error = "The save is missing required gameplay state.";
            if (data == null || data.gameplay == null || !data.gameplay.hasResumeState || data.stress == null ||
                data.gameplay.player == null || !data.gameplay.player.captured ||
                data.gameplay.clock == null || data.gameplay.inventory == null || data.gameplay.mission == null ||
                data.run == null || data.gameplay.effects == null || data.gameplay.abnormal == null || data.gameplay.world == null)
                return false;
            if (!HasRequiredSystems())
            {
                error = "A gameplay system required to restore this save is unavailable.";
                return false;
            }
            PlayerRuntimeSaveData player = data.gameplay.player;
            if (!IsFinite(player.position) || !IsFinite(player.motorVelocity) || !IsFinite(player.rotation) ||
                !IsFinite(player.cameraPitch) || QuaternionMagnitudeSquared(player.rotation) < 0.0001f ||
                !_clock.CanRestoreState(data.gameplay.clock) ||
                !_inventory.CanRestoreSaveData(data.gameplay.inventory, _itemCatalog) ||
                !_mission.CanRestoreSaveData(data.gameplay.mission) ||
                !_effects.CanRestoreSaveData(data.gameplay.effects) ||
                !_abnormalDirector.CanRestoreSaveData(data.gameplay.abnormal, data.run.currentDay, out error) ||
                !_stress.CanRestoreSaveData(data.stress) || !_stressProgression.CanRestoreSaveData(data.stress) ||
                !ValidateWorld(data.gameplay.world, out error))
            {
                if (string.IsNullOrEmpty(error)) error = "The saved gameplay state is invalid or does not match this scene.";
                return false;
            }
            error = null;
            return true;
        }

        private bool CaptureWorld(GameplayWorldSaveData data, out string error)
        {
            data.snatcherPowerOutageCompletedDay = FindAnyObjectByType<SnatcherPowerOutage>()?.CompletedDay ?? 0;
            var cart = FindFirstObjectByType<PushableCart>();
            data.cartCaptured = cart != null;
            data.cartLayoutVersion = 3;
            if (cart != null) { data.cartPosition = cart.transform.position; data.cartRotation = cart.transform.rotation; }
            var guidance = FindFirstObjectByType<DayGuidance>();
            data.guidanceStage = guidance != null ? guidance.Stage : 1;
            data.captured = false;
            data.removedObjectIds.Clear();
            data.lightSwitches.Clear();
            data.runtimeItems.Clear();
            data.stains.Clear();
            data.elevators.Clear();
            data.teleporters.Clear();
            data.smillyEncounters ??= new List<SmillyEncounterSaveData>();
            data.smillyEncounters.Clear();
            foreach (SmillyFirstEntryEncounter encounter in _smillyEncounters.Values)
                if (encounter != null) data.smillyEncounters.Add(encounter.CaptureSaveData());
            data.marceGames ??= new List<MarceGameSaveData>();
            data.marceGames.Clear();
            foreach (MarceLittleGame encounter in _marceGames.Values)
                if (encounter != null) data.marceGames.Add(encounter.CaptureSaveData());
            data.removedObjectIds.AddRange(PersistentWorldObject.CaptureRemovedIds());

            foreach (KeyValuePair<string, LightSwitchInteract> pair in _switches)
            {
                if (pair.Value != null)
                    data.lightSwitches.Add(new WorldSwitchSaveData { stableId = pair.Key, lightsOn = pair.Value.SwitchOn });
            }
            foreach (KeyValuePair<string, BleedingFloorStain> pair in _stains)
            {
                if (pair.Value != null)
                {
                    BleedingStainSaveData stain = new BleedingStainSaveData();
                    pair.Value.CaptureSaveData(stain);
                    data.stains.Add(stain);
                }
            }
            foreach (KeyValuePair<string, Elevator> pair in _elevators)
            {
                if (pair.Value != null)
                {
                    ElevatorSaveData elevator = new ElevatorSaveData();
                    pair.Value.CaptureSaveData(elevator);
                    data.elevators.Add(elevator);
                }
            }
            foreach (KeyValuePair<string, ElevatorTeleporter> pair in _teleporters)
            {
                if (pair.Value != null)
                {
                    ElevatorTeleporterSaveData teleporter = new ElevatorTeleporterSaveData();
                    pair.Value.CaptureSaveData(teleporter);
                    data.teleporters.Add(teleporter);
                }
            }

            HashSet<string> runtimeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (WorldItemPickup pickup in FindSceneObjects<WorldItemPickup>())
            {
                if (string.IsNullOrWhiteSpace(pickup.RuntimeSaveId)) continue;
                if (!runtimeIds.Add(pickup.RuntimeSaveId))
                {
                    error = "Duplicate runtime world item identity detected.";
                    return false;
                }
                Rigidbody body = pickup.PersistenceRoot.GetComponent<Rigidbody>();
                data.runtimeItems.Add(new RuntimeWorldItemSaveData
                {
                    runtimeId = pickup.RuntimeSaveId,
                    cartSocketName = pickup.GetComponentInParent<CartToolSlot>()?.name,
                    itemId = pickup.ItemData != null ? pickup.ItemData.ItemId : string.Empty,
                    position = pickup.PersistenceRoot.transform.position,
                    rotation = pickup.PersistenceRoot.transform.rotation,
                    velocity = body != null ? body.linearVelocity : Vector3.zero
                });
            }
            data.captured = true;
            error = null;
            return true;
        }

        private bool ValidateWorld(GameplayWorldSaveData data, out string error)
        {
            error = "The saved world state does not match this scene.";
            if (data == null || !data.captured || data.removedObjectIds == null || data.lightSwitches == null || data.runtimeItems == null)
                return false;
            if (data.cartCaptured && (!IsFinite(data.cartPosition) || !IsFinite(data.cartRotation) ||
                QuaternionMagnitudeSquared(data.cartRotation) < 0.0001f || data.guidanceStage < 1 || data.guidanceStage > DayGuidance.LightSwitchStage))
                return false;

            HashSet<string> removed = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in data.removedObjectIds)
            {
                if (string.IsNullOrWhiteSpace(id) || !removed.Add(id)) return false;
                if (!id.StartsWith("r:", StringComparison.Ordinal) && !_sceneObjects.ContainsKey(id)) return false;
            }

            if (data.lightSwitches.Count != _switches.Count) return false;
            HashSet<string> switchIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (WorldSwitchSaveData item in data.lightSwitches)
                if (item == null || string.IsNullOrWhiteSpace(item.stableId) || !switchIds.Add(item.stableId) || !_switches.ContainsKey(item.stableId)) return false;

            // Saves created before this encounter was added have no entries. Entries for encounters that
            // were later removed from the scene (the first-entry Smilly) are ignored.
            if (data.smillyEncounters != null && data.smillyEncounters.Count > 0)
            {
                HashSet<string> encounterIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (SmillyEncounterSaveData item in data.smillyEncounters)
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.encounterId) || !encounterIds.Add(item.encounterId))
                        return false;
                    if (_smillyEncounters.TryGetValue(item.encounterId, out SmillyFirstEntryEncounter encounter) &&
                        !encounter.CanRestoreSaveData(item)) return false;
                }
                foreach (string sceneEncounterId in _smillyEncounters.Keys)
                    if (!encounterIds.Contains(sceneEncounterId)) return false;
            }

            if (data.stains == null || data.stains.Count != _stains.Count) return false;
            if (data.marceGames != null && data.marceGames.Count > 0)
            {
                if (data.marceGames.Count != _marceGames.Count) return false;
                var marceIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (MarceGameSaveData saved in data.marceGames)
                    if (saved == null || string.IsNullOrWhiteSpace(saved.encounterId) || !marceIds.Add(saved.encounterId) ||
                        !_marceGames.TryGetValue(saved.encounterId, out MarceLittleGame encounter) ||
                        !encounter.CanRestoreSaveData(saved)) return false;
            }
            HashSet<string> stainIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (BleedingStainSaveData item in data.stains)
                if (item == null || !stainIds.Add(item.stableId) || !_stains.TryGetValue(item.stableId, out BleedingFloorStain stain) || !stain.CanRestoreSaveData(item)) return false;

            if (data.elevators == null || data.elevators.Count != _elevators.Count) return false;
            HashSet<string> elevatorIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (ElevatorSaveData item in data.elevators)
                if (item == null || !elevatorIds.Add(item.stableId) || !_elevators.TryGetValue(item.stableId, out Elevator elevator) || !elevator.CanRestoreSaveData(item)) return false;

            if (data.teleporters == null || data.teleporters.Count != _teleporters.Count) return false;
            HashSet<string> teleporterIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (ElevatorTeleporterSaveData item in data.teleporters)
                if (item == null || !teleporterIds.Add(item.stableId) || !_teleporters.TryGetValue(item.stableId, out ElevatorTeleporter teleporter) || !teleporter.CanRestoreSaveData(item)) return false;

            HashSet<string> runtimeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (RuntimeWorldItemSaveData item in data.runtimeItems)
            {
                ItemDataSO itemData = ResolveItem(item != null ? item.itemId : null);
                if (item == null || string.IsNullOrWhiteSpace(item.runtimeId) || !runtimeIds.Add(item.runtimeId) ||
                    string.IsNullOrWhiteSpace(item.itemId) || itemData == null || itemData.WorldPrefab == null ||
                    itemData.WorldPrefab.GetComponentInChildren<WorldItemPickup>(true) == null ||
                    !IsFinite(item.position) || !IsFinite(item.rotation) || QuaternionMagnitudeSquared(item.rotation) < 0.0001f || !IsFinite(item.velocity) ||
                    removed.Contains("r:" + item.runtimeId)) return false;
            }
            error = null;
            return true;
        }

        private bool RestoreWorld(GameplayWorldSaveData data, out string error)
        {
            FindAnyObjectByType<SnatcherPowerOutage>()?.RestoreCompletedDay(data.snatcherPowerOutageCompletedDay);
            var cart = FindFirstObjectByType<PushableCart>();
            // Old saves put the cart at the campus entrance or the unused floor copy.
            // Keep the authored staging on the playable floor when importing them.
            bool legacyCampusCart = data.cartLayoutVersion < 3 && cart != null &&
                cart.transform.position.x < -500f && (data.cartPosition.x > -500f || data.cartPosition.x < -630f ||
                    Vector3.Distance(data.cartPosition,new Vector3(-600.5f,4.43f,-201.3f))<.5f);
            if (data.cartCaptured && cart != null && !legacyCampusCart)
            {
                cart.Release();
                cart.transform.SetPositionAndRotation(data.cartPosition, data.cartRotation);
                var body = cart.GetComponent<Rigidbody>();
                body.position = data.cartPosition; body.rotation = data.cartRotation;
            }
            var guidance = FindFirstObjectByType<DayGuidance>();
            if (guidance != null) guidance.RestoreStage(data.guidanceStage);
            if (!PersistentWorldObject.RestoreRemovedIds(data.removedObjectIds))
            {
                error = "The saved world removal ledger is invalid.";
                return false;
            }
            foreach (KeyValuePair<string, GameObject> pair in _sceneObjects)
            {
                if (pair.Value != null && PersistentWorldObject.IsRemoved(pair.Key))
                    pair.Value.SetActive(false);
            }
            foreach (WorldSwitchSaveData saved in data.lightSwitches)
                _switches[saved.stableId].SetLights(saved.lightsOn);
            foreach (SmillyFirstEntryEncounter encounter in _smillyEncounters.Values)
                encounter.ResetEncounter();
            if (data.smillyEncounters != null)
                foreach (SmillyEncounterSaveData saved in data.smillyEncounters)
                    if (_smillyEncounters.TryGetValue(saved.encounterId, out SmillyFirstEntryEncounter encounter) &&
                        !encounter.RestoreSaveData(saved))
                    {
                        error = "The Smilly classroom encounter could not be restored.";
                        return false;
                    }
            foreach (MarceLittleGame encounter in _marceGames.Values) encounter.ResetEncounter();
            if (data.marceGames != null)
                foreach (MarceGameSaveData saved in data.marceGames)
                    if (!_marceGames[saved.encounterId].RestoreSaveData(saved))
                    {
                        error = "The Marce classroom game could not be restored.";
                        return false;
                    }
            foreach (BleedingStainSaveData saved in data.stains)
                if (!_stains[saved.stableId].RestoreSaveData(saved))
                {
                    error = "A bleeding stain could not be restored.";
                    return false;
                }
            foreach (ElevatorSaveData saved in data.elevators)
                if (!_elevators[saved.stableId].RestoreSaveData(saved))
                {
                    error = "An elevator state could not be restored.";
                    return false;
                }
            foreach (ElevatorTeleporterSaveData saved in data.teleporters)
                if (!_teleporters[saved.stableId].RestoreSaveData(saved))
                {
                    error = "An elevator cooldown could not be restored.";
                    return false;
                }

            Dictionary<string, WorldItemPickup> existing = new Dictionary<string, WorldItemPickup>(StringComparer.Ordinal);
            foreach (WorldItemPickup pickup in FindSceneObjects<WorldItemPickup>())
            {
                if (string.IsNullOrEmpty(pickup.RuntimeSaveId)) continue;
                existing[pickup.RuntimeSaveId] = pickup;
            }
            HashSet<string> wanted = new HashSet<string>(StringComparer.Ordinal);
            foreach (RuntimeWorldItemSaveData saved in data.runtimeItems) wanted.Add(saved.runtimeId);

            foreach (KeyValuePair<string, WorldItemPickup> pair in existing)
            {
                if (!wanted.Contains(pair.Key) && pair.Value != null)
                    Destroy(pair.Value.PersistenceRoot);
            }
            foreach (RuntimeWorldItemSaveData saved in data.runtimeItems)
            {
                WorldItemPickup pickup;
                if (existing.TryGetValue(saved.runtimeId, out pickup) && pickup != null)
                {
                    ApplyRuntimeItemPose(pickup, saved);
                    continue;
                }
                ItemDataSO itemData = ResolveItem(saved.itemId);
                GameObject root = Instantiate(itemData.WorldPrefab, saved.position, saved.rotation);
                pickup = root.GetComponentInChildren<WorldItemPickup>(true);
                if (pickup == null)
                {
                    Destroy(root);
                    error = "A saved dropped item has no WorldItemPickup component.";
                    return false;
                }
                pickup.AssignRuntimeSaveId(saved.runtimeId);
                pickup.SetPickupRoot(root);
                ApplyRuntimeItemPose(pickup, saved);
            }
            Physics.SyncTransforms();
            foreach (ElevatorTeleporter teleporter in _teleporters.Values)
                if (teleporter != null) teleporter.RefreshOccupantsAfterRestore();
            error = null;
            return true;
        }

        private static void ApplyRuntimeItemPose(WorldItemPickup pickup, RuntimeWorldItemSaveData saved)
        {
            GameObject root = pickup.PersistenceRoot;
            if (!root.activeSelf) root.SetActive(true);
            root.transform.SetPositionAndRotation(saved.position, saved.rotation);
            if (!string.IsNullOrEmpty(saved.cartSocketName))
                foreach (var slot in FindObjectsByType<CartToolSlot>(FindObjectsSortMode.None))
                    if (slot.name == saved.cartSocketName) { slot.BindStoredTool(root); break; }
            Rigidbody body = root.GetComponent<Rigidbody>();
            if (body != null) body.linearVelocity = saved.velocity;
        }

        private void CacheSceneObjects()
        {
            _sceneObjects.Clear();
            _switches.Clear();
            _smillyEncounters.Clear();
            _marceGames.Clear();
            foreach (MarceLittleGame encounter in FindSceneObjects<MarceLittleGame>())
                _marceGames[encounter.EncounterId] = encounter;
            foreach (SmillyFirstEntryEncounter encounter in FindSceneObjects<SmillyFirstEntryEncounter>())
                _smillyEncounters[encounter.EncounterId] = encounter;
            foreach (WorldItemPickup pickup in FindSceneObjects<WorldItemPickup>())
                RegisterSceneObject(pickup.PersistenceRoot);
            foreach (TaskInteractable task in FindSceneObjects<TaskInteractable>())
                RegisterSceneObject(task.gameObject);
            foreach (LightSwitchInteract lightSwitch in FindSceneObjects<LightSwitchInteract>())
            {
                PersistentWorldObject identity = RegisterSceneObject(lightSwitch.gameObject);
                if (identity != null) _switches[identity.StableId] = lightSwitch;
            }
            foreach (BleedingFloorStain stain in FindSceneObjects<BleedingFloorStain>())
            {
                PersistentWorldObject identity = RegisterSceneObject(stain.gameObject);
                if (identity != null) _stains[identity.StableId] = stain;
            }
            foreach (Elevator elevator in FindSceneObjects<Elevator>())
            {
                PersistentWorldObject identity = RegisterSceneObject(elevator.gameObject);
                if (identity != null) _elevators[identity.StableId] = elevator;
            }
            foreach (ElevatorTeleporter teleporter in FindSceneObjects<ElevatorTeleporter>())
            {
                PersistentWorldObject identity = RegisterSceneObject(teleporter.gameObject);
                if (identity != null) _teleporters[identity.StableId] = teleporter;
            }
        }

        private PersistentWorldObject RegisterSceneObject(GameObject target)
        {
            PersistentWorldObject identity = PersistentWorldObject.EnsureIdentity(target);
            if (identity == null || identity.IsRuntimeObject) return identity;
            if (_sceneObjects.TryGetValue(identity.StableId, out GameObject previous) && previous != target)
                Debug.LogError($"Duplicate persistent world identity '{identity.StableId}'.", target);
            else _sceneObjects[identity.StableId] = target;
            return identity;
        }

        private bool ValidateSceneIdentity(out string error)
        {
            if (_scenePath != SceneManager.GetActiveScene().path)
            {
                error = "The save bridge is bound to a different scene.";
                return false;
            }
            // One id per object: an object with several saved parts (a blood stain that is also a task) is one owner.
            var ids = new Dictionary<string, UnityEngine.Object>(StringComparer.Ordinal);
            foreach (MarceLittleGame encounter in FindSceneObjects<MarceLittleGame>())
                if (!Claim(ids, encounter.EncounterId, encounter))
                {
                    error = "Duplicate or missing Marce encounter identity detected.";
                    return false;
                }
            foreach (SmillyFirstEntryEncounter encounter in FindSceneObjects<SmillyFirstEntryEncounter>())
                if (!Claim(ids, encounter.EncounterId, encounter))
                {
                    error = "Duplicate or missing Smilly encounter identity detected.";
                    return false;
                }
            foreach (WorldItemPickup pickup in FindSceneObjects<WorldItemPickup>())
            {
                if (!string.IsNullOrEmpty(pickup.RuntimeSaveId)) continue;
                if (!Claim(ids, pickup.PersistentId, pickup.PersistenceRoot)) return Duplicate(pickup.PersistentId, pickup, out error);
            }
            foreach (TaskInteractable task in FindSceneObjects<TaskInteractable>())
            {
                string id = PersistentWorldObject.EnsureIdentity(task.gameObject).StableId;
                if (!Claim(ids, id, task.gameObject)) return Duplicate(id, task, out error);
            }
            foreach (LightSwitchInteract lightSwitch in FindSceneObjects<LightSwitchInteract>())
                if (!Claim(ids, lightSwitch.PersistentId, lightSwitch.gameObject)) return Duplicate(lightSwitch.PersistentId, lightSwitch, out error);
            foreach (BleedingFloorStain stain in FindSceneObjects<BleedingFloorStain>())
            {
                string id = PersistentWorldObject.EnsureIdentity(stain.gameObject).StableId;
                if (!Claim(ids, id, stain.gameObject)) return Duplicate(id, stain, out error);
            }
            foreach (Elevator elevator in FindSceneObjects<Elevator>())
                if (!Claim(ids, elevator.PersistentId, elevator.gameObject)) return Duplicate(elevator.PersistentId, elevator, out error);
            foreach (ElevatorTeleporter teleporter in FindSceneObjects<ElevatorTeleporter>())
                if (!Claim(ids, teleporter.PersistentId, teleporter.gameObject)) return Duplicate(teleporter.PersistentId, teleporter, out error);
            foreach (AbnormalEvent abnormalEvent in FindSceneObjects<AbnormalEvent>())
                if (!Claim(ids, abnormalEvent.StableSaveId, abnormalEvent.gameObject))
                {
                    Debug.LogWarning($"[Save] Two abnormal events share the save id '{abnormalEvent.StableSaveId}'.", abnormalEvent);
                    error = "Duplicate abnormal-event save identity detected.";
                    return false;
                }
            error = null;
            return true;
        }

        /// <summary>Takes <paramref name="id"/> for <paramref name="owner"/>; false when empty or another owner has it.</summary>
        private static bool Claim(Dictionary<string, UnityEngine.Object> ids, string id, UnityEngine.Object owner)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            if (ids.TryGetValue(id, out UnityEngine.Object existing)) return existing == owner;
            ids[id] = owner;
            return true;
        }

        /// <summary>Names the clash in the Console (for whoever fixes the scene); the player only sees that saving is off.</summary>
        private static bool Duplicate(string id, Component second, out string error)
        {
            Debug.LogWarning($"[Save] Two objects share the save id '{id}' (one of them: {second.name}).", second);
            error = "Duplicate persistent world identity detected.";
            return false;
        }

        private ItemDataSO ResolveItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId) || _itemCatalog == null) return null;
            ItemDataSO match = null;
            foreach (ItemDataSO item in _itemCatalog)
            {
                if (item == null || !string.Equals(item.ItemId, itemId, StringComparison.Ordinal)) continue;
                if (match != null && match != item) return null;
                match = item;
            }
            return match;
        }

        private T[] FindSceneObjects<T>() where T : Component
        {
            List<T> result = new List<T>();
            Scene scene = SceneManager.GetActiveScene();
            foreach (T item in FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (item != null && item.gameObject.scene == scene) result.Add(item);
            return result.ToArray();
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(Quaternion value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        private static float QuaternionMagnitudeSquared(Quaternion value) => value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
    }
}
