using System;
using System.IO;
using UnityEngine;

public sealed class JsonFileSaveService : ISaveService
{
    public const string LegacySaveId = "legacy-save-v2";

    private const string LegacySaveFileName = "save.json";
    private const string SaveFilePrefix = "save_";
    private const string SaveFileExtension = ".json";

    private static string HistoryPath =>
        Path.Combine(Application.persistentDataPath, "save_history");

    public void Save(string saveId, string json)
    {
        string path = GetPath(saveId);
        string directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        string temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(json);
            using (FileStream stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            // Slots are overwritten: swap the finished file in, the old one stays whole until then.
            if (File.Exists(path)) File.Replace(temporaryPath, path, null);
            else File.Move(temporaryPath, path);
        }
        catch
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }
    }

    public string Load(string saveId)
    {
        return File.ReadAllText(GetPath(saveId));
    }

    public string[] ListSaveIds()
    {
        if (!Directory.Exists(HistoryPath))
        {
            return new string[0];
        }

        string[] paths = Directory.GetFiles(HistoryPath, SaveFilePrefix + "*" + SaveFileExtension);
        string[] saveIds = new string[paths.Length];

        for (int index = 0; index < paths.Length; index++)
        {
            saveIds[index] = Path.GetFileNameWithoutExtension(paths[index]);
        }

        return saveIds;
    }

    public bool Exists(string saveId)
    {
        return File.Exists(GetPath(saveId));
    }

    public long GetLastWriteTimeUtcTicks(string saveId)
    {
        return File.GetLastWriteTimeUtc(GetPath(saveId)).Ticks;
    }

    public void Delete(string saveId)
    {
        string path = GetPath(saveId);

        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string GetPath(string saveId)
    {
        if (saveId == LegacySaveId)
        {
            return Path.Combine(Application.persistentDataPath, LegacySaveFileName);
        }

        if (string.IsNullOrWhiteSpace(saveId) || saveId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new IOException("Save ID is invalid.");
        }

        return Path.Combine(HistoryPath, saveId + SaveFileExtension);
    }
}
