[System.Serializable]
public class RunSaveData
{
    public int currentDay = 1;
    public bool completed;
    public bool smillyClassroomVisited;
    public bool smillyChaseCompleted;
    public int marceAppearanceDay; // 0 until the run's one random appearance day is chosen.
    public int marceSadEvents;
    public bool marceIntroductionComplete;
    public int marceAcceptedVisits;
    public int marceDeclinedVisits;
    public int marceMissedVisits;
    public int marceRefusalDay;
    public int marceRefusalsThatDay;
    public int marceSpawnDay;
    public int marceSpawnsThatDay;
    public bool usesExpandedCanPool;
    public float[] dailyMissionProgress = new float[5];
}
