using System;
using UnityEngine;
using System.Collections.Generic;

[Serializable]
public sealed class GameplaySaveData
{
    public bool hasResumeState;
    public PlayerRuntimeSaveData player = new PlayerRuntimeSaveData();
    public GameplayClockSaveData clock = new GameplayClockSaveData();
    public GameplayInventorySaveData inventory = new GameplayInventorySaveData();
    public GameplayMissionSaveData mission = new GameplayMissionSaveData();
    public GameplayEffectSaveData effects = new GameplayEffectSaveData();
    public GameplayAbnormalSaveData abnormal = new GameplayAbnormalSaveData();
    public GameplayWorldSaveData world = new GameplayWorldSaveData();
}

[Serializable]
public sealed class PlayerRuntimeSaveData
{
    public bool captured;
    public Vector3 position;
    public Quaternion rotation = Quaternion.identity;
    public float cameraPitch;
    public Vector3 motorVelocity;
    public bool hidingInClassroom;
}

[Serializable]
public sealed class GameplayClockSaveData
{
    public bool captured;
    public bool workFloorReached;
    public float elapsedSeconds;
    public float shiftDurationSeconds;
    public float startHour;
    public float endHour;
    public int phase;
}

[Serializable]
public sealed class GameplayInventorySaveData
{
    public bool captured;
    public int activeSlotIndex = -1;
    public bool flashlightOn;
    public List<InventoryItemSaveData> slots = new List<InventoryItemSaveData>();
}

[Serializable]
public sealed class InventoryItemSaveData
{
    public string itemId;
    public int quantity;
}

[Serializable]
public sealed class GameplayMissionSaveData
{
    public bool captured;
    public bool accepted;
    public bool completed;
    public List<MissionObjectiveSaveData> objectives = new List<MissionObjectiveSaveData>();
}

[Serializable]
public sealed class GameplayEffectSaveData
{
    public bool captured;
    public float speedMultiplier = 1f;
    public float interactionSpeedMultiplier; // 0 in saves made before the cola split: restore uses speedMultiplier
    public float colaRemainingSeconds;
    public bool sleepy;
    public float sleepyRemainingSeconds;
    public float sleepyBlurCycleSeconds = 1f;
}

[Serializable]
public sealed class GameplayAbnormalSaveData
{
    public bool captured;
    public float nextEvaluationRemainingSeconds;
    public float nextRandomAttemptRemainingSeconds;
    public float globalCooldownRemainingSeconds;
    public bool shiftWasRunning;
    public bool objectiveEncounterShiftRunning;
    public int attemptIndex;
    public List<AbnormalEventSaveData> events = new List<AbnormalEventSaveData>();
    public List<string> recentEventIds = new List<string>();
    public List<string> consumedEncounterIds = new List<string>();
}

[Serializable]
public sealed class AbnormalEventSaveData
{
    public string eventId;
    public int activationCount;
    public float cooldownRemainingSeconds;
}

[Serializable]
public sealed class GameplayWorldSaveData
{
    public int snatcherPowerOutageCompletedDay;
    public bool cartCaptured;
    public int cartLayoutVersion;
    public Vector3 cartPosition;
    public Quaternion cartRotation = Quaternion.identity;
    public int guidanceStage = 1;
    public bool captured;
    public List<string> removedObjectIds = new List<string>();
    public List<WorldSwitchSaveData> lightSwitches = new List<WorldSwitchSaveData>();
    public List<RuntimeWorldItemSaveData> runtimeItems = new List<RuntimeWorldItemSaveData>();
    public List<BleedingStainSaveData> stains = new List<BleedingStainSaveData>();
    public List<ElevatorSaveData> elevators = new List<ElevatorSaveData>();
    public List<ElevatorTeleporterSaveData> teleporters = new List<ElevatorTeleporterSaveData>();
    public List<SmillyEncounterSaveData> smillyEncounters = new List<SmillyEncounterSaveData>();
    public List<MarceGameSaveData> marceGames = new List<MarceGameSaveData>();
}

[Serializable]
public sealed class MarceGameSaveData
{
    public string encounterId;
    public int classroomStage;
    public UnityEngine.Vector3 classroomMarcePosition;
    public float classroomMarceYaw;
    public bool classroomSpawnReady;
    public float classroomVisitTimer;
    public float classroomOfferTimer;
    public bool classroomRageVisit;
    public int theftRoomIndex;
    public string stolenItemId;
    public string stolenRuntimeId;
    public UnityEngine.Vector3 theftCluePosition;
    public bool theftClueFound;
    public bool theftQuestionAsked;
    public bool theftPlayed;
    public float theftInvitationRemaining;
    public bool hasSpawned;
    public bool lightsUnlocked;
    public bool started;
    public bool angry;
    public bool sad;
    public bool cloudTriggered;
    public bool completed;
    public int successes;
    public int misses;
    public float spawnRemaining;
    public float searchRemaining;
    public List<int> visibleIndices = new List<int>();
}

[Serializable]
public sealed class SmillyEncounterSaveData
{
    public string encounterId;
    public bool hasEntered;
    public bool visible;
    public bool introductionSeen;
}

[Serializable]
public sealed class WorldSwitchSaveData
{
    public string stableId;
    public bool lightsOn;
}

[Serializable]
public sealed class RuntimeWorldItemSaveData
{
    public string cartSocketName;
    public string runtimeId;
    public string itemId;
    public Vector3 position;
    public Quaternion rotation = Quaternion.identity;
    public Vector3 velocity;
}

[Serializable]
public sealed class BleedingStainSaveData
{
    public string stableId;
    public Vector3 position;
    public Quaternion rotation = Quaternion.identity;
    public bool visible;
    public bool cleanedThisActivation;
    public bool missionActivationEnabled;
    public bool objectiveActivated;
}

[Serializable]
public sealed class ElevatorSaveData
{
    public string stableId;
    public bool playerInside;
    public bool fired;
}

[Serializable]
public sealed class ElevatorTeleporterSaveData
{
    public string stableId;
    public float cooldownRemainingSeconds;
    public bool hasCabinState;
    public bool cabinAtThisStop;
    public float homeReturnRemainingSeconds;
}

[Serializable]
public sealed class MissionObjectiveSaveData
{
    public int objectiveId;
    public float progress;
    public bool active;
}
