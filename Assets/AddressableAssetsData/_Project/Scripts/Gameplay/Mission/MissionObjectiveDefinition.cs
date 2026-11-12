using System;
using NightShiftJanitor.Localization;

namespace NightShiftJanitor.Gameplay
{
    [Serializable]
    public class MissionObjectiveDefinition
    {
        public ObjectiveId ObjectiveId;
        public string Description;
        public int TargetAmount;
        public string LocalizedDescription => ObjectiveId == global::ObjectiveId.CollectCan
            ? GameLocalization.Pair($"Nhặt {TargetAmount} lon nước bỏ vào thùng rác",
                $"Pick up {TargetAmount} cans and put them in the trash bin")
            : GameLocalization.Text(Description);
        public ObjectiveDisplayMode displayMode;
        public bool HiddenUntilActivated;
        public ObjectiveId[] ShowAfterObjectivesCompleted = Array.Empty<ObjectiveId>();
    }

}
