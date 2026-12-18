using Microsoft.Data.Sqlite;

namespace PleskBackup.Data;

public static class Db
{
    public static string DataFolder => Path.Combine(AppContext.BaseDirectory, "data");
    public static string FilePath => Path.Combine(DataFolder, "pleskbackup.db");

    public static SqliteConnection Open()
    {
        var cn = new SqliteConnection($"Data Source={FilePath}");
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys = ON;";
        cmd.ExecuteNonQuery();
        return cn;
    }

    public static void Init()
    {
        Directory.CreateDirectory(DataFolder);
        using var cn = Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS Servers (
    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
    Name        TEXT NOT NULL,
    Url         TEXT NOT NULL,
    Username    TEXT NOT NULL,
    PasswordEnc TEXT NOT NULL,
    IsActive    INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS Databases (
    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
    ServerId      INTEGER NOT NULL REFERENCES Servers(Id) ON DELETE CASCADE,
    DbName        TEXT NOT NULL,
    DumpUrl       TEXT NOT NULL,
    DriveFolder   TEXT,
    UploadToDrive INTEGER NOT NULL DEFAULT 1,
    IsActive      INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS Plans (
    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
    Name        TEXT NOT NULL,
    Kind        TEXT NOT NULL,               -- Daily | Weekly | Monthly
    Times       TEXT NOT NULL,               -- 'HH:mm,HH:mm'
    WeekDays    TEXT NOT NULL DEFAULT '5',   -- 0=Sunday .. 6=Saturday
    MonthDay    INTEGER NOT NULL DEFAULT 1,
    MaxAttempts INTEGER NOT NULL DEFAULT 3,
    RetentionOn INTEGER NOT NULL DEFAULT 0,
    KeepLocal   INTEGER NOT NULL DEFAULT 3,
    KeepDrive   INTEGER NOT NULL DEFAULT 14,
    KeepFtp     INTEGER NOT NULL DEFAULT 7,
    IsActive    INTEGER NOT NULL DEFAULT 1,
    ChangedAt   TEXT
);

CREATE TABLE IF NOT EXISTS BackupRuns (
    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
    DatabaseId  INTEGER NOT NULL REFERENCES Databases(Id) ON DELETE CASCADE,
    StartedAt   TEXT NOT NULL,
    FinishedAt  TEXT,
    LocalPath   TEXT,
    SizeBytes   INTEGER NOT NULL DEFAULT 0,
    Status      TEXT NOT NULL,
    DriveFileId TEXT,
    Error       TEXT
);
CREATE INDEX IF NOT EXISTS IX_BackupRuns_Db ON BackupRuns(DatabaseId, StartedAt);

CREATE TABLE IF NOT EXISTS Settings (
    Key   TEXT PRIMARY KEY,
    Value TEXT
);";
        cmd.ExecuteNonQuery();

        // ---- migrations for existing databases ----
        AddColumnIfMissing(cn, "BackupRuns", "FtpPath", "TEXT");
        AddColumnIfMissing(cn, "BackupRuns", "LocalDeleted", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(cn, "Servers", "FtpOwn", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(cn, "Servers", "FtpHostEnc", "TEXT");
        AddColumnIfMissing(cn, "Servers", "FtpPort", "INTEGER NOT NULL DEFAULT 21");
        AddColumnIfMissing(cn, "Servers", "FtpUserEnc", "TEXT");
        AddColumnIfMissing(cn, "Servers", "FtpPassEnc", "TEXT");
        AddColumnIfMissing(cn, "Servers", "FtpRoot", "TEXT");
        AddColumnIfMissing(cn, "Servers", "FtpPlain", "INTEGER NOT NULL DEFAULT 0");

        AddColumnIfMissing(cn, "Databases", "PlanId", "INTEGER");
        AddColumnIfMissing(cn, "Databases", "PlanSince", "TEXT");
        AddColumnIfMissing(cn, "BackupRuns", "SlotAt", "TEXT");
        AddColumnIfMissing(cn, "BackupRuns", "Attempt", "INTEGER NOT NULL DEFAULT 1");
        AddColumnIfMissing(cn, "BackupRuns", "NextRetryAt", "TEXT");
        AddColumnIfMissing(cn, "BackupRuns", "PendingDrive", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(cn, "BackupRuns", "PendingFtp", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(cn, "BackupRuns", "Alerted", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(cn, "BackupRuns", "DriveDeleted", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(cn, "BackupRuns", "FtpDeleted", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(cn, "BackupRuns", "FtpTargetEnc", "TEXT");

        // Schedules was never used by any version; Plans replaced it
        Execute(cn, "DROP TABLE IF EXISTS Schedules");
        SeedPlans(cn);

        // versions before the English UI created the starter plans with Arabic names
        using var lang = cn.CreateCommand();
        lang.CommandText = "INSERT OR IGNORE INTO Settings(Key,Value) VALUES('Language','en')";
        if (lang.ExecuteNonQuery() > 0) Repo.TranslateStarterPlans(false);
    }

    /// Four starter plans, created once (they don't come back if the user deletes them).
    static void SeedPlans(SqliteConnection cn)
    {
        using var tx = cn.BeginTransaction();
        using var cmd = cn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO Settings(Key,Value) VALUES('PlansSeeded','1')";
        if (cmd.ExecuteNonQuery() > 0)
        {
            cmd.CommandText = @"INSERT INTO Plans(Name,Kind,Times,WeekDays,MonthDay,KeepLocal,KeepDrive,KeepFtp) VALUES
                ('Critical','Daily','03:00,15:00','5',1,4,28,14),
                ('Daily','Daily','03:00','5',1,3,14,7),
                ('Weekly','Weekly','04:00','5',1,1,8,4),
                ('Monthly','Monthly','04:00','5',1,1,12,3)";
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    static void Execute(SqliteConnection cn, string sql)
    {
        using var cmd = cn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    static void AddColumnIfMissing(SqliteConnection cn, string table, string column, string type)
    {
        using var check = cn.CreateCommand();
        check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}'";
        if (Convert.ToInt32(check.ExecuteScalar()) > 0) return;
        using var alter = cn.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {type}";
        alter.ExecuteNonQuery();
    }
}
