using System;

public sealed class SaveSlotInfo
{
    public string SaveId { get; }
    public long SavedAtUtcTicks { get; }

    public string LocalTime => new DateTime(SavedAtUtcTicks, DateTimeKind.Utc)
        .ToLocalTime()
        .ToString("HH:mm");

    public SaveSlotInfo(string saveId, long savedAtUtcTicks)
    {
        SaveId = saveId;
        SavedAtUtcTicks = savedAtUtcTicks;
    }
}
