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
        public bool IsListedAtAcceptance => !HiddenUntilActivated && (ShowAfterObjectivesCompleted?.Length ?? 0) == 0;
        public string LocalizedDescription => ObjectiveId switch
        {
            global::ObjectiveId.CollectCan => GameLocalization.Pair($"Nhặt {TargetAmount} rác bỏ vào thùng rác",
                $"Pick up {TargetAmount} pieces of trash and put them in the trash bin"),
            global::ObjectiveId.TurnOffLights => GameLocalization.Pair("Kiểm tra và tắt đèn các lớp học", "Check and turn off classroom lights"),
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
