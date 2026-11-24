using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public static class MissionEvents
    {
        public static event Action<ObjectiveProgressEvent> ProgressReported; 
        public static event Action<ObjectiveId> ObjectiveActivationRequested;
        
        public static void ReportProgress(ObjectiveId objectiveId, float value)
        {
            ProgressReported?.Invoke(
                new ObjectiveProgressEvent(objectiveId, value)
            );
        }

        public static void ActivateObjective(ObjectiveId objectiveId)
        {
            ObjectiveActivationRequested?.Invoke(objectiveId);
        }
    }
}

