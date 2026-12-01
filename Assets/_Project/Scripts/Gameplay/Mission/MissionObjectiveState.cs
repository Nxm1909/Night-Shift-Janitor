using UnityEngine;
namespace NightShiftJanitor.Gameplay
{
    public class MissionObjectiveState 
    {
        public MissionObjectiveDefinition Defintion { get; }
        public float CurrentProgress { get; private set;  }
        public bool IsActive { get; private set; }
        public bool IsCompleted => CurrentProgress >= Defintion.TargetAmount;
        public bool IsOptional => Defintion != null && Defintion.Optional;

        public MissionObjectiveState(MissionObjectiveDefinition _objective)
        {
            Defintion = _objective;
            CurrentProgress = 0;
            IsActive = _objective != null && !_objective.HiddenUntilActivated;
        }    

        public void AddProgress(float amount)
        {
            CurrentProgress = Mathf.Clamp(CurrentProgress + amount, 0f, Defintion.TargetAmount);
        }

        public bool Activate()
        {
            if (IsActive) return false;
            IsActive = true;
            return true;
        }

        public void Restore(float progress, bool active)
        {
            if (Defintion == null) return;
            CurrentProgress = Mathf.Clamp(progress, 0f, Defintion.TargetAmount);
            IsActive = active;
        }
    }
}

