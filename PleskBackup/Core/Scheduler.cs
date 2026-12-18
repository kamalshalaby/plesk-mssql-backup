using PleskBackup.Data;

namespace PleskBackup.Core;

/// One piece of work for BackupEngine. Manual runs have no Slot and are never retried.
public class BackupJob
{
    public DbInfo Db { get; init; }
    public DateTime? Slot { get; init; }
    public int Attempt { get; init; } = 1;
    public int MaxAttempts { get; init; } = 1;
    public int UploadRunId { get; init; }  // > 0: the dump exists, only its missing uploads are repeated
}

/// Decides what is due. Started every 15 minutes by Task Scheduler (--due).
public static class Scheduler
{
    public const int RetryMinutes = 15;

    public record PlannedDb(DbInfo Db, Plan Plan, DateTime Slot, BackupRun Run);

    /// Every scheduled database with its current slot, as long as that slot isn't covered yet.
    static List<PlannedDb> OpenSlots(DateTime now)
    {
        var plans = Repo.GetPlans().Where(p => p.IsActive).ToDictionary(p => p.Id);
        var open = new List<PlannedDb>();
        foreach (var db in Repo.GetActiveDatabases())
        {
            if (db.PlanId is not { } pid || !plans.TryGetValue(pid, out var plan)) continue;
            try
            {
                if (PlanClock.LastSlot(plan, now) is not { } slot) continue;
                if (slot < db.PlanSince || slot < plan.ChangedAt) continue;

                // covered by any complete backup since then, including a manual one
                if (Repo.GetLastComplete(db.Id) is { } last && (last.StartedAt >= slot || last.SlotAt == slot)) continue;
                open.Add(new(db, plan, slot, Repo.GetSlotRun(db.Id, slot)));
            }
            catch (FormatException ex) { FileLog.Write($"[{plan.Name}] " + T("Invalid time: {0}", ex.Message)); }
        }
        return open;
    }

    public static List<BackupJob> GetDueJobs(DateTime now)
    {
        var jobs = new List<BackupJob>();
        foreach (var (db, plan, slot, run) in OpenSlots(now))
        {
            if (run != null && (run.Attempt >= plan.MaxAttempts || run.NextRetryAt > now)) continue;
            bool uploadOnly = run is { Status: RunStatus.Success } && !run.LocalDeleted && File.Exists(run.LocalPath);
            jobs.Add(new BackupJob
            {
                Db = db, Slot = slot, MaxAttempts = plan.MaxAttempts,
                Attempt = (run?.Attempt ?? 0) + 1,
                UploadRunId = uploadOnly ? run.Id : 0
            });
        }
        return jobs;
    }

    /// When the earliest waiting retry is due, or null when nothing waits.
    public static DateTime? NextRetry(DateTime now) =>
        OpenSlots(now).Where(o => o.Run != null && o.Run.Attempt < o.Plan.MaxAttempts)
            .Select(o => (DateTime?)(o.Run.NextRetryAt ?? now)).Min();

    /// Slots whose attempts are all used up.
    public static List<PlannedDb> GivenUp(DateTime now) =>
        OpenSlots(now).Where(o => o.Run != null && o.Run.Attempt >= o.Plan.MaxAttempts).ToList();

    /// Entry point of "PleskBackup.exe --due". Stays alive between retries, so they also happen
    /// when the PC was woken up only for this run.
    public static async Task<int> RunDueAsync(CancellationToken ct = default)
    {
        await Task.Delay(2000, ct); // a trigger may fire a few milliseconds before the slot
        KeepAwake awake = null;
        int failed = 0;
        try
        {
            while (true)
            {
                using (var runLock = RunLock.TryAcquire())
                {
                    if (runLock == null) return 0; // another run is active; the next tick checks again
                    var jobs = GetDueJobs(DateTime.Now);
                    if (jobs.Count > 0)
                    {
                        awake ??= new KeepAwake();
                        failed = await new BackupEngine { ForceHeadless = true }.RunJobsAsync(jobs, ct);
                    }
                    await Alerts.ProcessAsync(ct);
                }

                if (NextRetry(DateTime.Now) is not { } next) return failed;
                awake ??= new KeepAwake();
                var wait = next - DateTime.Now + TimeSpan.FromSeconds(1);
                if (wait < TimeSpan.FromSeconds(5)) wait = TimeSpan.FromSeconds(5);
                await Task.Delay(wait, ct);
            }
        }
        finally { awake?.Dispose(); }
    }
}
