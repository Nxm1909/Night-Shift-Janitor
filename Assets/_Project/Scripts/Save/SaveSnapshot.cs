using System;

[Serializable]
public class SaveSnapshot
{
    public long savedAtUtcTicks;
    public int sourceVersion;
    public PlayerSaveData data = new PlayerSaveData();
}
