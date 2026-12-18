using Google.Apis.Json;
using Google.Apis.Util.Store;

namespace PleskBackup.Core;

/// Google token store that keeps the token encrypted with DPAPI instead of plain JSON on disk.
public class ProtectedDataStore : IDataStore
{
    readonly string _folder;
    public ProtectedDataStore(string folder) { _folder = folder; Directory.CreateDirectory(folder); }

    string FileFor(string key) => Path.Combine(_folder, $"{Safe(key)}.dat");

    public Task StoreAsync<T>(string key, T value)
    {
        var json = NewtonsoftJsonSerializer.Instance.Serialize(value);
        File.WriteAllText(FileFor(key), Crypto.Protect(json));
        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        var f = FileFor(key);
        if (!File.Exists(f)) return Task.FromResult(default(T));
        try
        {
            var json = Crypto.Unprotect(File.ReadAllText(f));
            return Task.FromResult(NewtonsoftJsonSerializer.Instance.Deserialize<T>(json));
        }
        catch { return Task.FromResult(default(T)); } // e.g. copied from another Windows user -> must reconnect
    }

    public Task DeleteAsync<T>(string key)
    {
        var f = FileFor(key);
        if (File.Exists(f)) File.Delete(f);
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        foreach (var f in Directory.GetFiles(_folder)) File.Delete(f);
        return Task.CompletedTask;
    }

    static string Safe(string s) => string.Join("_", s.Split(Path.GetInvalidFileNameChars()));
}
