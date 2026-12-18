namespace PleskBackup.Data;

public class ServerInfo
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Url { get; set; }
    public string Username { get; set; }
    public string PasswordEnc { get; set; }
    public bool IsActive { get; set; } = true;

    // own FTP for this server (all encrypted with DPAPI); when FtpOwn is off the global FTP is used
    public bool FtpOwn { get; set; }
    public string FtpHostEnc { get; set; }
    public int FtpPort { get; set; } = 21;
    public string FtpUserEnc { get; set; }
    public string FtpPassEnc { get; set; }
    public string FtpRoot { get; set; }
    public bool FtpPlain { get; set; }  // allow FTP without TLS

    public override string ToString() => Name;
}

public class DbInfo
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public string DbName { get; set; }
    public string DumpUrl { get; set; }
    public string DriveFolder { get; set; }
    public bool UploadToDrive { get; set; }
    public bool IsActive { get; set; } = true;

    public int? PlanId { get; set; }
    public DateTime? PlanSince { get; set; } // slots before this moment are not considered "missed"

    // joined
    public string ServerName { get; set; }
    public string PlanName { get; set; }
}

public static class PlanKind
{
    public const string Daily = "Daily";
    public const string Weekly = "Weekly";
    public const string Monthly = "Monthly";
}

/// When a group of databases is backed up, how often a failure is retried and how many copies are kept.
public class Plan
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Kind { get; set; } = PlanKind.Daily;
    public string Times { get; set; } = "03:00";     // "03:00,15:00"
    public string WeekDays { get; set; } = "5";      // DayOfWeek numbers, weekly plans only
    public int MonthDay { get; set; } = 1;           // monthly plans only; 31 = last day of shorter months
    public int MaxAttempts { get; set; } = 3;
    public bool RetentionOn { get; set; }            // off until the user reviewed the numbers
    public int KeepLocal { get; set; } = 3;
    public int KeepDrive { get; set; } = 14;
    public int KeepFtp { get; set; } = 7;
    public bool IsActive { get; set; } = true;
    public DateTime? ChangedAt { get; set; }         // last change of the timing / activation

    public override string ToString() => Name;
}

public class BackupRun
{
    public int Id { get; set; }
    public int DatabaseId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string LocalPath { get; set; }
    public long SizeBytes { get; set; }
    public string Status { get; set; }      // Running | Success | Failed
    public string DriveFileId { get; set; }
    public string FtpPath { get; set; }
    public bool LocalDeleted { get; set; }
    public string Error { get; set; }

    // scheduling: SlotAt is null for manual runs
    public DateTime? SlotAt { get; set; }
    public int Attempt { get; set; } = 1;
    public DateTime? NextRetryAt { get; set; }
    public bool PendingDrive { get; set; }  // the dump is fine but this upload is still missing
    public bool PendingFtp { get; set; }
    public bool Alerted { get; set; }

    // retention
    public bool DriveDeleted { get; set; }
    public bool FtpDeleted { get; set; }
    public string FtpTargetEnc { get; set; } // which FTP account holds FtpPath

    public bool IsComplete => Status == RunStatus.Success && !PendingDrive && !PendingFtp;

    // joined
    public string DbName { get; set; }
    public string ServerName { get; set; }
}

public static class RunStatus
{
    public const string Running = "Running";
    public const string Success = "Success";
    public const string Failed = "Failed";
}
