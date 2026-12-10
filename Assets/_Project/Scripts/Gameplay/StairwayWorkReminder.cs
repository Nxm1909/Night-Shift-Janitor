using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [RequireComponent(typeof(BoxCollider))]
    public sealed class StairwayWorkReminder : MonoBehaviour
    {
        [SerializeField] private MissionSystem mission;
        [SerializeField] private ShiftTimeManager shift;
        private float nextReminder;

        private void OnTriggerEnter(Collider other)
        {
            if (Time.time < nextReminder || !other.TryGetComponent<PlayerController>(out _) ||
                shift == null || shift.CurrentPhase != ShiftPhase.IN_PROGRESS ||
                mission == null || !mission.IsAccepted)
                return;

            bool readyToLeave = mission.AreAllObjectivesCompleted ||
                SmillyChaseEncounter.OnlyLightsRemain(mission.ObjectiveStates);
            PlayerDialogueUI.ShowThought(readyToLeave
                ? GameLocalization.Pair("Mau rời khỏi đây thôi.", "Let's hurry up and get out of here.")
                : GameLocalization.Pair("Mình nên quay lại làm việc.", "I should get back to work."));
            nextReminder = Time.time + 3f;
        }
    }
}
