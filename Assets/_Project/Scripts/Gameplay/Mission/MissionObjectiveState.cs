using UnityEngine;
namespace NightShiftJanitor.Gameplay
{
    public class MissionObjectiveState 
    {
        public MissionObjectiveDefinition Defintion { get; }
        public float CurrentProgress { get; private set;  }
        public bool IsCompleted => CurrentProgress >= Defintion.TargetAmount;

        public MissionObjectiveState(MissionObjectiveDefinition _objective)
        {
            Defintion = _objective;
            CurrentProgress = 0;
        }    

        public void AddProgress(float amount)
        {
            CurrentProgress = Mathf.Min(
                CurrentProgress + amount,
                Defintion.TargetAmount
            );
        }
    }
}

