using Dapper;

namespace PleskBackup.Data;

public static class Repo
{
    // ---------- Servers ----------
    public static List<ServerInfo> GetServers()
    {
        using var cn = Db.Open();
        return cn.Query<ServerInfo>("SELECT * FROM Servers ORDER BY Name").ToList();
    }

    public static ServerInfo GetServer(int id)
    {
        using var cn = Db.Open();
        return cn.QueryFirstOrDefault<ServerInfo>("SELECT * FROM Servers WHERE Id=@id", new { id });
    }

    public static int SaveServer(ServerInfo s)
    {
        using var cn = Db.Open();
        if (s.Id == 0)
            return cn.ExecuteScalar<int>(@"INSERT INTO Servers(Name,Url,Username,PasswordEnc,IsActive,
                    FtpOwn,FtpHostEnc,FtpPort,FtpUserEnc,FtpPassEnc,FtpRoot,FtpPlain)
                VALUES(@Name,@Url,@Username,@PasswordEnc,@IsActive,
                    @FtpOwn,@FtpHostEnc,@FtpPort,@FtpUserEnc,@FtpPassEnc,@FtpRoot,@FtpPlain); SELECT last_insert_rowid();", s);
        cn.Execute(@"UPDATE Servers SET Name=@Name,Url=@Url,Username=@Username,
                PasswordEnc=@PasswordEnc,IsActive=@IsActive,
                FtpOwn=@FtpOwn,FtpHostEnc=@FtpHostEnc,FtpPort=@FtpPort,FtpUserEnc=@FtpUserEnc,
                FtpPassEnc=@FtpPassEnc,FtpRoot=@FtpRoot,FtpPlain=@FtpPlain WHERE Id=@Id", s);
        return s.Id;
    }

    public static void DeleteServer(int id)
    {
        using var cn = Db.Open();
        cn.Execute("DELETE FROM Servers WHERE Id=@id", new { id });
    }

    // ---------- Databases ----------
    const string DbSelect = @"SELECT d.*, s.Name AS ServerName, p.Name AS PlanName
        FROM Databases d JOIN Servers s ON s.Id = d.ServerId LEFT JOIN Plans p ON p.Id = d.PlanId";

    public static List<DbInfo> GetDatabases()
    {
        using var cn = Db.Open();
        return cn.Query<DbInfo>(DbSelect + " ORDER BY s.Name, d.DbName").ToList();
    }

    public static List<DbInfo> GetActiveDatabases()
    {
        using var cn = Db.Open();
        return cn.Query<DbInfo>(DbSelect + " WHERE d.IsActive=1 AND s.IsActive=1 ORDER BY s.Name, d.DbName").ToList();
    }

    public static List<DbInfo> GetDatabasesByIds(IEnumerable<int> ids)
    {
        using var cn = Db.Open();
        return cn.Query<DbInfo>(DbSelect + " WHERE d.Id IN @ids ORDER BY s.Name, d.DbName", new { ids }).ToList();
    }

    public static int SaveDatabase(DbInfo d)
    {
        using var cn = Db.Open();
        // a new plan (or re-activation) starts from now, so old slots don't all run at once
        var old = cn.QueryFirstOrDefault<DbInfo>("SELECT * FROM Databases WHERE Id=@Id", d);
        bool restart = old == null || old.PlanId != d.PlanId || (!old.IsActive && d.IsActive);
        d.PlanSince = d.PlanId == null ? null : restart ? DateTime.Now : old.PlanSince;

        if (d.Id == 0)
            return cn.ExecuteScalar<int>(@"INSERT INTO Databases(ServerId,DbName,DumpUrl,DriveFolder,UploadToDrive,IsActive,PlanId,PlanSince)
                VALUES(@ServerId,@DbName,@DumpUrl,@DriveFolder,@UploadToDrive,@IsActive,@PlanId,@PlanSince); SELECT last_insert_rowid();", d);
        cn.Execute(@"UPDATE Databases SET ServerId=@ServerId,DbName=@DbName,DumpUrl=@DumpUrl,
                DriveFolder=@DriveFolder,UploadToDrive=@UploadToDrive,IsActive=@IsActive,
                PlanId=@PlanId,PlanSince=@PlanSince WHERE Id=@Id", d);
        return d.Id;
    }

    public static void SetPlan(IEnumerable<int> databaseIds, int? planId)
    {
        using var cn = Db.Open();
        cn.Execute(@"UPDATE Databases SET PlanId=@planId, PlanSince=CASE WHEN @planId IS NULL THEN NULL ELSE @now END
            WHERE Id IN @databaseIds AND PlanId IS NOT @planId", new { databaseIds, planId, now = DateTime.Now });
    }

    public static void DeleteDatabase(int id)
    {
        using var cn = Db.Open();
        cn.Execute("DELETE FROM Databases WHERE Id=@id", new { id });
    }

    // ---------- Plans ----------
    public static List<Plan> GetPlans()
    {
        using var cn = Db.Open();
        return cn.Query<Plan>("SELECT * FROM Plans ORDER BY Id").ToList();
    }

    public static Plan GetPlan(int id)
    {
        using var cn = Db.Open();
        return cn.QueryFirstOrDefault<Plan>("SELECT * FROM Plans WHERE Id=@id", new { id });
    }

    public static int SavePlan(Plan p)
    {
        using var cn = Db.Open();
        var old = cn.QueryFirstOrDefault<Plan>("SELECT * FROM Plans WHERE Id=@Id", p);
        bool timing = old == null || old.Kind != p.Kind || old.Times != p.Times || old.WeekDays != p.WeekDays
            || old.MonthDay != p.MonthDay || (!old.IsActive && p.IsActive);
        p.ChangedAt = timing ? DateTime.Now : old.ChangedAt;

        if (p.Id == 0)
            return cn.ExecuteScalar<int>(@"INSERT INTO Plans(Name,Kind,Times,WeekDays,MonthDay,MaxAttempts,RetentionOn,KeepLocal,KeepDrive,KeepFtp,IsActive,ChangedAt)
                VALUES(@Name,@Kind,@Times,@WeekDays,@MonthDay,@MaxAttempts,@RetentionOn,@KeepLocal,@KeepDrive,@KeepFtp,@IsActive,@ChangedAt);
                SELECT last_insert_rowid();", p);
        cn.Execute(@"UPDATE Plans SET Name=@Name,Kind=@Kind,Times=@Times,WeekDays=@WeekDays,MonthDay=@MonthDay,
                MaxAttempts=@MaxAttempts,RetentionOn=@RetentionOn,KeepLocal=@KeepLocal,KeepDrive=@KeepDrive,
                KeepFtp=@KeepFtp,IsActive=@IsActive,ChangedAt=@ChangedAt WHERE Id=@Id", p);
        return p.Id;
    }

    public static void DeletePlan(int id)
    {
        using var cn = Db.Open();
        using var tx = cn.BeginTransaction();
        cn.Execute("UPDATE Databases SET PlanId=NULL, PlanSince=NULL WHERE PlanId=@id", new { id }, tx);
        cn.Execute("DELETE FROM Plans WHERE Id=@id", new { id }, tx);
        tx.Commit();
    }

    static readonly (string en, string ar)[] StarterPlans =
        { ("Critical", "حرجة"), ("Daily", "يومية"), ("Weekly", "أسبوعية"), ("Monthly", "شهرية") };

    /// Renames the starter plans to the UI language. Names the user changed are left alone.
    public static void TranslateStarterPlans(bool arabic)
    {
        using var cn = Db.Open();
        foreach (var (en, ar) in StarterPlans)
            cn.Execute("UPDATE Plans SET Name=@to WHERE Name=@from", new { from = arabic ? en : ar, to = arabic ? ar : en });
    }

    // ---------- Backup runs ----------
    public static int StartRun(int databaseId, DateTime? slotAt = null, int attempt = 1)
    {
        using var cn = Db.Open();
        return cn.ExecuteScalar<int>(@"INSERT INTO BackupRuns(DatabaseId,StartedAt,Status,SlotAt,Attempt)
            VALUES(@databaseId,@now,@st,@slotAt,@attempt); SELECT last_insert_rowid();",
            new { databaseId, now = DateTime.Now, st = RunStatus.Running, slotAt, attempt });
    }

    public static void FinishRun(int id, string status, string localPath, long size, string error,
        bool pendingDrive = false, bool pendingFtp = false)
    {
        using var cn = Db.Open();
        cn.Execute(@"UPDATE BackupRuns SET FinishedAt=@now,Status=@status,LocalPath=@localPath,
            SizeBytes=@size,Error=@error,PendingDrive=@pendingDrive,PendingFtp=@pendingFtp WHERE Id=@id",
            new { id, now = DateTime.Now, status, localPath, size, error, pendingDrive, pendingFtp });
    }

    public static BackupRun GetRun(int id)
    {
        using var cn = Db.Open();
        return cn.QueryFirstOrDefault<BackupRun>("SELECT * FROM BackupRuns WHERE Id=@id", new { id });
    }

    /// Latest attempt for one scheduled slot.
    public static BackupRun GetSlotRun(int databaseId, DateTime slotAt)
    {
        using var cn = Db.Open();
        return cn.QueryFirstOrDefault<BackupRun>(@"SELECT * FROM BackupRuns
            WHERE DatabaseId=@databaseId AND SlotAt=@slotAt ORDER BY Id DESC LIMIT 1", new { databaseId, slotAt });
    }

    /// Latest backup that reached every destination it had to.
    public static BackupRun GetLastComplete(int databaseId)
    {
        using var cn = Db.Open();
        return cn.QueryFirstOrDefault<BackupRun>(@"SELECT * FROM BackupRuns
            WHERE DatabaseId=@databaseId AND Status='Success' AND PendingDrive=0 AND PendingFtp=0
            ORDER BY StartedAt DESC LIMIT 1", new { databaseId });
    }

    /// Newest first.
    public static List<BackupRun> GetSuccessRuns(int databaseId)
    {
        using var cn = Db.Open();
        return cn.Query<BackupRun>(@"SELECT * FROM BackupRuns WHERE DatabaseId=@databaseId AND Status='Success'
            ORDER BY StartedAt DESC, Id DESC", new { databaseId }).ToList();
    }

    /// Starts a new upload-only attempt on an existing run (its dump file is fine).
    public static void BeginUploadRetry(int id, int attempt)
    {
        using var cn = Db.Open();
        cn.Execute("UPDATE BackupRuns SET Attempt=@attempt, NextRetryAt=NULL, Error=NULL WHERE Id=@id", new { id, attempt });
    }

    public static void SetPending(int id, bool drive, bool ftp)
    {
        using var cn = Db.Open();
        cn.Execute("UPDATE BackupRuns SET PendingDrive=@drive, PendingFtp=@ftp WHERE Id=@id", new { id, drive, ftp });
    }

    public static void SetNextRetry(int id, DateTime? at)
    {
        using var cn = Db.Open();
        cn.Execute("UPDATE BackupRuns SET NextRetryAt=@at WHERE Id=@id", new { id, at });
    }

    /// Only call while holding RunLock: a "Running" row then belongs to a process that died.
    public static void CloseInterruptedRuns()
    {
        using var cn = Db.Open();
        cn.Execute("UPDATE BackupRuns SET Status='Failed', FinishedAt=@now, Error=@error WHERE Status='Running'",
            new { now = DateTime.Now, error = Core.L.T("Interrupted before it finished") });
    }

    public static void SetAlerted(int id) => Exec("UPDATE BackupRuns SET Alerted=1 WHERE Id=@id", id, null);
    public static void SetRunDriveDeleted(int id) => Exec("UPDATE BackupRuns SET DriveDeleted=1 WHERE Id=@id", id, null);
    public static void SetRunFtpDeleted(int id) => Exec("UPDATE BackupRuns SET FtpDeleted=1 WHERE Id=@id", id, null);

    public static void SetRunDrive(int id, string driveFileId) =>
        Exec("UPDATE BackupRuns SET DriveFileId=@v WHERE Id=@id", id, driveFileId);

    public static void SetRunFtp(int id, string ftpPath, string targetEnc)
    {
        using var cn = Db.Open();
        cn.Execute("UPDATE BackupRuns SET FtpPath=@ftpPath, FtpTargetEnc=@targetEnc WHERE Id=@id", new { id, ftpPath, targetEnc });
    }

    public static void SetRunLocalDeleted(int id) =>
        Exec("UPDATE BackupRuns SET LocalDeleted=1 WHERE Id=@id", id, null);

    /// Appends an error note ("Drive: ..." / "FTP: ...") without losing an earlier one.
    public static void AddRunError(int id, string error) =>
        Exec(@"UPDATE BackupRuns SET Error = CASE WHEN Error IS NULL OR Error='' THEN @v
               ELSE Error || ' | ' || @v END WHERE Id=@id", id, error);

    static void Exec(string sql, int id, string v)
    {
        using var cn = Db.Open();
        cn.Execute(sql, new { id, v });
    }

    public static List<BackupRun> GetRecentRuns(int top = 300)
    {
        using var cn = Db.Open();
        return cn.Query<BackupRun>(@"SELECT r.*, d.DbName, s.Name AS ServerName
            FROM BackupRuns r
            JOIN Databases d ON d.Id = r.DatabaseId
            JOIN Servers s ON s.Id = d.ServerId
            ORDER BY r.Id DESC LIMIT @top", new { top }).ToList();
    }

    // ---------- Settings ----------
    public static string GetSetting(string key, string def = null)
    {
        using var cn = Db.Open();
        return cn.QueryFirstOrDefault<string>("SELECT Value FROM Settings WHERE Key=@key", new { key }) ?? def;
    }

    public static void SetSetting(string key, string value)
    {
        using var cn = Db.Open();
        cn.Execute(@"INSERT INTO Settings(Key,Value) VALUES(@key,@value)
            ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value", new { key, value });
    }
}
