using System;

public sealed class SaveSlotInfo
{
    public string SaveId { get; }
    public long SavedAtUtcTicks { get; }
    public int Day { get; }
    public int Stress { get; }
    public int Money { get; }
    public DateTime SavedAtLocal => new DateTime(SavedAtUtcTicks, DateTimeKind.Utc).ToLocalTime();
    public bool HasResumeState { get; }
    public bool Completed { get; }
    public int SourceVersion { get; }
    public int Phase { get; }
    public SaveKind Kind { get; }
    /// <summary>0 for the autosave slot, 1..3 for the player slots, -1 for a file outside the slots.</summary>
    public int Slot => SaveManager.SlotOf(SaveId);
    public bool IsAutosave => Slot == 0;
    public string GameTime
    {
        get
        {
            GameplayClockSaveData clock = DataClock;
            if (clock == null || !clock.captured || clock.shiftDurationSeconds <= 0f) return "--:--";
            float progress = Math.Max(0f, clock.elapsedSeconds / clock.shiftDurationSeconds);
            float hour = clock.startHour + progress * (clock.endHour - clock.startHour);
            int minutes = (int)Math.Round((hour - Math.Floor(hour)) * 60f);
            int hours = ((int)Math.Floor(hour) + (minutes >= 60 ? 1 : 0)) % 24;
            minutes %= 60;
            return hours.ToString("00") + ":" + minutes.ToString("00");
        }
    }

    private GameplayClockSaveData DataClock { get; }

    public string LocalTime => new DateTime(SavedAtUtcTicks, DateTimeKind.Utc)
        .ToLocalTime()
        .ToString("HH:mm");

    public SaveSlotInfo(string saveId, long savedAtUtcTicks)
        : this(saveId, savedAtUtcTicks, null)
    {
    }

    public SaveSlotInfo(string saveId, long savedAtUtcTicks, PlayerSaveData data)
        : this(saveId, savedAtUtcTicks, data, data != null ? data.saveVersion : PlayerSaveData.CurrentSaveVersion)
    {
    }

    public SaveSlotInfo(string saveId, long savedAtUtcTicks, PlayerSaveData data, int sourceVersion)
        : this(saveId, savedAtUtcTicks, data, sourceVersion, SaveKind.Legacy)
    {
    }

    public SaveSlotInfo(string saveId, long savedAtUtcTicks, PlayerSaveData data, int sourceVersion, SaveKind kind)
    {
        Kind = kind;
        SaveId = saveId;
        SavedAtUtcTicks = savedAtUtcTicks;
        Day = data != null && data.run != null ? data.run.currentDay : 1;
        Stress = data != null && data.stress != null ? data.stress.currentStress : 0;
        Money = data != null && data.economy != null ? data.economy.money : 0;
        HasResumeState = data != null && data.gameplay != null && data.gameplay.hasResumeState;
        Completed = data != null && data.run != null && data.run.completed;
        DataClock = data != null && data.gameplay != null ? data.gameplay.clock : null;
        SourceVersion = sourceVersion > 0 ? sourceVersion : PlayerSaveData.CurrentSaveVersion;
        Phase = DataClock != null && DataClock.captured ? DataClock.phase : -1;
    }
}
