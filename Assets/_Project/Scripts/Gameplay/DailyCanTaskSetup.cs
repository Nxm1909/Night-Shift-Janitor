using System.Collections.Generic;
using NightShiftJanitor.Save;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>Chooses the soda cans used by the collect-can objective for the current day.</summary>
    public static class DailyCanTaskSetup
    {
        private const int MinimumCans = 3;
        private const string TrashItemsRootName = "TrashItems";

        public static void Configure(int day, MissionSystem mission, bool legacySelection = false)
        {
            if (mission == null) return;

            Transform trashRoot = FindTrashRoot(mission);
            if (trashRoot == null) return;

            var candidates = new List<WorldItemPickup>();
            foreach (WorldItemPickup pickup in trashRoot.GetComponentsInChildren<WorldItemPickup>(true))
            {
                if (!pickup.IsSodaCan || !string.IsNullOrEmpty(pickup.RuntimeSaveId)) continue;
                if (legacySelection && pickup.IsExpandedCanPoolPosition)
                    pickup.PersistenceRoot.SetActive(false);
                else
                    candidates.Add(pickup);
            }

            if (candidates.Count < MinimumCans)
            {
                Debug.LogWarning($"[Daily Can Task] Need at least {MinimumCans} soda-can positions under '{TrashItemsRootName}', found {candidates.Count}.");
                if (candidates.Count == 0) return;
            }

            candidates.Sort((a, b) =>
            {
                int x = a.transform.position.x.CompareTo(b.transform.position.x);
                if (x != 0) return x;
                int z = a.transform.position.z.CompareTo(b.transform.position.z);
                if (z != 0) return z;
                int y = a.transform.position.y.CompareTo(b.transform.position.y);
                if (y != 0) return y;
                return string.CompareOrdinal(a.PersistentId, b.PersistentId);
            });

            // A day always loads the same selection when resumed, without perturbing Unity's global RNG.
            var random = new System.Random(unchecked(day * 7919 + candidates.Count * 104729));
            int minimum = Mathf.Min(MinimumCans, candidates.Count);
            int canCount = legacySelection
                ? random.Next(minimum, candidates.Count + 1)
                : ChooseCanCount(day, minimum, candidates.Count);
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }

            for (int i = 0; i < candidates.Count; i++)
                candidates[i].PersistenceRoot.SetActive(i < canCount &&
                    !PersistentWorldObject.IsRemoved(candidates[i].PersistentId));

            string description = NightShiftJanitor.Localization.GameLocalization.Pair(
                $"Nhặt {canCount} lon nước bỏ vào thùng rác",
                $"Pick up {canCount} cans and put them in the trash bin");
            mission.SetObjectiveTarget(ObjectiveId.CollectCan, canCount, description);
            Debug.Log($"[Daily Can Task] Day {day}: selected {canCount} soda cans from {candidates.Count} positions.");
        }

        private static int ChooseCanCount(int day, int minimum, int maximum)
        {
            if (minimum == maximum) return maximum;

            // Exclude yesterday's count so two consecutive shifts cannot have the same layout.
            var random = new System.Random(unchecked(maximum * 104729));
            int count = random.Next(minimum, maximum + 1);
            for (int remainingDays = day; remainingDays > 1; remainingDays--)
            {
                int next = random.Next(minimum, maximum);
                count = next >= count ? next + 1 : next;
            }
            return count;
        }

        private static Transform FindTrashRoot(MissionSystem mission)
        {
            foreach (GameObject root in mission.gameObject.scene.GetRootGameObjects())
            {
                foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                {
                    if (child.name == TrashItemsRootName) return child;
                }
            }

            return null;
        }
    }
}
