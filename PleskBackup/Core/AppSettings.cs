using PleskBackup.Data;

namespace PleskBackup.Core;

public static class AppSettings
{
    public static string OutputFolder
    {
        get => Repo.GetSetting("OutputFolder", Path.Combine(AppContext.BaseDirectory, "Backups"));
        set => Repo.SetSetting("OutputFolder", value);
    }

    public static bool ShowBrowser
    {
        get => Repo.GetSetting("ShowBrowser", "0") == "1";
        set => Repo.SetSetting("ShowBrowser", value ? "1" : "0");
    }

    /// false = the local file is deleted after it was uploaded successfully to every enabled destination.
    public static bool KeepLocalCopy
    {
        get => Repo.GetSetting("KeepLocalCopy", "1") == "1";
        set => Repo.SetSetting("KeepLocalCopy", value ? "1" : "0");
    }

    public static int TimeoutMinutes
    {
        get => int.TryParse(Repo.GetSetting("TimeoutMinutes", "15"), out var m) ? m : 15;
        set => Repo.SetSetting("TimeoutMinutes", value.ToString());
    }
}
