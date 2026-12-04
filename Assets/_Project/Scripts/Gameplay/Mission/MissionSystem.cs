using NightShiftJanitor.Core;
using UnityEngine;
using System.Collections.Generic;
using System;

namespace NightShiftJanitor.Gameplay
{
    public class MissionSystem : MonoBehaviour
    {
        [SerializeField] private MissionDefinitionSO missionOnDayOne;
        public event Action<MissionObjectiveState> OnObjectiveUpdated;
        public event Action AllObjectivesCompleted;
        public event Action MissionAccepted;
        public event Action StateRestored;
        public bool IsAccepted { get; private set; }
        public bool AreAllObjectivesCompleted => completeReported && !PowerObjectivesSuspended;
        public bool PowerObjectivesSuspended { get; private set; }
        public void SetPowerOutageActive(bool active)
        {
            if (PowerObjectivesSuspended == active) return;
            bool wasComplete = AreAllObjectivesCompleted;
            PowerObjectivesSuspended = active;
            RefreshObjectives();
            StateRestored?.Invoke();
            if (!wasComplete && AreAllObjectivesCompleted) AllObjectivesCompleted?.Invoke();
        }
        public MissionDefinitionSO CurrentMission => missionOnDayOne;
        public IReadOnlyList<MissionObjectiveState> ObjectiveStates => objectiveStates;
        public float NormalizedProgress
        {
            get
            {
                if (!IsAccepted || objectiveStates.Count == 0) return 0f;
                float total = 0f;
                float completed = 0f;
                foreach (MissionObjectiveState state in objectiveStates)
                {
                    if (state?.Defintion == null || state.IsOptional || state.Defintion.TargetAmount <= 0f) continue;
                    total += state.Defintion.TargetAmount;
                    completed += Mathf.Clamp(state.CurrentProgress, 0f, state.Defintion.TargetAmount);
                }
                return total > 0f ? Mathf.Clamp01(completed / total) : 0f;
            }
        }
        private readonly List<MissionObjectiveState> objectiveStates = new List<MissionObjectiveState>();
        private MissionObjectiveState lightObjective;
        private MissionObjectiveState commonAreaLightObjective;
        private bool completeReported; //Set true khi thuc hien het toan bo objectives

        public bool IsObjectiveVisible(MissionObjectiveState state)
        {
            if (state == null || !state.IsActive) return false;
            if (PowerObjectivesSuspended && (state.Defintion.ObjectiveId == ObjectiveId.TurnOffLights ||
                state.Defintion.ObjectiveId == ObjectiveId.TurnOffCommonAreaLights || state.Defintion.ObjectiveId == ObjectiveId.CleanBlood)) return false;
            ObjectiveId[] prerequisites = state.Defintion.ShowAfterObjectivesCompleted;
            if (prerequisites == null) return true;
            foreach (ObjectiveId id in prerequisites)
            {
                MissionObjectiveState prerequisite = objectiveStates.Find(item => item.Defintion.ObjectiveId == id);
                // Side tasks are random and may never appear, so they never hold back the main objectives.
                if (prerequisite != null && prerequisite.IsOptional) continue;
                if (prerequisite == null || !prerequisite.IsCompleted) return false;
            }
            return true;
        }

        private void RefreshObjectives()
        {
            foreach (MissionObjectiveState state in objectiveStates)
                OnObjectiveUpdated?.Invoke(state);
        }

        public void CaptureSaveData(GameplayMissionSaveData data)
        {
            if (data == null) return;
            data.captured = true;
            data.accepted = IsAccepted;
            data.completed = completeReported;
            data.objectives.Clear();
            foreach (MissionObjectiveState state in objectiveStates)
            {
                data.objectives.Add(new MissionObjectiveSaveData
                {
                    objectiveId = (int)state.Defintion.ObjectiveId,
                    progress = state.CurrentProgress,
                    active = state.IsActive
                });
            }
        }

        public bool RestoreSaveData(GameplayMissionSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            IsAccepted = data.accepted;
            bool legacySweep = IsLegacyLightSweepSave(data);
            completeReported = data.completed && !legacySweep;
            foreach (MissionObjectiveState state in objectiveStates)
            {
                MissionObjectiveSaveData saved = data.objectives.Find(item => item != null && item.objectiveId == (int)state.Defintion.ObjectiveId);
                if (saved == null || (state == lightObjective && legacySweep))
                    state.Restore(0f, true);
                else
                    state.Restore(saved.progress, saved.active);
            }
            RefreshObjectives();
            StateRestored?.Invoke();
            return true;
        }

        public bool CanRestoreSaveData(GameplayMissionSaveData data)
        {
            if (data == null || !data.captured || data.objectives == null ||
                (data.objectives.Count != objectiveStates.Count && !IsLegacyLightSweepSave(data)))
                return false;
            bool legacySweep = IsLegacyLightSweepSave(data);
            HashSet<int> ids = new HashSet<int>();
            for (int i = 0; i < data.objectives.Count; i++)
            {
                MissionObjectiveSaveData saved = data.objectives[i];
                if (saved == null || !ids.Add(saved.objectiveId) || float.IsNaN(saved.progress) || float.IsInfinity(saved.progress))
                    return false;
            }
            for (int i = 0; i < objectiveStates.Count; i++)
            {
                MissionObjectiveState state = objectiveStates[i];
                MissionObjectiveSaveData saved = data.objectives.Find(item => item.objectiveId == (int)state.Defintion.ObjectiveId);
                if (legacySweep && state == commonAreaLightObjective && saved == null) continue;
                if (saved == null || saved.progress < 0f ||
                    ((!legacySweep || state != lightObjective) && saved.progress > state.Defintion.TargetAmount) ||
                    (!saved.active && saved.progress > 0f))
                    return false;
            }
            return !data.completed || data.accepted;
        }

        private bool IsLegacyLightSweepSave(GameplayMissionSaveData data) =>
            commonAreaLightObjective != null && data.objectives.Count == objectiveStates.Count - 1 &&
            !data.objectives.Exists(item => item != null && item.objectiveId == (int)ObjectiveId.TurnOffCommonAreaLights);

        private void Awake()
        {
            if (missionOnDayOne != null && missionOnDayOne.objectives != null)
            {
                foreach (MissionObjectiveDefinition objective in missionOnDayOne.objectives)
                {
                    var state = new MissionObjectiveState(CloneObjective(objective));
                    objectiveStates.Add(state);
                    if (objective.ObjectiveId == ObjectiveId.TurnOffLights) lightObjective = state;
                }
            }
        }

        private static MissionObjectiveDefinition CloneObjective(MissionObjectiveDefinition source)
        {
            return new MissionObjectiveDefinition
            {
                ObjectiveId = source.ObjectiveId,
                Description = source.Description,
                TargetAmount = source.TargetAmount,
                displayMode = source.displayMode,
                HiddenUntilActivated = source.HiddenUntilActivated,
                Optional = source.Optional,
                ShowAfterObjectivesCompleted = source.ShowAfterObjectivesCompleted != null
                    ? (ObjectiveId[])source.ShowAfterObjectivesCompleted.Clone()
                    : Array.Empty<ObjectiveId>()
            };
        }

        public bool SetObjectiveTarget(ObjectiveId objectiveId, int targetAmount, string description = null)
        {
            MissionObjectiveState state = objectiveStates.Find(item => item.Defintion.ObjectiveId == objectiveId);
            if (state == null || targetAmount < 1) return false;
            state.Defintion.TargetAmount = targetAmount;
            if (!string.IsNullOrEmpty(description)) state.Defintion.Description = description;
            RefreshObjectives();
            return true;
        }

        /// <summary>
        /// Finishes one active cleanup objective at once (hand-sigil reward). Light objectives are refused: they follow
        /// the switches and could fall back when a light is turned on again.
        /// </summary>
        public bool CompleteObjective(ObjectiveId objectiveId)
        {
            if (!IsAccepted || objectiveId == ObjectiveId.TurnOffLights || objectiveId == ObjectiveId.TurnOffCommonAreaLights)
                return false;
            MissionObjectiveState state = objectiveStates.Find(item => item.Defintion.ObjectiveId == objectiveId);
            if (state == null || !state.IsActive || state.IsCompleted) return false;
            state.Restore(state.Defintion.TargetAmount, true);
            RefreshCompletion();
            RefreshObjectives();
            return true;
        }

        public bool AcceptMission()
        {
            if (missionOnDayOne == null)
            {
                Debug.LogError("MissionSystem is missing a mission definition.", this);
                return false;
            }

            if (IsAccepted) return true;

            IsAccepted = true;
            MissionAccepted?.Invoke();
            return true;
        }

        internal void ConfigureLightSweep(int classroomCount, int commonAreaCount)
        {
            if (lightObjective == null || classroomCount == 0 || commonAreaCount == 0) return;
            lightObjective.Defintion.TargetAmount = classroomCount;
            lightObjective.Defintion.displayMode = ObjectiveDisplayMode.Count;
            commonAreaLightObjective = new MissionObjectiveState(new MissionObjectiveDefinition
            {
                ObjectiveId = ObjectiveId.TurnOffCommonAreaLights,
                TargetAmount = commonAreaCount,
                displayMode = ObjectiveDisplayMode.Count,
                ShowAfterObjectivesCompleted = new[] { ObjectiveId.TurnOffLights }
            });
            objectiveStates.Add(commonAreaLightObjective);
            RefreshObjectives();
        }

        internal void SyncLightsOffProgress(int classroomOff, int commonAreaOff = 0)
        {
            if (!IsAccepted || PowerObjectivesSuspended) return;
            bool changed = SetLightProgress(lightObjective, classroomOff);
            changed |= SetLightProgress(commonAreaLightObjective, commonAreaOff);
            if (!changed) return;
            RefreshCompletion();
            RefreshObjectives();
        }

        private static bool SetLightProgress(MissionObjectiveState objective, int off)
        {
            if (objective == null || !objective.IsActive) return false;
            int progress = Mathf.Clamp(off, 0, objective.Defintion.TargetAmount);
            if (objective.CurrentProgress == progress) return false;
            objective.Restore(progress, true);
            return true;
        }

        internal bool IsLightSweepStage => IsAccepted && IsObjectiveVisible(lightObjective);
        internal bool IsLightSweepPending => IsLightSweepStage &&
            (!lightObjective.IsCompleted || IsCommonAreaSweep);
        internal bool IsCommonAreaSweep => IsLightSweepStage && IsObjectiveVisible(commonAreaLightObjective) &&
            !commonAreaLightObjective.IsCompleted;

        private void OnProgressReported(ObjectiveProgressEvent progressEvent)
        {
            if (!IsAccepted || completeReported) return;

            MissionObjectiveState state =
                objectiveStates.Find(
                    state => state.Defintion.ObjectiveId
                    == progressEvent.ObjectiveId);

            if (state == null || !state.IsActive || (progressEvent.Value > 0f && state.IsCompleted))
            {
                return;
            }

            state.AddProgress(progressEvent.Value);
            RefreshCompletion();
            Debug.Log($"{state.Defintion.ObjectiveId} : {state.CurrentProgress} / {state.Defintion.TargetAmount}");
            RefreshObjectives();
        }

        private void RefreshCompletion()
        {
            bool wasComplete = AreAllObjectivesCompleted;
            completeReported = objectiveStates.Exists(objective => !objective.IsOptional) &&
                objectiveStates.TrueForAll(objective => objective.IsOptional || objective.IsCompleted);
            if (AreAllObjectivesCompleted && !wasComplete) AllObjectivesCompleted?.Invoke();
        }

        private void OnObjectiveActivationRequested(ObjectiveId objectiveId)
        {
            if (!IsAccepted || completeReported || objectiveId == ObjectiveId.None) return;

            MissionObjectiveState state = objectiveStates.Find(
                candidate => candidate.Defintion.ObjectiveId == objectiveId);
            if (state != null && state.Activate())
            {
                OnObjectiveUpdated?.Invoke(state);
            }
        }

        private void OnEnable()
        {
            MissionEvents.ProgressReported += OnProgressReported;
            MissionEvents.ObjectiveActivationRequested += OnObjectiveActivationRequested;
        }

        private void OnDisable()
        {
            MissionEvents.ProgressReported -= OnProgressReported;
            MissionEvents.ObjectiveActivationRequested -= OnObjectiveActivationRequested;
        }
    }
}

