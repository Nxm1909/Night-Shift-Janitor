[System.Serializable]
public class PlayerSaveData
{
    public const int CurrentSaveVersion = 3;

    public int saveVersion = CurrentSaveVersion;
    public RunSaveData run = new RunSaveData();
    public StressSaveData stress = new StressSaveData();
    public EconomySaveData economy = new EconomySaveData();
    public GameplaySaveData gameplay = new GameplaySaveData();
}
