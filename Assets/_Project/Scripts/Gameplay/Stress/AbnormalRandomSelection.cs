using System;
using System.Collections.Generic;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Small deterministic helpers shared by Director selection and focused tests.</summary>
    public static class AbnormalRandomSelection
    {
        public static bool RollNoEvent(System.Random random, float noEventChance)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            float chance = Math.Max(0f, Math.Min(1f, noEventChance));
            return random.NextDouble() < chance;
        }

        public static T ChooseWeighted<T>(
            IReadOnlyList<T> candidates,
            Func<T, float> weightProvider,
            System.Random random)
        {
            if (candidates == null || weightProvider == null || random == null)
            {
                throw new ArgumentNullException();
            }

            float totalWeight = 0f;
            for (int index = 0; index < candidates.Count; index++)
            {
                totalWeight += Math.Max(0f, weightProvider(candidates[index]));
            }

            if (totalWeight <= 0f)
            {
                return default;
            }

            float roll = (float)random.NextDouble() * totalWeight;
            for (int index = 0; index < candidates.Count; index++)
            {
                roll -= Math.Max(0f, weightProvider(candidates[index]));
                if (roll < 0f)
                {
                    return candidates[index];
                }
            }

            return candidates[candidates.Count - 1];
        }

        public static float Range(System.Random random, float minimum, float maximum)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (maximum < minimum)
            {
                (minimum, maximum) = (maximum, minimum);
            }

            return minimum + (float)random.NextDouble() * (maximum - minimum);
        }
    }
}
