using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Read-only snapshot used by one Director evaluation. It is runtime state only;
    /// it is never serialized or saved.
    /// </summary>
    public readonly struct AbnormalContext
    {
        public readonly int Day;
        public readonly ShiftPhase ShiftPhase;
        public readonly float GameHour;
        public readonly float NormalizedProgress;
        public readonly Vector3 PlayerPosition;
        public readonly Vector3 CameraPosition;
        public readonly Vector3 CameraForward;
        public readonly MissionDefinitionSO CurrentMission;
        public readonly bool MissionAccepted;
        public readonly IReadOnlyList<MissionObjectiveState> ObjectiveStates;
        public readonly int CurrentStress;
        public readonly AbnormalArea CurrentArea;
        public readonly bool HasPlacementAnchor;
        public readonly Vector3 PlacementAnchor;
        public readonly float PlacementRadius;
        public readonly float PlacementLookAwayAngle;
        public readonly bool RequirePlacementBehindCamera;
        public readonly bool SkipPresentationEntryDelay;

        public AbnormalContext(
            int day,
            ShiftPhase shiftPhase,
            float gameHour,
            float normalizedProgress,
            Vector3 playerPosition,
            Vector3 cameraPosition,
            Vector3 cameraForward,
            MissionDefinitionSO currentMission,
            bool missionAccepted,
            IReadOnlyList<MissionObjectiveState> objectiveStates,
            int currentStress,
            AbnormalArea currentArea,
            Vector3? placementAnchor = null,
            float placementRadius = 0f,
            float placementLookAwayAngle = 100f,
            bool requirePlacementBehindCamera = false,
            bool skipPresentationEntryDelay = false)
        {
            Day = day;
            ShiftPhase = shiftPhase;
            GameHour = gameHour;
            NormalizedProgress = normalizedProgress;
            PlayerPosition = playerPosition;
            CameraPosition = cameraPosition;
            CameraForward = cameraForward;
            CurrentMission = currentMission;
            MissionAccepted = missionAccepted;
            ObjectiveStates = objectiveStates;
            CurrentStress = currentStress;
            CurrentArea = currentArea;
            HasPlacementAnchor = placementAnchor.HasValue;
            PlacementAnchor = placementAnchor.GetValueOrDefault();
            PlacementRadius = Mathf.Max(0f, placementRadius);
            PlacementLookAwayAngle = Mathf.Clamp(placementLookAwayAngle, 0f, 180f);
            RequirePlacementBehindCamera = requirePlacementBehindCamera;
            SkipPresentationEntryDelay = skipPresentationEntryDelay;
        }

        public AbnormalContext WithPlacement(
            Vector3 placementAnchor,
            float placementRadius,
            float placementLookAwayAngle,
            bool requirePlacementBehindCamera,
            bool skipPresentationEntryDelay)
        {
            return new AbnormalContext(
                Day,
                ShiftPhase,
                GameHour,
                NormalizedProgress,
                PlayerPosition,
                CameraPosition,
                CameraForward,
                CurrentMission,
                MissionAccepted,
                ObjectiveStates,
                CurrentStress,
                CurrentArea,
                placementAnchor,
                placementRadius,
                placementLookAwayAngle,
                requirePlacementBehindCamera,
                skipPresentationEntryDelay);
        }
    }
}
