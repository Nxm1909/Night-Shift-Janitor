using System.Collections.Generic;
using NightShiftJanitor.Localization;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Economy
{
    /// <summary>
    /// A shift's pay, worked out from what was actually done (the quota-game way, R.E.P.O. / Lethal Company): a base
    /// that grows a little each day, a rate for every unit of cleaning finished, a bonus for finishing the whole list
    /// and one for handing in early. Unfinished work earns nothing. Rounded to thousands of đồng.
    /// </summary>
    [System.Serializable]
    public sealed class ShiftPayRates
    {
        [Min(0)] public int baseWage = 150000;
        [Tooltip("Base wage grows by this share each day (0.1 = +10% per day).")]
        [Range(0f, 1f)] public float baseGrowthPerDay = 0.1f;
        [Min(0)] public int perCan = 4000;
        [Min(0)] public int perWaterStain = 8000;
        [Min(0)] public int perLitter = 6000;
        [Tooltip("Every other task unit (lights, board, blood...).")]
        [Min(0)] public int perOtherTask = 5000;
        [Min(0)] public int completionBonus = 20000;
        [Tooltip("Handed in before this hour: the bigger early bonus.")]
        [Range(18f, 23f)] public float veryEarlyHour = 21f;
        [Min(0)] public int veryEarlyBonus = 25000;
        [Range(18f, 23f)] public float earlyHour = 22f;
        [Min(0)] public int earlyBonus = 15000;
    }

    /// <summary>One pay-slip line. Keeps both wordings so the slip follows a language change after it was worked out.</summary>
    public readonly struct ShiftPayLine
    {
        public readonly string Vietnamese;
        public readonly string English;
        public readonly int Amount;
        public ShiftPayLine(string vietnamese, string english, int amount) { Vietnamese = vietnamese; English = english; Amount = amount; }
        public string Label => GameLocalization.Pair(Vietnamese, English);
    }

    public static class ShiftPay
    {
        public static int Compute(ShiftPayRates rates, MissionSystem mission, int day, float handInHour, List<ShiftPayLine> lines = null)
        {
            if (rates == null) return 0;
            lines?.Clear();
            int Round(float value) => Mathf.RoundToInt(value / 1000f) * 1000;
            int total = 0;
            void Add(string vietnamese, string english, int amount)
            {
                if (amount <= 0) return;
                total += amount;
                lines?.Add(new ShiftPayLine(vietnamese, english, amount));
            }

            Add("Lương cơ bản", "Base pay",
                Round(rates.baseWage * (1f + rates.baseGrowthPerDay * (Mathf.Max(1, day) - 1))));
            int work = 0;
            bool allDone = mission != null && mission.AreAllObjectivesCompleted;
            if (mission != null)
                foreach (MissionObjectiveState state in mission.ObjectiveStates)
                {
                    if (state?.Defintion == null) continue;
                    int done = Mathf.Clamp(Mathf.FloorToInt(state.CurrentProgress), 0, Mathf.Max(1, state.Defintion.TargetAmount));
                    if (state.IsCompleted) done = Mathf.Max(done, Mathf.Max(1, state.Defintion.TargetAmount));
                    int rate = state.Defintion.ObjectiveId switch
                    {
                        ObjectiveId.CollectCan => rates.perCan,
                        ObjectiveId.CleanPuddle => rates.perWaterStain,
                        ObjectiveId.SweepTrash => rates.perLitter,
                        ObjectiveId.None => 0,
                        _ => rates.perOtherTask
                    };
                    work += done * rate;
                }
            Add("Công việc đã làm", "Work done", work);
            if (allDone) Add("Thưởng hoàn thành", "All tasks bonus", rates.completionBonus);
            if (allDone && handInHour < rates.veryEarlyHour) Add("Thưởng xong sớm", "Early finish", rates.veryEarlyBonus);
            else if (allDone && handInHour < rates.earlyHour) Add("Thưởng xong sớm", "Early finish", rates.earlyBonus);
            return total;
        }
    }
}
