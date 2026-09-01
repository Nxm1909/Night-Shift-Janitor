using System;

[Serializable]
public class SaveSnapshot
{
    public long savedAtUtcTicks;
    public PlayerSaveData data = new PlayerSaveData();
}
