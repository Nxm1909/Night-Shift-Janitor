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
        public bool IsAccepted { get; private set; }
        public MissionDefinitionSO CurrentMission => missionOnDayOne;
        public IReadOnlyList<MissionObjectiveState> ObjectiveStates => objectiveStates;
        private readonly List<MissionObjectiveState> objectiveStates = new List<MissionObjectiveState>();
        private bool completeReported; //Set true khi thuc hien het toan bo objectives

        private void Awake()
        {
            if (missionOnDayOne != null)
            {
                foreach(MissionObjectiveDefinition objective in missionOnDayOne.objectives)
                {
                    //Init state of objectives
                    objectiveStates.Add(new MissionObjectiveState(objective));
                }
            }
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

        private void OnProgressReported(ObjectiveProgressEvent progressEvent)
        {
            if (!IsAccepted) return;

            MissionObjectiveState state =
                objectiveStates.Find(
                    state => state.Defintion.ObjectiveId
                    == progressEvent.ObjectiveId);

            if (state == null || state.IsCompleted)
            {
                return;
            }

            state.AddProgress(progressEvent.Value);
            if(!completeReported && objectiveStates.Count >0 && objectiveStates.TrueForAll(objective => objective.IsCompleted))
            {
                completeReported = true;
                AllObjectivesCompleted?.Invoke();
            }
            Debug.Log($"{state.Defintion.ObjectiveId} : {state.CurrentProgress} / {state.Defintion.TargetAmount}");
            OnObjectiveUpdated?.Invoke(state);
        }

        private void OnEnable()
        {
            MissionEvents.ProgressReported += OnProgressReported;
        }

        private void OnDisable()
        {
            MissionEvents.ProgressReported -= OnProgressReported;
        }
    }
}

