using System;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>Chooses the soda cans used by the collect-can objective for the current day.</summary>
    public static class DailyCanTaskSetup
    {
        private const int MinimumCans = 3;
        private const string TrashItemsRootName = "TrashItems";

        public static void Configure(int day, MissionSystem mission)
        {
            Transform trashRoot = GameObject.Find(TrashItemsRootName)?.transform;
            if (trashRoot == null || mission == null) return;

            var candidates = new List<WorldItemPickup>();
            foreach (WorldItemPickup pickup in UnityEngine.Object.FindObjectsByType<WorldItemPickup>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (pickup != null && pickup.IsSodaCan && pickup.transform.IsChildOf(trashRoot))
                    candidates.Add(pickup);
            }

            if (candidates.Count < MinimumCans)
            {
                Debug.LogWarning($"[Daily Can Task] Need at least {MinimumCans} soda-can positions under '{TrashItemsRootName}', found {candidates.Count}.");
                return;
            }

            candidates.Sort((a, b) =>
            {
                int x = a.transform.position.x.CompareTo(b.transform.position.x);
                if (x != 0) return x;
                int z = a.transform.position.z.CompareTo(b.transform.position.z);
                if (z != 0) return z;
                return a.transform.position.y.CompareTo(b.transform.position.y);
            });

            // A day always loads the same selection when resumed, without perturbing Unity's global RNG.
            var random = new System.Random(unchecked(day * 7919 + candidates.Count * 104729));
            int canCount = random.Next(MinimumCans, candidates.Count + 1);
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }

            for (int i = 0; i < candidates.Count; i++)
                candidates[i].gameObject.SetActive(i < canCount);

            string description = NightShiftJanitor.Localization.GameLocalization.Pair(
                $"Nhặt {canCount} lon nước bỏ vào thùng rác",
                $"Pick up {canCount} cans and put them in the trash bin");
            mission.SetObjectiveTarget(ObjectiveId.CollectCan, canCount, description);
            Debug.Log($"[Daily Can Task] Day {day}: selected {canCount} soda cans from {candidates.Count} positions.");
        }
    }
}
