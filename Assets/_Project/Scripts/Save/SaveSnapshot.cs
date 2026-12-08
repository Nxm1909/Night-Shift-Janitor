using System;

/// <summary>
/// Why a snapshot was written. Every kind but <see cref="Manual"/> goes to the autosave slot; manual saves go to the
/// player's three slots (see <see cref="SaveManager"/>).
/// </summary>
public enum SaveKind
{
    /// <summary>Written before save kinds existed, or by test tools.</summary>
    Legacy = 0,
    /// <summary>Autosave at the start of a day (new game, or the next day after a shift): no mid-shift state.</summary>
    DayStart = 1,
    /// <summary>Autosave as soon as the shift starts on the work floor.</summary>
    ShiftStart = 2,
    /// <summary>Autosave written by "Lưu và thoát" (or by closing the game window) mid-shift.</summary>
    Suspend = 3,
    /// <summary>Autosave every few minutes of quiet play.</summary>
    Interval = 4,
    /// <summary>The player saved into one of the three slots from the pause menu.</summary>
    Manual = 5
}

[Serializable]
public class SaveSnapshot
{
    public long savedAtUtcTicks;
    public int sourceVersion;
    public int kind;
    public PlayerSaveData data = new PlayerSaveData();
}
