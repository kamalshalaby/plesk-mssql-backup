using System.Globalization;
using PleskBackup.Data;

namespace PleskBackup.Core;

/// Pure date maths for plans: which moment was the last one due, which is next.
public static class PlanClock
{
    /// "3:00, 15:00" -> sorted distinct times. Throws when the text isn't valid.
    public static List<TimeSpan> ParseTimes(string text)
    {
        var times = new List<TimeSpan>();
        foreach (var p in (text ?? "").Split(new[] { ',', '،', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TimeOnly.TryParseExact(p, new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                throw new FormatException(T("\"{0}\" is not a valid time. Write it like 03:00 or 15:30", p));
            times.Add(t.ToTimeSpan());
        }
        if (times.Count == 0) throw new FormatException(T("Enter at least one time, like 03:00"));
        return times.Distinct().OrderBy(t => t).ToList();
    }

    public static string FormatTimes(IEnumerable<TimeSpan> times) => string.Join(",", times.Select(t => t.ToString(@"hh\:mm")));

    public static List<DayOfWeek> ParseDays(string csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => (DayOfWeek)int.Parse(x)).ToList();

    static bool Matches(Plan p, DateTime day) => p.Kind switch
    {
        PlanKind.Weekly => ParseDays(p.WeekDays).Contains(day.DayOfWeek),
        PlanKind.Monthly => day.Day == Math.Min(p.MonthDay, DateTime.DaysInMonth(day.Year, day.Month)),
        _ => true
    };

    /// Latest scheduled moment that is not after now.
    public static DateTime? LastSlot(Plan p, DateTime now)
    {
        var times = ParseTimes(p.Times);
        for (int i = 0; i <= 62; i++)
        {
            var day = now.Date.AddDays(-i);
            if (!Matches(p, day)) continue;
            foreach (var t in Enumerable.Reverse(times))
                if (day + t <= now) return day + t;
        }
        return null;
    }

    public static DateTime? NextSlot(Plan p, DateTime now)
    {
        var times = ParseTimes(p.Times);
        for (int i = 0; i <= 62; i++)
        {
            var day = now.Date.AddDays(i);
            if (!Matches(p, day)) continue;
            foreach (var t in times)
                if (day + t > now) return day + t;
        }
        return null;
    }
}
