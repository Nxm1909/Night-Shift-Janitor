using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public static class MissionEvents
    {
        public static event Action<ObjectiveProgressEvent> ProgressReported; 
        
        public static void ReportProgress(ObjectiveId objectiveId, float value)
        {
            ProgressReported?.Invoke(
                new ObjectiveProgressEvent(objectiveId, value)
            );
        }
    }
}

