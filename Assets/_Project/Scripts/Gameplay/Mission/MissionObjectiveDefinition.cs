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
        public string LocalizedDescription => ObjectiveId switch
        {
            global::ObjectiveId.CollectCan => GameLocalization.Pair($"Nhặt {TargetAmount} lon nước bỏ vào thùng rác",
                $"Pick up {TargetAmount} cans and put them in the trash bin"),
            global::ObjectiveId.TurnOffLights when displayMode == ObjectiveDisplayMode.Remaining =>
                GameLocalization.Pair("Kiểm tra đèn các lớp học", "Check classroom lights"),
            global::ObjectiveId.TurnOffLights => GameLocalization.Pair("Kiểm tra cả tầng và tắt tất cả đèn",
                "Check the entire floor and turn off all the lights"),
            global::ObjectiveId.TurnOffCommonAreaLights =>
                GameLocalization.Pair("Tắt đèn hành lang và nhà vệ sinh", "Turn off hallway and restroom lights"),
            _ => GameLocalization.Text(Description)
        };
        public ObjectiveDisplayMode displayMode;
        public bool HiddenUntilActivated;
        [UnityEngine.Tooltip("Side task: never gates other objectives, mission completion or progress.")]
        public bool Optional;
        public ObjectiveId[] ShowAfterObjectivesCompleted = Array.Empty<ObjectiveId>();
    }

}
