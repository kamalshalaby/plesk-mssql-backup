using PleskBackup.Core;
using PleskBackup.Data;
using PleskBackup.UI;

namespace PleskBackup;

static class Program
{
    /// Usage:
    ///   PleskBackup.exe                 -> opens the UI
    ///   PleskBackup.exe --run all       -> backs up all active databases
    ///   PleskBackup.exe --run 3,5,8     -> backs up databases with these Ids
    ///   PleskBackup.exe --due           -> runs only what the plans say is due (used by Task Scheduler)
    [STAThread]
    static int Main(string[] args)
    {
        Db.Init();
        FileLog.DeleteOld();

        if (args.Length > 0 && args[0].Equals("--run", StringComparison.OrdinalIgnoreCase))
            return RunHeadless(args.Length > 1 ? args[1] : "all");

        if (args.Length > 0 && args[0].Equals("--due", StringComparison.OrdinalIgnoreCase))
            return RunDue();

        ApplicationConfiguration.Initialize();
        // the window is rebuilt when the language changes, because the whole layout is mirrored
        var form = new MainForm();
        while (form != null)
        {
            Application.Run(form);
            form = form.Reopen;
        }
        return 0;
    }

    static int RunDue()
    {
        try { return Scheduler.RunDueAsync().GetAwaiter().GetResult() == 0 ? 0 : 1; }
        catch (Exception ex)
        {
            FileLog.Write(T("Scheduled run failed: ") + ex);
            return 2;
        }
    }

    static int RunHeadless(string scope)
    {
        try
        {
            var dbs = scope.Equals("all", StringComparison.OrdinalIgnoreCase)
                ? Repo.GetActiveDatabases()
                : Repo.GetDatabasesByIds(scope.Split(',').Select(int.Parse));

            using var runLock = RunLock.TryAcquire();
            if (runLock == null) { FileLog.Write(T("Another backup is already running. This run was cancelled.")); return 3; }
            var failed = new BackupEngine().RunAsync(dbs).GetAwaiter().GetResult();
            return failed == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            FileLog.Write(T("Run failed: ") + ex);
            return 2;
        }
    }
}
