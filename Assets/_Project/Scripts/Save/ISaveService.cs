public interface ISaveService
{
    void Save(string saveId, string json);
    string Load(string saveId);
    string[] ListSaveIds();
    bool Exists(string saveId);
    long GetLastWriteTimeUtcTicks(string saveId);
    void Delete(string saveId);
}
