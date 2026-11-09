[System.Serializable]
public class RunSaveData
{
    public int currentDay = 1;
    public bool completed;
    public bool smillyClassroomVisited;
    public bool smillyChaseCompleted;
    public int marceAppearanceDay; // 0 until the run's one random appearance day is chosen.
    public int marceSadEvents;
    public float[] dailyMissionProgress = new float[5];
}
