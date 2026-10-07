using System;
using System.Collections.Generic;

[System.Serializable]
public class StressSaveData
{
    public int currentStress = 0;
    public double fractionalStress;
    public double automaticStressUsedThisShift;
    public float darknessExposureSeconds;
    public float lastProgress;
    public float highestProcessedProgress;
    public bool hasProgress;
    public List<StressCooldownSaveData> cooldowns = new List<StressCooldownSaveData>();
}

[Serializable]
public sealed class StressCooldownSaveData
{
    public string groupId;
    public float remainingSeconds;
}
