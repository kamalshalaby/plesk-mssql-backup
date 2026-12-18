using PleskBackup.Data;

namespace PleskBackup.Core;

/// Keeps the newest N copies per database and place. Only touches files recorded in BackupRuns,
/// and N is never below 1, so the latest good copy always stays.
public static class Retention
{
    public record Expired(List<BackupRun> Local, List<BackupRun> Drive, List<BackupRun> Ftp)
    {
        public int Count => Local.Count + Drive.Count + Ftp.Count;
    }

    public static Expired Find(Plan plan, int databaseId)
    {
        var runs = Repo.GetSuccessRuns(databaseId); // newest first
        // files the user removed by hand don't count as copies
        var local = runs.Where(r => !r.LocalDeleted && !string.IsNullOrEmpty(r.LocalPath) && File.Exists(r.LocalPath)).ToList();
        var drive = runs.Where(r => !r.DriveDeleted && !string.IsNullOrEmpty(r.DriveFileId)).ToList();
        var ftp = runs.Where(r => !r.FtpDeleted && !string.IsNullOrEmpty(r.FtpPath)).ToList();
        return new(Older(local, plan.KeepLocal, r => r.LocalPath),
                   Older(drive, plan.KeepDrive, r => r.DriveFileId),
                   Older(ftp, plan.KeepFtp, r => r.FtpPath));
    }

    static List<BackupRun> Older(List<BackupRun> newestFirst, int keep, Func<BackupRun, string> file)
    {
        keep = Math.Max(1, keep);
        var kept = newestFirst.Take(keep).Select(file).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return newestFirst.Skip(keep).Where(r => !kept.Contains(file(r))).ToList();
    }

    /// Called after a complete backup only: while uploads are failing nothing is deleted anywhere.
    /// Problems are logged and never fail the backup.
    public static async Task ApplyAsync(DbInfo db, ServerInfo server, Action<string> log, CancellationToken ct)
    {
        try
        {
            if (db.PlanId is not { } pid || Repo.GetPlan(pid) is not { RetentionOn: true } plan) return;
            var old = Find(plan, db.Id);

            foreach (var r in old.Local)
            {
                try
                {
                    File.Delete(r.LocalPath);
                    Repo.SetRunLocalDeleted(r.Id);
                    log($"[{db.DbName}] " + T("Old copy deleted from this PC: {0}", Path.GetFileName(r.LocalPath)));
                }
                catch (Exception ex) { log($"[{db.DbName}] " + T("Could not delete an old copy from this PC: {0}", ex.Message)); }
            }

            if (old.Drive.Count > 0 && GoogleDrive.IsConnected)
            {
                try
                {
                    var byId = old.Drive.ToLookup(r => r.DriveFileId);
                    await GoogleDrive.TrashAsync(byId.Select(g => g.Key), id =>
                    {
                        foreach (var r in byId[id]) Repo.SetRunDriveDeleted(r.Id);
                        log($"[{db.DbName}] " + T("Old copy moved to the Drive trash ({0:yyyy-MM-dd HH:mm})", byId[id].First().StartedAt));
                    }, (_, err) => log($"[{db.DbName}] " + T("Could not delete an old copy from Drive: {0}", err)), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { log($"[{db.DbName}] " + T("Could not delete old copies from Drive: {0}", ex.Message)); }
            }

            var ftp = FtpUploader.For(server);
            if (old.Ftp.Count > 0 && ftp.IsConfigured)
            {
                // the server may use another FTP account now; files on the old one are left alone
                var byPath = old.Ftp.Where(r => string.IsNullOrEmpty(r.FtpTargetEnc) || Crypto.Unprotect(r.FtpTargetEnc) == ftp.Key)
                    .ToLookup(r => r.FtpPath);
                if (byPath.Count == 0) return;
                try
                {
                    await FtpUploader.DeleteAsync(ftp, byPath.Select(g => g.Key), path =>
                    {
                        foreach (var r in byPath[path]) Repo.SetRunFtpDeleted(r.Id);
                        log($"[{db.DbName}] " + T("Old copy deleted from FTP: {0}", Path.GetFileName(path)));
                    }, (_, err) => log($"[{db.DbName}] " + T("Could not delete an old copy from FTP: {0}", err)), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { log($"[{db.DbName}] " + T("Could not delete old copies from FTP: {0}", ex.Message)); }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { log($"[{db.DbName}] " + T("Could not delete old copies: {0}", ex.Message)); }
    }
}
