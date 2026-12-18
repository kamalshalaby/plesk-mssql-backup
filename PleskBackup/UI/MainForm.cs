using PleskBackup.Core;
using PleskBackup.Data;

namespace PleskBackup.UI;

public partial class MainForm : Form
{
    // Servers
    Grid _gridServers;
    Card _srvCard;
    TextBox _srvName, _srvUrl, _srvUser, _srvPass;
    CheckBox _srvActive;
    CheckBox _srvFtpOwn, _srvFtpPlain;
    TextBox _srvFtpHost, _srvFtpUser, _srvFtpPass, _srvFtpRoot;
    NumericUpDown _srvFtpPort;
    Control[] _srvFtpFields = Array.Empty<Control>();
    int _srvId;

    // Databases
    Grid _gridDbs;
    Card _dbCard;
    ComboBox _dbServer, _dbPlan;
    TextBox _dbName, _dbUrl, _dbDrive;
    CheckBox _dbUpload, _dbActive;
    int _dbId;

    // Run
    Grid _gridRuns;
    TextBox _log;
    Button _btnRunAll, _btnStop;
    CancellationTokenSource _cts;

    // Settings
    TextBox _setOutput;
    CheckBox _setShowBrowser;
    NumericUpDown _setTimeout;
    CheckBox _setKeepLocal;
    TextBox _setDriveRoot;
    CheckBox _ftpEnabled, _ftpPlain, _driveEnabled;
    Control[] _driveFields = Array.Empty<Control>(), _ftpFields = Array.Empty<Control>();
    TextBox _ftpHost, _ftpUser, _ftpPass, _ftpRoot;
    NumericUpDown _ftpPort;
    Label _ftpStatus;
    Label _driveStatus;
    Button _btnDriveConnect, _btnDriveDisconnect;

    public MainForm(int page = 0, Rectangle? bounds = null)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Plesk Backup";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
        Font = Theme.Font();
        ForeColor = Theme.Text;
        BackColor = Theme.Page;
        RightToLeft = IsArabic ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = IsArabic;
        MinimumSize = new Size(1100, 600);
        ClientSize = new Size(1280, 760);
        StartPosition = FormStartPosition.CenterScreen;

        BuildShell();
        ResumeLayout(true);
        var screen = Screen.PrimaryScreen.WorkingArea; // small laptop screens
        Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
        if (bounds is { } b) { StartPosition = FormStartPosition.Manual; Bounds = b; }

        Load += (_, _) =>
        {
            LoadServers(); LoadPlans(); LoadDatabases(); LoadRuns(); LoadSettings(); LoadEmail(); RefreshSchedule();
            ShowPage(page);
        };
    }

    // =====================================================================
    // Servers page
    // =====================================================================
    Control BuildServersPage()
    {
        _gridServers = new Grid { EmptyText = T("No servers yet. Fill in the form and press Save.") };
        _gridServers.SelectionChanged += (_, _) => ShowServer();

        var form = new FormPanel();
        _srvName = AddText(form, T("Name"));
        _srvUrl = AddText(form, T("Plesk address"), ltr: true);
        _srvUser = AddText(form, T("User name"), ltr: true);
        _srvPass = AddText(form, T("Password"), ltr: true);
        _srvPass.UseSystemPasswordChar = true;
        AddHint(form, T("Leave empty to keep the saved password"));
        _srvActive = AddCheck(form, T("Active"), true);

        // ---- own FTP for this server ----
        AddSection(form, T("FTP of this server"));
        _srvFtpOwn = AddCheck(form, T("This server has its own FTP (instead of the shared FTP)"), false);
        int ftpFirst = form.Controls.Count;
        _srvFtpHost = AddText(form, T("FTP host"), ltr: true);
        _srvFtpPort = AddNumber(form, T("Port"), 1, 65535);
        _srvFtpPort.Value = 21;
        _srvFtpUser = AddText(form, T("FTP user name"), ltr: true);
        _srvFtpPass = AddText(form, T("FTP password"), ltr: true);
        _srvFtpPass.UseSystemPasswordChar = true;
        AddHint(form, T("Leave empty to keep the saved password"));
        _srvFtpRoot = AddText(form, T("Folder on FTP"), ltr: true);
        AddHint(form, T("Files are uploaded to: folder / database. Works even when the shared FTP is off. Everything is saved encrypted."));
        _srvFtpPlain = AddCheck(form, T("Allow FTP without encryption (not recommended)"), false);
        AddHint(form, T("Only for a server without TLS: anyone on the way can read the password and the backup."));
        _srvFtpFields = form.Controls.Cast<Control>().Skip(ftpFirst).ToArray();
        _srvFtpOwn.CheckedChanged += (_, _) => { foreach (var c in _srvFtpFields) c.Enabled = _srvFtpOwn.Checked; };
        foreach (var c in _srvFtpFields) c.Enabled = false;

        _srvCard = new Card(T("New server"), form, MakeToolbar(
            Theme.Button(T("Save"), Icons.Save, (_, _) => SaveServer(), ButtonKind.Primary)));
        var bar = MakeToolbar(
            Theme.Button(T("New"), Icons.Add, (_, _) => ClearServer()),
            Theme.Button(T("Test sign-in"), Icons.Check, async (s, _) => await TestServer((Button)s)),
            Theme.Button(T("Test FTP"), Icons.Check, async (s, _) => await TestServerFtp((Button)s)),
            Theme.Button(T("Delete"), Icons.Delete, (_, _) => DeleteServer(), ButtonKind.Danger));
        return MakePage(T("Servers"), T("The Plesk accounts that hold your databases"), bar, MakeSplit(_gridServers, _srvCard));
    }

    void LoadServers()
    {
        var list = Repo.GetServers();
        _gridServers.Bind(list.Select(s => new { s.Id, s.Name, State = ActiveText(s.IsActive), FTP = s.FtpOwn ? T("Own") : T("Shared"), User = s.Username, s.Url }).ToList(),
            "Url", ("Name", T("Name")), ("State", T("Status")), ("FTP", "FTP"), ("User", T("User name")), ("Url", T("Address")));
        _dbServer.DataSource = list;
        if (list.Count == 0) ClearServer();
    }

    void ShowServer()
    {
        var id = SelectedId(_gridServers);
        if (id == 0) return;
        var s = Repo.GetServer(id);
        if (s == null) return;
        _srvId = s.Id;
        _srvCard.Title = s.Name;
        _srvName.Text = s.Name; _srvUrl.Text = s.Url; _srvUser.Text = s.Username;
        _srvPass.Text = ""; _srvActive.Checked = s.IsActive;

        _srvFtpOwn.Checked = s.FtpOwn;
        _srvFtpHost.Text = Crypto.Unprotect(s.FtpHostEnc);
        _srvFtpPort.Value = Math.Clamp(s.FtpPort <= 0 ? 21 : s.FtpPort, 1, 65535);
        _srvFtpUser.Text = Crypto.Unprotect(s.FtpUserEnc);
        _srvFtpPass.Text = "";
        _srvFtpPass.PlaceholderText = string.IsNullOrEmpty(s.FtpPassEnc) ? "" : SavedPassword;
        _srvFtpRoot.Text = string.IsNullOrEmpty(s.FtpRoot) ? "" : s.FtpRoot;
        _srvFtpPlain.Checked = s.FtpPlain;
    }

    void ClearServer()
    {
        _gridServers.ClearSelection();
        _gridServers.CurrentCell = null;
        _srvId = 0;
        _srvCard.Title = T("New server");
        _srvName.Text = _srvUrl.Text = _srvUser.Text = _srvPass.Text = "";
        _srvActive.Checked = true;
        _srvFtpOwn.Checked = _srvFtpPlain.Checked = false;
        _srvFtpHost.Text = _srvFtpUser.Text = _srvFtpPass.Text = _srvFtpRoot.Text = "";
        _srvFtpPass.PlaceholderText = "";
        _srvFtpPort.Value = 21;
        _srvName.Focus();
    }

    bool SaveServer()
    {
        if (Blank(_srvName, _srvUrl, _srvUser)) return false;
        var s = _srvId == 0 ? new ServerInfo() : Repo.GetServer(_srvId);
        if (_srvId == 0 && string.IsNullOrWhiteSpace(_srvPass.Text))
        { Warn(T("Enter the password")); return false; }

        if (!BackupEngine.IsSafeAddress(_srvUrl.Text.Trim()))
        { Warn(T("The address must start with https://, otherwise the password is sent without encryption")); return false; }

        if (_srvFtpOwn.Checked)
        {
            if (Blank(_srvFtpHost, _srvFtpUser)) return false;
            if (string.IsNullOrEmpty(s.FtpPassEnc) && string.IsNullOrEmpty(_srvFtpPass.Text))
            { Warn(T("Enter the FTP password")); return false; }
        }

        s.Name = _srvName.Text.Trim();
        s.Url = _srvUrl.Text.Trim().TrimEnd('/');
        s.Username = _srvUser.Text.Trim();
        s.IsActive = _srvActive.Checked;
        if (!string.IsNullOrWhiteSpace(_srvPass.Text))
            s.PasswordEnc = Crypto.Protect(_srvPass.Text);

        // FTP data is kept even when "own FTP" is switched off, so it comes back if re-enabled
        s.FtpOwn = _srvFtpOwn.Checked;
        s.FtpHostEnc = Crypto.Protect(_srvFtpHost.Text.Trim());
        s.FtpPort = (int)_srvFtpPort.Value;
        s.FtpUserEnc = Crypto.Protect(_srvFtpUser.Text.Trim());
        if (!string.IsNullOrEmpty(_srvFtpPass.Text))
            s.FtpPassEnc = Crypto.Protect(_srvFtpPass.Text);
        s.FtpRoot = string.IsNullOrWhiteSpace(_srvFtpRoot.Text) ? null : FtpUploader.NormalizeRoot(_srvFtpRoot.Text);
        s.FtpPlain = _srvFtpPlain.Checked;

        // keep the id locally: reloading the grid auto-selects the first row, which used to
        // overwrite _srvId (so "Test FTP" always tested the first server)
        var id = Repo.SaveServer(s);
        LoadServers();
        ReloadPlans();
        SelectRow(_gridServers, id);
        _srvId = id;
        _srvCard.Title = s.Name;
        _srvPass.Text = _srvFtpPass.Text = "";
        RefreshFtpStatus();
        UpdateOptionalState();
        return true;
    }

    async Task TestServerFtp(Button btn)
    {
        if (!_srvFtpOwn.Checked) { Msg(T("This server uses the shared FTP. Test it on the Settings page.")); return; }
        if (!SaveServer()) return;
        var target = FtpUploader.For(Repo.GetServer(_srvId));
        using var busy = Busy(btn, T("Testing the FTP connection..."));
        try
        {
            if (!await WithApproval(() => TestFtpTarget(target))) return;
            Msg(T("FTP connection works ✔ {0} — folder {1} is ready", target.Host, target.Root));
        }
        catch (Exception ex) { Warn(T("FTP connection failed: {0}", ex.InnerException?.Message ?? ex.Message)); }
    }

    static async Task TestFtpTarget(FtpTarget target)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await FtpUploader.TestAsync(target, cts.Token);
    }

    /// Runs a connection test. When the certificate is not trusted, shows it and tries again if the user approves it.
    /// Returns false when the user refused. This is the only place where a certificate can be approved.
    async Task<bool> WithApproval(Func<Task> test)
    {
        try { await Task.Run(test); return true; }
        catch (UntrustedCertificateException ex)
        {
            if (!Confirm(CertificateQuestion(ex))) return false;
            CertTrust.Approve(ex);
        }
        await Task.Run(test);
        return true;
    }

    static string CertificateQuestion(UntrustedCertificateException ex) => string.Join("\r\n",
        ex.Changed
            ? T("⚠ The certificate of {0} is NOT the one you approved before. This happens when the server renews it, but also when somebody intercepts the connection.", ex.Host)
            : T("Windows cannot verify the certificate of {0}.", ex.Host),
        "",
        T("Problem: {0}", ex.Reason),
        T("Issued to: {0}", ex.Certificate.Subject),
        T("Valid: {0:yyyy-MM-dd} to {1:yyyy-MM-dd}", ex.Certificate.NotBefore, ex.Certificate.NotAfter),
        T("SHA-256 fingerprint:"), ex.Fingerprint,
        "",
        T("If you are not sure, compare the fingerprint with your hosting company. Nothing was sent yet."),
        T("Trust this certificate for this server?"));

    void DeleteServer()
    {
        if (_srvId == 0) return;
        if (!Confirm(T("Delete this server with all its databases and their history? Backup files are not deleted."))) return;
        Repo.DeleteServer(_srvId);
        LoadServers(); ReloadPlans(); LoadRuns();
    }

    async Task TestServer(Button btn)
    {
        if (_srvId == 0) { Warn(T("Save the server first")); return; }
        using var busy = Busy(btn, T("Testing the sign-in..."));
        try
        {
            bool ok = false;
            if (!await WithApproval(async () => ok = await new BackupEngine(AppendLog).TestLoginAsync(Repo.GetServer(_srvId)))) return;
            if (ok) Msg(T("Sign-in works ✔"));
            else Warn(T("Sign-in failed. See the log on the Backup & history page."));
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    // =====================================================================
    // Databases page
    // =====================================================================
    Control BuildDatabasesPage()
    {
        _gridDbs = new Grid { MultiSelect = true, EmptyText = T("No databases yet. Fill in the form and press Save.") };
        _gridDbs.SelectionChanged += (_, _) => ShowDb();

        var form = new FormPanel();
        _dbServer = AddCombo(form, T("Server"));
        _dbName = AddText(form, T("Database name"), ltr: true);
        _dbUrl = AddText(form, T("Dump page address"), ltr: true);
        AddHint(form, T("Example: {0}", "https://plesk.../smb/database/list/123/456/dump"));
        _dbActive = AddCheck(form, T("Active"), true);

        AddSection(form, T("Schedule"));
        _dbPlan = AddCombo(form, T("Backup plan"));
        AddHint(form, T("Without a plan, the database is only backed up by hand"));

        AddSection(form, "Google Drive");
        _dbUpload = AddCheck(form, T("Upload to Google Drive (when it is on in Settings)"), true);
        _dbDrive = AddText(form, T("Google Drive folder"), ltr: true);
        AddHint(form, T("Empty = same as the database name"));

        _dbCard = new Card(T("New database"), form, MakeToolbar(
            Theme.Button(T("Save"), Icons.Save, (_, _) => SaveDb(), ButtonKind.Primary),
            Theme.Button(T("Apply plan to selected"), Icons.Apply, (_, _) => ApplyPlanToSelected())));
        var bar = MakeToolbar(
            Theme.Button(T("Back up selected now"), Icons.Play, async (_, _) => await RunSelected(), ButtonKind.Primary),
            Theme.Button(T("New"), Icons.Add, (_, _) => ClearDb()),
            Theme.Button(T("Delete"), Icons.Delete, (_, _) => DeleteDb(), ButtonKind.Danger));
        return MakePage(T("Databases"), T("What gets backed up, and how often"), bar, MakeSplit(_gridDbs, _dbCard));
    }

    void LoadDatabases()
    {
        _gridDbs.Bind(Repo.GetDatabases().Select(d => new
            {
                d.Id, Server = d.ServerName, Database = d.DbName, State = ActiveText(d.IsActive), Plan = d.PlanName ?? "—",
                Drive = d.UploadToDrive ? (string.IsNullOrEmpty(d.DriveFolder) ? d.DbName : d.DriveFolder) : "—", Url = d.DumpUrl
            }).ToList(), "Url", ("Id", "Id"), ("Server", T("Server")), ("Database", T("Database")), ("State", T("Status")),
            ("Plan", T("Plan")), ("Drive", T("Drive folder")), ("Url", T("Address")));
    }

    void ShowDb()
    {
        var id = SelectedId(_gridDbs);
        if (id == 0) return;
        var d = Repo.GetDatabasesByIds(new[] { id }).FirstOrDefault();
        if (d == null) return;
        _dbId = d.Id;
        _dbCard.Title = d.DbName;
        _dbServer.SelectedItem = ((List<ServerInfo>)_dbServer.DataSource).FirstOrDefault(s => s.Id == d.ServerId);
        _dbPlan.SelectedItem = ((List<Plan>)_dbPlan.DataSource).FirstOrDefault(p => p.Id == (d.PlanId ?? 0));
        _dbName.Text = d.DbName; _dbUrl.Text = d.DumpUrl; _dbDrive.Text = d.DriveFolder;
        _dbUpload.Checked = d.UploadToDrive; _dbActive.Checked = d.IsActive;
    }

    void ClearDb()
    {
        _gridDbs.ClearSelection();
        _gridDbs.CurrentCell = null;
        _dbId = 0;
        _dbCard.Title = T("New database");
        _dbName.Text = _dbUrl.Text = _dbDrive.Text = "";
        _dbUpload.Checked = _dbActive.Checked = true;
        _dbPlan.SelectedIndex = 0;
        _dbName.Focus();
    }

    void SaveDb()
    {
        if (_dbServer.SelectedItem is not ServerInfo srv) { Warn(T("Choose the server (add it on the Servers page)")); return; }
        if (Blank(_dbName, _dbUrl)) return;
        if (!_dbUrl.Text.Trim().EndsWith("/dump", StringComparison.OrdinalIgnoreCase))
        { Warn(T("The dump page address must end with /dump")); return; }
        if (!BackupEngine.IsSafeAddress(_dbUrl.Text.Trim()))
        { Warn(T("The address must start with https://, otherwise the password is sent without encryption")); return; }
        // the dump page must be on the selected server, otherwise the backup is filed under the wrong server
        if (Uri.TryCreate(_dbUrl.Text.Trim(), UriKind.Absolute, out var dumpUri) &&
            Uri.TryCreate(srv.Url, UriKind.Absolute, out var srvUri) &&
            !string.Equals(dumpUri.Host, srvUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            var match = ((List<ServerInfo>)_dbServer.DataSource).FirstOrDefault(s =>
                Uri.TryCreate(s.Url, UriKind.Absolute, out var u) && string.Equals(u.Host, dumpUri.Host, StringComparison.OrdinalIgnoreCase));
            Warn(T("The dump page is on {0}, but the chosen server is {1} ({2}).", dumpUri.Host, srv.Name, srvUri.Host) + "\r\n" +
                (match != null ? T("The right server is probably {0}. Choose it from the list.", match.Name) : T("Add that server on the Servers page first.")));
            return;
        }

        var d = new DbInfo
        {
            Id = _dbId,
            ServerId = srv.Id,
            DbName = _dbName.Text.Trim(),
            DumpUrl = _dbUrl.Text.Trim(),
            DriveFolder = _dbDrive.Text.Trim(),
            UploadToDrive = _dbUpload.Checked,
            IsActive = _dbActive.Checked,
            PlanId = SelectedPlanId
        };
        var id = Repo.SaveDatabase(d);
        ReloadPlans();
        SelectRow(_gridDbs, id);
        _dbId = id;
        _dbCard.Title = d.DbName;
    }

    int? SelectedPlanId => _dbPlan.SelectedItem is Plan { Id: > 0 } p ? p.Id : null;

    void ApplyPlanToSelected()
    {
        var ids = _gridDbs.SelectedRows.Cast<DataGridViewRow>().Select(r => Convert.ToInt32(r.Cells["Id"].Value)).ToList();
        if (ids.Count == 0) { Warn(T("Select one or more databases in the table (Ctrl + click)")); return; }
        var plan = (Plan)_dbPlan.SelectedItem;
        if (!Confirm(T("Use the plan {0} for {1} database(s)?", plan.Name, ids.Count))) return;
        Repo.SetPlan(ids, SelectedPlanId);
        ReloadPlans();
    }

    void DeleteDb()
    {
        if (_dbId == 0) return;
        if (!Confirm(T("Delete this database and its history? Backup files are not deleted."))) return;
        Repo.DeleteDatabase(_dbId);
        ClearDb(); ReloadPlans(); LoadRuns();
    }

    async Task RunSelected()
    {
        var ids = _gridDbs.SelectedRows.Cast<DataGridViewRow>()
            .Select(r => Convert.ToInt32(r.Cells["Id"].Value)).ToList();
        if (ids.Count == 0) { Warn(T("Select one or more databases in the table (Ctrl + click)")); return; }
        ShowPage(RunPage);
        await RunBackup(Repo.GetDatabasesByIds(ids));
    }

    // =====================================================================
    // Run & log page
    // =====================================================================
    Control BuildRunPage()
    {
        _btnRunAll = Theme.Button(T("Back up all active databases"), Icons.Play, async (_, _) => await RunBackup(Repo.GetActiveDatabases()), ButtonKind.Primary);
        _btnStop = Theme.Button(T("Stop"), Icons.Stop, (_, _) => _cts?.Cancel(), ButtonKind.Danger);
        _btnStop.Enabled = false;
        var bar = MakeToolbar(_btnRunAll, _btnStop,
            Theme.Button(T("Refresh"), Icons.Refresh, (_, _) => LoadRuns()),
            Theme.Button(T("Clear log"), Icons.Delete, (_, _) => _log.Clear()),
            Theme.Button(T("Open backup folder"), Icons.Folder, (_, _) => OpenFolder(AppSettings.OutputFolder)));

        _log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = Theme.Font(9.5f) };

        _gridRuns = new Grid { EmptyText = T("No backups yet") };
        _gridRuns.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            var path = _gridRuns.Rows[e.RowIndex].Cells["File"].Value as string;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
        };

        var body = new TableLayoutPanel { ColumnCount = 1, RowCount = 2 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 68));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 32));
        body.Controls.Add(new Card(null, _gridRuns) { Margin = new Padding(0, 0, 0, 12) }, 0, 0);
        body.Controls.Add(new Card(T("Live log"), _log), 0, 1);
        return MakePage(T("Backup & history"), T("Double-click a row to find its file"), bar, body);
    }

    void LoadRuns()
    {
        _gridRuns.Bind(Repo.GetRecentRuns().Select(r => new
            {
                r.Id,
                Date = r.StartedAt.ToString("yyyy-MM-dd HH:mm"),
                Server = r.ServerName,
                Database = r.DbName,
                State = RunText(r),
                Size = r.SizeBytes > 0 ? $"{r.SizeBytes / 1024.0 / 1024.0:F2} MB" : "",
                Time = r.FinishedAt.HasValue ? T("{0:F0} s", (r.FinishedAt.Value - r.StartedAt).TotalSeconds) : "",
                Type = r.SlotAt == null ? T("Manual") : r.Attempt > 1 ? T("Scheduled (attempt {0})", r.Attempt) : T("Scheduled"),
                Local = r.LocalDeleted ? T("Deleted") : string.IsNullOrEmpty(r.LocalPath) ? "" : "✔",
                Drive = r.DriveDeleted ? T("Deleted") : !string.IsNullOrEmpty(r.DriveFileId) ? "✔" : (r.Error ?? "").Contains("Drive:") ? "✖" : "",
                FTP = r.FtpDeleted ? T("Deleted") : !string.IsNullOrEmpty(r.FtpPath) ? "✔" : (r.Error ?? "").Contains("FTP:") ? "✖" : "",
                r.Error,
                File = r.LocalDeleted ? "" : r.LocalPath
            }).ToList(), "Error", ("Date", T("Date")), ("Server", T("Server")), ("Database", T("Database")), ("State", T("Status")),
            ("Size", T("Size")), ("Time", T("Duration")), ("Type", T("Type")), ("Local", T("This PC")), ("Drive", "Drive"), ("FTP", "FTP"), ("Error", T("Error")));
        RefreshStatusBar();
    }

    static string RunText(BackupRun r) => r.Status switch
    {
        RunStatus.Success => r.IsComplete ? T("✔ Done") : T("⚠ Upload missing"),
        RunStatus.Failed => T("✖ Failed"),
        _ => T("… Running")
    };

    async Task RunBackup(List<DbInfo> dbs)
    {
        if (dbs.Count == 0) { Warn(T("There are no active databases")); return; }
        using var runLock = RunLock.TryAcquire();
        if (runLock == null) { Warn(T("A backup is running right now (probably the schedule). Wait until it finishes, then try again.")); return; }
        using var busy = Busy(_btnRunAll, T("Backup is running..."));
        _btnStop.Enabled = true;
        _cts = new CancellationTokenSource();
        try
        {
            var engine = new BackupEngine(AppendLog) { RunChanged = () => OnUi(LoadRuns) };
            var failed = await Task.Run(() => engine.RunAsync(dbs, _cts.Token));
            if (failed > 0) Warn(T("Finished with {0} failure(s). See the history.", failed));
        }
        catch (OperationCanceledException) { AppendLog(T("Stopped.")); }
        catch (Exception ex) { FileLog.Write(T("Run failed: ") + ex); AppendLog(T("Run failed: ") + ex.Message); Warn(ex.Message); }
        finally
        {
            _btnStop.Enabled = false;
            LoadRuns();
        }
    }

    void AppendLog(string line) => OnUi(() => _log.AppendText(line + Environment.NewLine));

    // =====================================================================
    // Settings page
    // =====================================================================
    Control BuildSettingsPage()
    {
        // ---- general ----
        var form = new FormPanel();
        _setOutput = AddText(form, T("Backup folder"), ltr: true);
        form.Controls.Add(Theme.Button(T("Browse..."), Icons.Folder, (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = _setOutput.Text };
            if (dlg.ShowDialog() == DialogResult.OK) _setOutput.Text = dlg.SelectedPath;
        }));
        _setTimeout = AddNumber(form, T("Longest wait per database (minutes)"), 1, 120);
        _setKeepLocal = AddCheck(form, T("Keep a copy on this PC"), true);
        AddHint(form, T("When off: the file is deleted from this PC after it was uploaded to every destination that is on (Drive and/or FTP). If any upload fails, it stays."));
        _setShowBrowser = AddCheck(form, T("Show the browser while running (for testing)"), false);

        // ---- Google Drive ----
        var drive = new FormPanel();
        _driveStatus = AddStatus(drive);
        _driveEnabled = AddCheck(drive, T("Upload backups to Google Drive (optional)"), false);
        int driveFirst = drive.Controls.Count;
        _setDriveRoot = AddText(drive, T("Main folder on Drive"), ltr: true);
        AddHint(drive, T("Files are uploaded to: main folder / server / database"));
        _btnDriveConnect = Theme.Button(T("Connect Google Drive"), Icons.Link, async (_, _) => await ConnectDrive());
        _btnDriveDisconnect = Theme.Button(T("Disconnect"), Icons.Unlink, async (_, _) => await DisconnectDrive(), ButtonKind.Danger);
        var row = MakeToolbar(Theme.Button(T("Choose client_secret.json..."), Icons.File, (_, _) => PickClientSecret()), _btnDriveConnect, _btnDriveDisconnect);
        row.Margin = new Padding(3, 14, 0, 0);
        drive.Controls.Add(row);
        AddHint(drive, T("Only the first time: your browser opens, you choose your Google account and agree. After that uploads are automatic, also for scheduled backups."));
        _driveFields = drive.Controls.Cast<Control>().Skip(driveFirst).ToArray();
        _driveEnabled.CheckedChanged += (_, _) => UpdateOptionalState();

        // ---- shared FTP ----
        var ftp = new FormPanel();
        _ftpStatus = AddStatus(ftp);
        _ftpEnabled = AddCheck(ftp, T("Use the shared FTP (for servers without their own FTP)"), false);
        int ftpFirst = ftp.Controls.Count;
        _ftpHost = AddText(ftp, T("FTP host"), ltr: true);
        _ftpPort = AddNumber(ftp, T("Port"), 1, 65535);
        _ftpPort.Value = 21;
        _ftpUser = AddText(ftp, T("User name"), ltr: true);
        _ftpPass = AddText(ftp, T("Password"), ltr: true);
        _ftpPass.UseSystemPasswordChar = true;
        AddHint(ftp, T("Leave empty to keep the saved password"));
        _ftpRoot = AddText(ftp, T("Folder on FTP"), ltr: true);
        AddHint(ftp, T("Files are uploaded to: folder / server / database. Everything is saved encrypted on this PC."));
        _ftpPlain = AddCheck(ftp, T("Allow FTP without encryption (not recommended)"), false);
        AddHint(ftp, T("Only for a server without TLS: anyone on the way can read the password and the backup."));
        var test = MakeToolbar(Theme.Button(T("Test FTP"), Icons.Check, async (s, _) => await TestFtp((Button)s)));
        test.Margin = new Padding(3, 14, 0, 0);
        ftp.Controls.Add(test);
        _ftpFields = ftp.Controls.Cast<Control>().Skip(ftpFirst).ToArray();
        _ftpEnabled.CheckedChanged += (_, _) => UpdateOptionalState();

        var bar = MakeToolbar(Theme.Button(T("Save settings"), Icons.Save, (_, _) => SaveAllSettings(), ButtonKind.Primary));
        return MakePage(T("Settings"), T("Where backups are kept"), bar,
            MakeColumns(new Card(T("General"), form), new Card("Google Drive", drive), new Card(T("Shared FTP"), ftp)));
    }

    void SaveAllSettings(bool quiet = false)
    {
        AppSettings.OutputFolder = _setOutput.Text.Trim();
        AppSettings.TimeoutMinutes = (int)_setTimeout.Value;
        AppSettings.ShowBrowser = _setShowBrowser.Checked;
        AppSettings.KeepLocalCopy = _setKeepLocal.Checked;
        GoogleDrive.RootFolder = _setDriveRoot.Text;
        GoogleDrive.Enabled = _driveEnabled.Checked;

        FtpUploader.Host = _ftpHost.Text;
        FtpUploader.Port = (int)_ftpPort.Value;
        FtpUploader.User = _ftpUser.Text;
        if (!string.IsNullOrEmpty(_ftpPass.Text)) FtpUploader.SetPassword(_ftpPass.Text);
        _ftpPass.Text = "";
        _ftpPass.PlaceholderText = FtpUploader.HasPassword ? SavedPassword : "";
        FtpUploader.RootFolder = string.IsNullOrWhiteSpace(_ftpRoot.Text) ? "PleskBackup" : _ftpRoot.Text;
        FtpUploader.AllowPlain = _ftpPlain.Checked;
        FtpUploader.Enabled = _ftpEnabled.Checked;
        _ftpRoot.Text = FtpUploader.RootFolder;
        RefreshFtpStatus();

        if (!quiet)
        {
            var missing = FtpMissingServers();
            if (missing.Count > 0) Warn(T("Saved, but these servers will not upload to FTP because their settings are incomplete:") + "\r\n" + string.Join(Comma, missing));
            else Msg(T("Saved"));
        }
    }

    /// Drive/FTP fields are greyed out while their option is off; "keep local copy" is forced on
    /// when no upload destination is enabled (the local file is then the only copy).
    void UpdateOptionalState()
    {
        foreach (var c in _driveFields) c.Enabled = _driveEnabled.Checked;
        foreach (var c in _ftpFields) c.Enabled = _ftpEnabled.Checked;
        if (_driveEnabled.Checked) RefreshDriveStatus(); // re-applies connect/disconnect button states

        // a server with its own FTP is an upload destination too
        bool anyUpload = _driveEnabled.Checked || _ftpEnabled.Checked || Repo.GetServers().Any(s => s.FtpOwn);
        _setKeepLocal.Enabled = anyUpload;
        if (!anyUpload) _setKeepLocal.Checked = true;
    }

    /// Active servers that should upload to FTP (own, or global enabled) but whose FTP data is incomplete.
    static List<string> FtpMissingServers() =>
        Repo.GetServers().Where(s => s.IsActive && FtpUploader.IsWanted(s) && !FtpUploader.For(s).IsConfigured)
            .Select(s => s.Name).ToList();

    void RefreshFtpStatus()
    {
        var servers = Repo.GetServers();
        int own = servers.Count(s => s.FtpOwn);
        string ownText = own > 0 ? "\r\n" + T("{0} server(s) use their own FTP (see the Servers page)", own) : "";
        var missing = FtpMissingServers();

        if (missing.Count > 0)
        {
            _ftpStatus.Text = T("✖ FTP settings are incomplete for: {0}", string.Join(Comma, missing));
            _ftpStatus.ForeColor = Theme.Red;
        }
        else if (FtpUploader.Enabled && !FtpUploader.IsConfigured && own < servers.Count)
        { _ftpStatus.Text = T("✖ The shared FTP is on, but its settings are incomplete") + ownText; _ftpStatus.ForeColor = Theme.Red; }
        else if (FtpUploader.Enabled)
        { _ftpStatus.Text = T("✔ The shared FTP is on") + ownText; _ftpStatus.ForeColor = Theme.Green; }
        else
        { _ftpStatus.Text = T("○ The shared FTP is off") + ownText; _ftpStatus.ForeColor = Theme.Muted; }
    }

    async Task TestFtp(Button btn)
    {
        SaveAllSettings(quiet: true);
        if (!FtpUploader.IsConfigured) { Warn(T("Fill in the host, user name and password")); return; }
        using var busy = Busy(btn, T("Testing the FTP connection..."));
        try
        {
            if (!await WithApproval(() => TestFtpTarget(FtpUploader.Global))) return;
            Msg(T("FTP connection works ✔ {0} — folder {1} is ready", FtpUploader.Host, FtpUploader.RootFolder));
        }
        catch (Exception ex) { Warn(T("FTP connection failed: {0}", ex.InnerException?.Message ?? ex.Message)); }
    }

    void LoadSettings()
    {
        _setOutput.Text = AppSettings.OutputFolder;
        _setTimeout.Value = Math.Clamp(AppSettings.TimeoutMinutes, 1, 120);
        _setShowBrowser.Checked = AppSettings.ShowBrowser;
        _setKeepLocal.Checked = AppSettings.KeepLocalCopy;
        _setDriveRoot.Text = GoogleDrive.RootFolder;
        RefreshDriveStatus();

        _ftpEnabled.Checked = FtpUploader.Enabled;
        _ftpHost.Text = FtpUploader.Host;
        _ftpPort.Value = Math.Clamp(FtpUploader.Port, 1, 65535);
        _ftpUser.Text = FtpUploader.User;
        _ftpPass.Text = "";
        _ftpPass.PlaceholderText = FtpUploader.HasPassword ? SavedPassword : "";
        _ftpRoot.Text = FtpUploader.RootFolder;
        _ftpPlain.Checked = FtpUploader.AllowPlain;
        RefreshFtpStatus();

        _driveEnabled.Checked = GoogleDrive.Enabled;
        _setKeepLocal.Checked = AppSettings.KeepLocalCopy;
        UpdateOptionalState();
    }

    void RefreshDriveStatus()
    {
        bool connected = GoogleDrive.IsConnected;
        if (connected)
        {
            var email = GoogleDrive.ConnectedEmail;
            _driveStatus.Text = string.IsNullOrEmpty(email) ? T("✔ Connected") : T("✔ Connected as {0}", email);
            _driveStatus.ForeColor = Theme.Green;
        }
        else
        {
            _driveStatus.Text = GoogleDrive.HasClientSecret
                ? T("✖ Not connected. Press Connect Google Drive.")
                : T("✖ Not connected. Choose the client_secret.json file first.");
            _driveStatus.ForeColor = Theme.Red;
        }
        _btnDriveConnect.Enabled = GoogleDrive.HasClientSecret && !connected;
        _btnDriveDisconnect.Enabled = connected;
    }

    void PickClientSecret()
    {
        using var dlg = new OpenFileDialog { Filter = "client_secret (*.json)|*.json", Title = T("Choose the OAuth client file (Desktop app)") };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        try
        {
            GoogleDrive.ImportClientSecret(dlg.FileName);
            RefreshDriveStatus();
            Msg(T("The file is saved. Now press Connect Google Drive."));
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    async Task ConnectDrive()
    {
        using var busy = Busy(_btnDriveConnect, T("… Allow access in the browser"));
        _driveStatus.Text = T("… Allow access in the browser");
        _driveStatus.ForeColor = Theme.Accent;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            var email = await Task.Run(() => GoogleDrive.ConnectAsync(cts.Token));
            Msg(T("Google Drive is connected ✔") + $"\r\n{email}");
        }
        catch (OperationCanceledException) { Warn(T("Timed out. Try again.")); }
        catch (Exception ex) { Warn(T("Could not connect: {0}", ex.Message)); }
        finally { busy.Dispose(); RefreshDriveStatus(); }
    }

    async Task DisconnectDrive()
    {
        if (!Confirm(T("Disconnect Google Drive? Backups will not be uploaded there until you connect it again."))) return;
        await Task.Run(GoogleDrive.DisconnectAsync);
        RefreshDriveStatus();
    }

    // =====================================================================
    // UI helpers
    // =====================================================================
    static TextBox AddText(FormPanel p, string label, bool ltr = false)
    {
        p.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
        var tb = new TextBox();
        if (ltr) tb.RightToLeft = RightToLeft.No;
        p.Controls.Add(tb);
        return tb;
    }

    static ComboBox AddCombo(FormPanel p, string label)
    {
        p.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
        var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        p.Controls.Add(cb);
        return cb;
    }

    static CheckBox AddCheck(FormPanel p, string label, bool value)
    {
        var cb = new CheckBox { Text = label, Checked = value, AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
        p.Controls.Add(cb);
        return cb;
    }

    static NumericUpDown AddNumber(FormPanel p, string label, int min, int max)
    {
        p.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
        var n = new NumericUpDown { Minimum = min, Maximum = max, Width = 100 };
        p.Controls.Add(n);
        return n;
    }

    static void AddHint(FormPanel p, string text) =>
        p.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Font(8.5f), UseMnemonic = false });

    static void AddSection(FormPanel p, string text) =>
        p.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = Theme.Accent, Font = Theme.Font(10.5f, true), Margin = new Padding(3, 20, 3, 0) });

    static Label AddStatus(FormPanel p)
    {
        var l = new Label { AutoSize = true, Margin = new Padding(3, 10, 3, 3), Font = Theme.Font(9.5f, true), UseMnemonic = false };
        p.Controls.Add(l);
        return l;
    }

    // Uses the *selected* row, not CurrentRow: ClearSelection() keeps CurrentRow,
    // which made "New" reload the old record so "Save" updated it instead of adding.
    static int SelectedId(Grid g)
    {
        if (g.SelectedRows.Count == 0) return 0;
        var row = g.CurrentRow is { Selected: true } cur ? cur : g.SelectedRows[0];
        return row.Cells["Id"].Value is { } v ? Convert.ToInt32(v) : 0;
    }

    static void SelectRow(Grid g, int id)
    {
        foreach (DataGridViewRow r in g.Rows)
            if (Convert.ToInt32(r.Cells["Id"].Value) == id)
            {
                g.ClearSelection();
                r.Selected = true;
                g.CurrentCell = r.Cells.Cast<DataGridViewCell>().First(c => c.Visible);
                return;
            }
    }

    static bool Blank(params TextBox[] boxes)
    {
        if (boxes.Any(b => string.IsNullOrWhiteSpace(b.Text)))
        { Warn(T("Fill in the required fields")); return true; }
        return false;
    }

    static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        System.Diagnostics.Process.Start("explorer.exe", $"\"{path}\"");
    }

    static string SavedPassword => "●●●● " + T("(saved)");
    static string ActiveText(bool active) => active ? T("✔ Active") : T("○ Off");

    static MessageBoxOptions BoxOptions => IsArabic ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0;

    static void Msg(string text) =>
        MessageBox.Show(text, "Plesk Backup", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, BoxOptions);

    static void Warn(string text) =>
        MessageBox.Show(text, "Plesk Backup", MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, BoxOptions);

    static bool Confirm(string text) =>
        MessageBox.Show(text, "Plesk Backup", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, BoxOptions) == DialogResult.Yes;
}
