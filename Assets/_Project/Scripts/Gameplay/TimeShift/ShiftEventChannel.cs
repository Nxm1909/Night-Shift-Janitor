using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// ScriptableObject event bus for the shift system.
    /// Listeners subscribe in OnEnable / unsubscribe in OnDisable.
    /// Only ShiftTimeManager (via internal methods) may raise events.
    /// Menu: Night Shift Janitor > TimeShift > Event Channel
    /// </summary>
    [CreateAssetMenu(
        fileName = "ShiftEventChannel",
        menuName  = "Night Shift Janitor/TimeShift/Event Channel",
        order     = 1)]
    public sealed class ShiftEventChannel : ScriptableObject
    {
        /// <summary>Fired every frame while IN_PROGRESS.</summary>
        public event Action<TimePayload> OnTimeProgress;

        /// <summary>Fired once when the shift ends.</summary>
        public event Action OnShiftEnded;

        /// <summary>Fired on every ShiftPhase change.</summary>
        public event Action<ShiftPhase> OnPhaseChanged;
        public event Action OnWorkFloorReached;

        internal void PublishWorkFloorReached() => OnWorkFloorReached?.Invoke();

        internal void PublishTimeProgress(TimePayload p) { if (OnTimeProgress != null) OnTimeProgress(p); }
        internal void PublishShiftEnded()                { if (OnShiftEnded   != null) OnShiftEnded();    }
        internal void PublishPhaseChanged(ShiftPhase ph) { if (OnPhaseChanged != null) OnPhaseChanged(ph);}
    }
}
