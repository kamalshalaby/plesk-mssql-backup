namespace PleskBackup.Core;

public static class FileLog
{
    public const int KeepDays = 30;
    static readonly object _lock = new();
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "logs");

    public static void Write(string msg)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, $"{DateTime.Now:yyyy-MM-dd}.log"),
                    $"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }

    /// Deletes logs and screenshots older than KeepDays. Called at every start, also by the schedule.
    public static void DeleteOld()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            var limit = DateTime.Now.AddDays(-KeepDays);
            var shots = Path.Combine(Folder, "screenshots");
            var files = Directory.GetFiles(Folder, "*.log")
                .Concat(Directory.Exists(shots) ? Directory.GetFiles(shots, "*.png") : Array.Empty<string>());
            foreach (var f in files)
                if (File.GetLastWriteTime(f) < limit)
                    try { File.Delete(f); } catch { /* next time */ }
        }
        catch { }
    }

    /// Browser errors repeat the same lines hundreds of times; the first ones say what happened.
    public static string Brief(string error)
    {
        var lines = (error ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(Environment.NewLine, lines.Take(5)) + (lines.Length > 5 ? " ..." : "");
    }
}
