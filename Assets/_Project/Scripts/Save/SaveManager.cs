using System;
using System.IO;
using UnityEngine;

public static class SaveManager
{
    private const string SaveFileName = "save.json";

    private static string SavePath =>
        Path.Combine(Application.persistentDataPath, SaveFileName);

    public static void Save(PlayerSaveData data)
    {
        if (data == null)
        {
            Debug.LogError("Cannot save player data because it is null.");
            return;
        }

        try
        {
            Directory.CreateDirectory(Application.persistentDataPath);
            string json = JsonUtility.ToJson(data, true);
            File.WriteAllText(SavePath, json);
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to write save file at '{SavePath}': {exception.Message}");
        }
    }

    public static PlayerSaveData Load()
    {
        if (!File.Exists(SavePath))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(SavePath);

            if (string.IsNullOrWhiteSpace(json))
            {
                Debug.LogWarning($"Save file at '{SavePath}' is empty.");
                return null;
            }

            PlayerSaveData data = JsonUtility.FromJson<PlayerSaveData>(json);

            if (data == null)
            {
                Debug.LogWarning($"Save file at '{SavePath}' contains no valid player data.");
            }

            return data;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to load save file at '{SavePath}': {exception.Message}");
            return null;
        }
    }

    public static bool HasSave()
    {
        return File.Exists(SavePath);
    }

    public static void DeleteSave()
    {
        try
        {
            if (File.Exists(SavePath))
            {
                File.Delete(SavePath);
            }
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to delete save file at '{SavePath}': {exception.Message}");
        }
    }
}
