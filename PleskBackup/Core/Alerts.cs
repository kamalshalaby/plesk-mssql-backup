using System.Globalization;
using System.Net;
using System.Text;
using PleskBackup.Data;

namespace PleskBackup.Core;

/// E-mails sent by the scheduled run: failures after the last attempt, and the optional "all is well" summary.
public static class Alerts
{
    public const string Off = "Off", Daily = "Daily", Weekly = "Weekly";
    const int SummaryHour = 9;

    public static string SummaryMode
    {
        get => Repo.GetSetting("SummaryMode", Off);
        set
        {
            if (value == SummaryMode) return;
            Repo.SetSetting("SummaryMode", value);
            LastSummary = DateTime.Now; // the first one comes a full period from now
        }
    }

    static DateTime LastSummary
    {
        get => DateTime.TryParse(Repo.GetSetting("SummaryLast", ""), CultureInfo.InvariantCulture, out var d) ? d : DateTime.MinValue;
        set => Repo.SetSetting("SummaryLast", value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
    }

    /// A mail that can't be sent stays unmarked, so the next tick tries again.
    public static async Task ProcessAsync(CancellationToken ct)
    {
        if (!Mailer.Enabled) return;
        try
        {
            var now = DateTime.Now;
            var failures = Scheduler.GivenUp(now).Where(f => !f.Run.Alerted).ToList();
            if (failures.Count > 0)
            {
                await Mailer.SendAsync(T("✖ Backup failed: {0}", string.Join(Comma, failures.Select(f => f.Db.DbName).Take(3)) + (failures.Count > 3 ? "..." : "")),
                    FailureBody(failures), ct);
                foreach (var f in failures) Repo.SetAlerted(f.Run.Id);
                FileLog.Write(T("Failure e-mail sent for {0} database(s)", failures.Count));
            }

            if (SummaryDue(SummaryMode, LastSummary, now))
            {
                var (subject, body) = Summary(now);
                await Mailer.SendAsync(subject, body, ct);
                LastSummary = now;
                FileLog.Write(T("Summary e-mail sent"));
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            FileLog.Write(T("Could not send the e-mail: {0}", ex.InnerException?.Message ?? ex.Message));
        }
    }

    public static bool SummaryDue(string mode, DateTime last, DateTime now) =>
        mode != Off && now.Hour >= SummaryHour && (now.Date - last.Date).TotalDays >= (mode == Weekly ? 7 : 1);

    static string H(string s) => WebUtility.HtmlEncode(s ?? "");
    static string When(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? T("none");

    static string FailureBody(List<Scheduler.PlannedDb> list)
    {
        var sb = new StringBuilder($"<p>{T("These databases were not fully backed up after all attempts. The next attempt is at the next plan time.")}</p>");
        foreach (var (db, plan, slot, run) in list)
        {
            var last = Repo.GetLastComplete(db.Id);
            // the slot before this one was missed as well
            bool late = PlanClock.LastSlot(plan, slot.AddSeconds(-1)) is { } prev && (last?.StartedAt ?? db.PlanSince) < prev;
            sb.Append($"<p><b>{H(db.ServerName)} / {H(db.DbName)}</b> — " + T("plan {0}, due {1}, attempts {2}", H(plan.Name), When(slot), run.Attempt) + "<br>");
            if (run.Status == RunStatus.Success) sb.Append(T("The backup file was made and is on this PC, but the upload did not finish.") + "<br>");
            sb.Append(T("Error: {0}", H(run.Error)) + "<br>" + T("Last complete backup: {0}", When(last?.StartedAt)));
            if (late) sb.Append($" — <b>{T("⚠ missed more than one due time")}</b>");
            sb.Append("</p>");
        }
        return sb.ToString();
    }

    static (string subject, string body) Summary(DateTime now)
    {
        var plans = Repo.GetPlans().Where(p => p.IsActive).ToDictionary(p => p.Id);
        var bad = Scheduler.GivenUp(now).Select(x => x.Db.Id).ToHashSet();
        int problems = 0, unplanned = 0;
        var sb = new StringBuilder("<table cellpadding=\"6\" style=\"border-collapse:collapse\" border=\"1\"><tr>" +
            string.Concat(new[] { T("Database"), T("Plan"), T("Last complete backup"), T("Size"), T("Status") }.Select(h => $"<th>{h}</th>")) + "</tr>");
        foreach (var db in Repo.GetActiveDatabases())
        {
            bool planned = db.PlanId is { } pid && plans.ContainsKey(pid);
            var last = Repo.GetLastComplete(db.Id);
            string state = !planned ? T("No plan") : bad.Contains(db.Id) ? T("✖ Failed") : last == null ? T("Not backed up yet") : "✔";
            if (!planned) unplanned++;
            else if (bad.Contains(db.Id)) problems++;
            sb.Append($"<tr><td>{H(db.ServerName)} / {H(db.DbName)}</td><td>{H(planned ? db.PlanName : "—")}</td><td>{When(last?.StartedAt)}</td>")
              .Append($"<td>{(last == null ? "" : $"{last.SizeBytes / 1024.0 / 1024.0:F2} MB")}</td><td>{state}</td></tr>");
        }
        sb.Append("</table>");
        if (unplanned > 0) sb.Append($"<p>{T("⚠ {0} database(s) have no plan, so they are not backed up automatically.", unplanned)}</p>");
        return (problems == 0 ? T("✔ Backup summary: no errors") : T("✖ Backup summary: {0} database(s) with problems", problems), sb.ToString());
    }
}
