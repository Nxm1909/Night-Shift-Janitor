using System;

/// <summary>
/// What a snapshot is for. Saving works like the shift-based horror games (Lethal Company, Five Nights at Freddy's):
/// the game saves itself at the start of each day and when the shift starts, and the player can only "save and quit"
/// mid-shift. That suspend save is used once: loading it deletes it, so dying afterwards goes back to the shift-start
/// checkpoint instead of to a save made just before the danger.
/// </summary>
public enum SaveKind
{
    /// <summary>Written before save kinds existed (a manual pause-menu save), or by test tools.</summary>
    Legacy = 0,
    /// <summary>Start of a day (new game, or the next day after a shift): no mid-shift state.</summary>
    DayStart = 1,
    /// <summary>Automatic, as soon as the shift starts on the work floor: the retry point after dying.</summary>
    ShiftStart = 2,
    /// <summary>"Save and quit" mid-shift: one at a time, deleted when loaded.</summary>
    Suspend = 3
}

[Serializable]
public class SaveSnapshot
{
    public long savedAtUtcTicks;
    public int sourceVersion;
    public int kind;
    public PlayerSaveData data = new PlayerSaveData();
}
