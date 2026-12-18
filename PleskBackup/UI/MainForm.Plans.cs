using PleskBackup.Core;
using PleskBackup.Data;

namespace PleskBackup.UI;

// Plans & schedule page
public partial class MainForm
{
    // properties, not fields: the language can change while the program is open
    static (string key, string text)[] Kinds => new[]
        { (PlanKind.Daily, T("Every day")), (PlanKind.Weekly, T("Days of the week")), (PlanKind.Monthly, T("Day of the month")) };
    static (DayOfWeek day, string text)[] Days => new[] // Saturday first
    {
        (DayOfWeek.Saturday, T("Saturday")), (DayOfWeek.Sunday, T("Sunday")), (DayOfWeek.Monday, T("Monday")), (DayOfWeek.Tuesday, T("Tuesday")),
        (DayOfWeek.Wednesday, T("Wednesday")), (DayOfWeek.Thursday, T("Thursday")), (DayOfWeek.Friday, T("Friday"))
    };

    Grid _gridPlans;
    Card _planCard;
    TextBox _planName, _planTimes;
    ComboBox _planKind;
    CheckedListBox _planDays;
    NumericUpDown _planMonthDay, _planAttempts, _planKeepLocal, _planKeepDrive, _planKeepFtp;
    CheckBox _planRetention, _planActive;
    Label _schedStatus;
    Button _btnSched;
    WindowsTasks.State _schedState;
    int _planId;

    Control BuildPlansPage()
    {
        _btnSched = Theme.Button("", null, (_, _) => ToggleSchedule());
        _schedStatus = new Label { AutoSize = true, Margin = new Padding(6, 8, 3, 3), Font = Theme.Font(9.5f, true) };
        var bar = MakeToolbar(
            Theme.Button(T("New"), Icons.Add, (_, _) => ClearPlan()),
            Theme.Button(T("Delete"), Icons.Delete, (_, _) => DeletePlan(), ButtonKind.Danger),
            _btnSched, _schedStatus);

        _gridPlans = new Grid { EmptyText = T("No plans yet. Fill in the form and press Save.") };
        _gridPlans.SelectionChanged += (_, _) => ShowPlan();

        var form = new FormPanel();
        _planName = AddText(form, T("Plan name"));
        _planActive = AddCheck(form, T("Active"), true);

        AddSection(form, T("When"));
        _planKind = AddCombo(form, T("Repeat"));
        _planKind.Items.AddRange(Kinds.Select(k => (object)k.text).ToArray());
        _planTimes = AddText(form, T("Times"), ltr: true);
        AddHint(form, T("24-hour clock, separated by commas. Example: 03:00, 15:00"));
        form.Controls.Add(new Label { Text = T("Days of the week"), AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
        _planDays = new CheckedListBox { Height = 100, CheckOnClick = true, MultiColumn = true, ColumnWidth = Theme.Px(110), BorderStyle = BorderStyle.FixedSingle };
        _planDays.Items.AddRange(Days.Select(d => (object)d.text).ToArray());
        form.Controls.Add(_planDays);
        _planMonthDay = AddNumber(form, T("Day of the month (31 = last day of shorter months)"), 1, 31);
        _planKind.SelectedIndexChanged += (_, _) =>
        {
            _planDays.Enabled = SelectedKind == PlanKind.Weekly;
            _planMonthDay.Enabled = SelectedKind == PlanKind.Monthly;
        };
        _planAttempts = AddNumber(form, T("Attempts (15 minutes apart)"), 1, 10);

        AddSection(form, T("Old copies"));
        _planRetention = AddCheck(form, T("Delete old copies automatically"), false);
        _planKeepLocal = AddNumber(form, T("Copies to keep on this PC"), 1, 999);
        _planKeepDrive = AddNumber(form, T("Copies to keep on Google Drive"), 1, 999);
        _planKeepFtp = AddNumber(form, T("Copies to keep on FTP"), 1, 999);
        AddHint(form, T("Per database. Old copies are deleted after each complete backup, and only files made by this program. Drive copies go to the trash."));
        _planRetention.CheckedChanged += (_, _) => UpdateRetentionFields();

        _planCard = new Card(T("New plan"), form, MakeToolbar(Theme.Button(T("Save"), Icons.Save, (_, _) => SavePlan(), ButtonKind.Primary)));
        return MakePage(T("Plans & schedule"), T("When databases are backed up, and how many copies are kept"), bar, MakeSplit(_gridPlans, _planCard));
    }

    string SelectedKind => _planKind.SelectedIndex < 0 ? PlanKind.Daily : Kinds[_planKind.SelectedIndex].key;

    void UpdateRetentionFields() =>
        _planKeepLocal.Enabled = _planKeepDrive.Enabled = _planKeepFtp.Enabled = _planRetention.Checked;

    static string Describe(Plan p)
    {
        var times = p.Times.Replace(",", IsArabic ? " و " : ", ");
        return p.Kind switch
        {
            PlanKind.Weekly => string.Join(Comma, Days.Where(d => PlanClock.ParseDays(p.WeekDays).Contains(d.day)).Select(d => d.text)) + " " + times,
            PlanKind.Monthly => T("Day {0} of the month, {1}", p.MonthDay, times),
            _ => T("Every day, {0}", times)
        };
    }

    /// Also refills the plan list of the databases tab; call LoadDatabases after it.
    void LoadPlans()
    {
        var plans = Repo.GetPlans();
        var counts = Repo.GetDatabases().Where(d => d.PlanId != null).ToLookup(d => d.PlanId.Value);
        _dbPlan.DataSource = plans.Prepend(new Plan { Id = 0, Name = T("— No plan —") }).ToList();
        _gridPlans.Bind(plans.Select(p => new
            {
                p.Id, Plan = p.Name, State = ActiveText(p.IsActive), Databases = counts[p.Id].Count(),
                Next = p.IsActive ? PlanClock.NextSlot(p, DateTime.Now)?.ToString("yyyy-MM-dd HH:mm") : "—",
                Keep = p.RetentionOn ? T("PC {0} / Drive {1} / FTP {2}", p.KeepLocal, p.KeepDrive, p.KeepFtp) : T("Everything"),
                When = Describe(p)
            }).ToList(), "When", ("Plan", T("Plan")), ("State", T("Status")), ("Databases", T("Databases")), ("Next", T("Next")),
            ("Keep", T("Copies kept")), ("When", T("When")));
    }

    void ShowPlan()
    {
        var id = SelectedId(_gridPlans);
        if (id == 0 || Repo.GetPlan(id) is not { } p) return;
        _planId = p.Id;
        _planCard.Title = p.Name;
        FillPlan(p);
    }

    void FillPlan(Plan p)
    {
        _planName.Text = p.Name;
        _planKind.SelectedIndex = Math.Max(0, Array.FindIndex(Kinds, k => k.key == p.Kind));
        _planTimes.Text = p.Times.Replace(",", ", ");
        var days = PlanClock.ParseDays(p.WeekDays);
        for (int i = 0; i < Days.Length; i++) _planDays.SetItemChecked(i, days.Contains(Days[i].day));
        _planMonthDay.Value = Math.Clamp(p.MonthDay, 1, 31);
        _planAttempts.Value = Math.Clamp(p.MaxAttempts, 1, 10);
        _planActive.Checked = p.IsActive;
        _planRetention.Checked = p.RetentionOn;
        _planKeepLocal.Value = Math.Clamp(p.KeepLocal, 1, 999);
        _planKeepDrive.Value = Math.Clamp(p.KeepDrive, 1, 999);
        _planKeepFtp.Value = Math.Clamp(p.KeepFtp, 1, 999);
        UpdateRetentionFields();
    }

    void ClearPlan()
    {
        _gridPlans.ClearSelection();
        _gridPlans.CurrentCell = null;
        _planId = 0;
        _planCard.Title = T("New plan");
        FillPlan(new Plan { Name = "" });
        _planName.Focus();
    }

    void SavePlan()
    {
        if (Blank(_planName, _planTimes)) return;
        string times;
        try { times = PlanClock.FormatTimes(PlanClock.ParseTimes(_planTimes.Text)); }
        catch (FormatException ex) { Warn(ex.Message); return; }

        var days = _planDays.CheckedIndices.Cast<int>().Select(i => (int)Days[i].day).OrderBy(d => d).ToList();
        if (SelectedKind == PlanKind.Weekly && days.Count == 0) { Warn(T("Choose at least one day")); return; }

        var old = _planId == 0 ? null : Repo.GetPlan(_planId);
        var p = new Plan
        {
            Id = _planId,
            Name = _planName.Text.Trim(),
            Kind = SelectedKind,
            Times = times,
            WeekDays = string.Join(",", days),
            MonthDay = (int)_planMonthDay.Value,
            MaxAttempts = (int)_planAttempts.Value,
            IsActive = _planActive.Checked,
            RetentionOn = _planRetention.Checked,
            KeepLocal = (int)_planKeepLocal.Value,
            KeepDrive = (int)_planKeepDrive.Value,
            KeepFtp = (int)_planKeepFtp.Value
        };
        if (!ConfirmRetention(old, p)) return;

        var id = Repo.SavePlan(p);
        ReloadPlans();
        SelectRow(_gridPlans, id);
        _planId = id;
        _planCard.Title = p.Name;
    }

    /// Shows what would be deleted right now when retention is switched on or its numbers get smaller.
    static bool ConfirmRetention(Plan old, Plan p)
    {
        if (!p.RetentionOn) return true;
        bool stricter = old is not { RetentionOn: true } || p.KeepLocal < old.KeepLocal || p.KeepDrive < old.KeepDrive || p.KeepFtp < old.KeepFtp;
        if (!stricter) return true;
        var expired = Repo.GetDatabases().Where(d => d.PlanId == p.Id && p.Id != 0).Select(d => Retention.Find(p, d.Id)).ToList();
        return Confirm(T("For each database, only the newest copies are kept: {0} on this PC, {1} on Drive and {2} on FTP. Older ones are deleted.", p.KeepLocal, p.KeepDrive, p.KeepFtp) + "\r\n\r\n" +
            T("Existing copies that will be deleted after the next backup:") +
            $"\r\n{T("This PC")}: {expired.Sum(e => e.Local.Count)}\r\nDrive: {expired.Sum(e => e.Drive.Count)}\r\nFTP: {expired.Sum(e => e.Ftp.Count)}\r\n\r\n" +
            T("Deleting from this PC and FTP cannot be undone. Turn it on?"));
    }

    void DeletePlan()
    {
        if (_planId == 0) return;
        int used = Repo.GetDatabases().Count(d => d.PlanId == _planId);
        if (!Confirm(used > 0 ? T("{0} database(s) use this plan. They will no longer be backed up automatically. Delete the plan?", used) : T("Delete this plan?"))) return;
        Repo.DeletePlan(_planId);
        _planId = 0;
        ReloadPlans();
    }

    void ReloadPlans()
    {
        LoadPlans();
        LoadDatabases();
        SyncSchedule();
    }

    // ---------- Windows tasks ----------
    void ToggleSchedule()
    {
        try
        {
            if (WindowsTasks.GetState() == WindowsTasks.State.On)
            {
                if (!Confirm(T("Turn the schedule off? No automatic backup will run until you turn it on again."))) return;
                WindowsTasks.Disable();
            }
            else
            {
                WindowsTasks.Enable();
                if (Repo.GetDatabases().All(d => d.PlanId == null))
                    Warn(T("The schedule is on, but no database has a plan. Choose plans on the Databases page."));
            }
        }
        catch (Exception ex) { Warn(ex.Message); }
        RefreshSchedule();
    }

    void SyncSchedule()
    {
        try { WindowsTasks.SyncIfEnabled(); }
        catch (Exception ex) { Warn(ex.Message); }
        RefreshSchedule();
    }

    void RefreshSchedule()
    {
        _schedState = WindowsTasks.GetState();
        bool on = _schedState == WindowsTasks.State.On;
        Theme.Style(_btnSched, on ? T("Turn schedule off") : T("Turn schedule on"), on ? Icons.Stop : Icons.Play, on ? ButtonKind.Danger : ButtonKind.Primary);
        (_schedStatus.Text, _schedStatus.ForeColor) = _schedState switch
        {
            WindowsTasks.State.On => (T("✔ On, even when this program is closed. Stay signed in to Windows (a locked screen is fine)."), Theme.Green),
            WindowsTasks.State.OtherPath => (T("✖ The schedule belongs to a copy of this program in another folder. Turn it on to move it here."), Theme.Red),
            _ => (T("○ Off: no automatic backups"), Theme.Muted)
        };
        RefreshStatusBar();
    }
}
