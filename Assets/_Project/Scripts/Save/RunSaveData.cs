[System.Serializable]
public class RunSaveData
{
    public int currentDay = 1;
    public bool completed;
    public bool campusArrivalSeen;
    public int campusArrivalDay;
    public int guardOrientationStep;
    public bool guardFlashlightGiven;
    public int guardElevatorTutorialVersion;
    public bool guardAccompaniedToWork;
    public bool guardReturnedFromWork;
    public bool firstWorkFloorLookSeen;
    public bool firstWorkCartPushed;
    public bool smillyClassroomVisited;
    public bool smillyClassroomIntroductionSeen;
    public bool smillyChaseCompleted;
    public bool theThingIntroductionComplete;
    public int theThingEscapedDay;
    public int theThingBlackoutDay;
    public int theThingLightCheckedDay;
    public int theThingSuccessfulHidesSinceJam;
    public int marceAppearanceDay; // 0 until the run's one random appearance day is chosen.
    public int marceSadEvents;
    public bool marceIntroductionComplete;
    public int marceAcceptedVisits;
    public int marceDeclinedVisits;
    public int marceMissedVisits;
    public bool marceRageUnlocked;
    public bool marceTheftTriggered;
    public int marceReconciliations;
    public int marceRefusalDay;
    public int marceRefusalsThatDay;
    public int marceSpawnDay;
    public int marceSpawnsThatDay;
    public bool usesExpandedCanPool;
    public bool usesProgressiveCanSchedule;
    public int canScheduleSeed;
    public int waterStainSeed;
    public float[] dailyMissionProgress = new float[5];
    public int arRewardDay; // day the AR minigame reward was last paid (0 = never); one reward per day
    public int handSigilSolvedDay; // day the wall hand sigil was last solved (0 = never); one sigil per day
}
