using System;

namespace NightShiftJanitor.Gameplay
{
    [Serializable]
    public class MissionObjectiveDefinition
    {
        public ObjectiveId ObjectiveId;
        public string Description;
        public int TargetAmount;
        public ObjectiveDisplayMode displayMode;
        public bool HiddenUntilActivated;
        public ObjectiveId[] ShowAfterObjectivesCompleted = Array.Empty<ObjectiveId>();
    }

}
