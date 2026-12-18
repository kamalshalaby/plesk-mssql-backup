using PleskBackup.Data;

namespace PleskBackup.Core;

/// Only one backup run at a time, whether started from the UI or by Task Scheduler.
/// A locked file (not a Mutex): it may be released from any thread, and Windows frees it if the process dies.
public sealed class RunLock : IDisposable
{
    readonly FileStream _file;
    RunLock(FileStream file) => _file = file;

    /// null = another run is in progress.
    public static RunLock TryAcquire()
    {
        FileStream f;
        try
        {
            f = new FileStream(Path.Combine(Db.DataFolder, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) { return null; }
        try { Repo.CloseInterruptedRuns(); }
        catch { f.Dispose(); throw; }
        return new RunLock(f);
    }

    public void Dispose() => _file.Dispose();
}
