using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;
using System.Xml.Linq;
using PleskBackup.Data;

namespace PleskBackup.Core;

/// The two Windows tasks behind the schedule (both run "--due" as the signed-in user, because DPAPI
/// secrets can only be read by that user):
///  - Check: every 15 minutes, never wakes the PC. Catches missed slots.
///  - Wake:  at the plan times only, allowed to wake the PC from sleep.
public static class WindowsTasks
{
    public static string Prefix = "PleskBackup"; // changed by tests only
    static string CheckTask => Prefix + " Check";
    static string WakeTask => Prefix + " Wake";
    static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public enum State { Off, On, OtherPath }

    public static State GetState()
    {
        var (code, xml) = Run("/Query", "/TN", CheckTask, "/XML");
        if (code != 0) return State.Off;
        return xml.Contains(new XText(Environment.ProcessPath).ToString(), StringComparison.OrdinalIgnoreCase) ? State.On : State.OtherPath;
    }

    public static void Enable()
    {
        Create(CheckTask, false, new XElement(Ns + "TimeTrigger",
            new XElement(Ns + "Repetition", new XElement(Ns + "Interval", "PT15M")),
            new XElement(Ns + "StartBoundary", "2026-01-01T00:00:00"),
            new XElement(Ns + "Enabled", "true")));
        SyncWake();
    }

    public static void Disable()
    {
        Delete(CheckTask);
        Delete(WakeTask);
    }

    /// Call after plans or their databases changed.
    public static void SyncIfEnabled() { if (GetState() == State.On) SyncWake(); }

    static void SyncWake()
    {
        var used = Repo.GetActiveDatabases().Where(d => d.PlanId != null).Select(d => d.PlanId.Value).ToHashSet();
        var triggers = Repo.GetPlans().Where(p => p.IsActive && used.Contains(p.Id)).SelectMany(Triggers)
            .DistinctBy(t => t.ToString()).Take(48).ToArray(); // Windows allows 48 triggers per task
        if (triggers.Length == 0) Delete(WakeTask);
        else Create(WakeTask, true, triggers);
    }

    static IEnumerable<XElement> Triggers(Plan p)
    {
        foreach (var t in PlanClock.ParseTimes(p.Times))
            yield return new XElement(Ns + "CalendarTrigger",
                new XElement(Ns + "StartBoundary", $@"2026-01-01T{t:hh\:mm}:00"),
                new XElement(Ns + "Enabled", "true"),
                p.Kind switch
                {
                    PlanKind.Weekly => new XElement(Ns + "ScheduleByWeek", new XElement(Ns + "WeeksInterval", 1),
                        new XElement(Ns + "DaysOfWeek", PlanClock.ParseDays(p.WeekDays).OrderBy(d => d).Select(d => new XElement(Ns + d.ToString())))),
                    PlanKind.Monthly => new XElement(Ns + "ScheduleByMonth",
                        new XElement(Ns + "DaysOfMonth", new XElement(Ns + "Day", p.MonthDay),
                            p.MonthDay > 28 ? new XElement(Ns + "Day", "Last") : null), // shorter months
                        new XElement(Ns + "Months", CultureInfo.InvariantCulture.DateTimeFormat.MonthNames
                            .Where(m => m != "").Select(m => new XElement(Ns + m)))),
                    _ => new XElement(Ns + "ScheduleByDay", new XElement(Ns + "DaysInterval", 1))
                });
    }

    static void Create(string name, bool wake, params XElement[] triggers)
    {
        var exe = Environment.ProcessPath;
        var xml = new XDocument(new XDeclaration("1.0", "UTF-16", null), new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "Triggers", triggers),
            new XElement(Ns + "Principals", new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                new XElement(Ns + "UserId", WindowsIdentity.GetCurrent().User.Value),
                new XElement(Ns + "LogonType", "InteractiveToken"),
                new XElement(Ns + "RunLevel", "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new XElement(Ns + "StartWhenAvailable", "true"),
                new XElement(Ns + "WakeToRun", wake ? "true" : "false"),
                new XElement(Ns + "ExecutionTimeLimit", "PT12H")),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", exe),
                    new XElement(Ns + "Arguments", "--due"),
                    new XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(exe))))));

        var file = Path.Combine(Path.GetTempPath(), $"pleskbackup_{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(file, xml.Declaration + Environment.NewLine + xml, System.Text.Encoding.Unicode);
            var (code, output) = Run("/Create", "/TN", name, "/XML", file, "/F");
            if (code != 0) throw new Exception(T("Could not create the Windows task: {0}", output.Trim()));
        }
        finally { File.Delete(file); }
    }

    static void Delete(string name)
    {
        if (Run("/Query", "/TN", name).code != 0) return;
        var (code, output) = Run("/Delete", "/TN", name, "/F");
        if (code != 0) throw new Exception(T("Could not delete the Windows task: {0}", output.Trim()));
    }

    static (int code, string output) Run(params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        var err = p.StandardError.ReadToEndAsync();
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, text + err.Result);
    }
}
