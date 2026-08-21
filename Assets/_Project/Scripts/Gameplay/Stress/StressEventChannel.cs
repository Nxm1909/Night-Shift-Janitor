using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [CreateAssetMenu(fileName = "StressEventChannel", menuName = "Night Shift Janitor/Stress/Event Channel", order = 3)]
    public sealed class StressEventChannel : ScriptableObject
    {
        public event Action<StressRequest> Requested;
        public event Action<StressChange> Changed;
        public event Action<StressChange> LevelChanged;
        public event Action<StressChange> Fainted;

        public void RaiseRequest(StressEventDefinition definition, UnityEngine.Object source = null)
        {
            if (definition == null)
            {
                Debug.LogError("Cannot request a stress change without an event definition.", source);
                return;
            }

            Requested?.Invoke(new StressRequest(definition, source));
        }

        internal void PublishChanged(StressChange change) => Changed?.Invoke(change);
        internal void PublishLevelChanged(StressChange change) => LevelChanged?.Invoke(change);
        internal void PublishFainted(StressChange change) => Fainted?.Invoke(change);
    }
}
