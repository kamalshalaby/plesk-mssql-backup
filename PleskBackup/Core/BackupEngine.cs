using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using PleskBackup.Data;

namespace PleskBackup.Core;

public class BackupEngine
{
    readonly Action<string> _log;

    /// Scheduled runs never show the browser window.
    public bool ForceHeadless { get; init; }

    /// Called (on a worker thread) whenever the state of a run changed.
    public Action RunChanged { get; init; }

    public BackupEngine(Action<string> log = null)
    {
        _log = msg =>
        {
            FileLog.Write(msg);
            log?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
        };
    }

    /// Manual run: one attempt per database. Returns number of failures. The caller holds RunLock.
    public Task<int> RunAsync(List<DbInfo> dbs, CancellationToken ct = default) =>
        RunJobsAsync(dbs.Select(d => new BackupJob { Db = d }).ToList(), ct);

    /// Runs the given jobs. Logs in once per server. Returns number of failures.
    public async Task<int> RunJobsAsync(List<BackupJob> jobs, CancellationToken ct = default)
    {
        int failed = 0;
        if (jobs.Count == 0) { _log(T("No databases to back up.")); return 0; }

        using var awake = new KeepAwake();
        CleanIncomplete();
        _log(T("Starting the backup of {0} database(s)", jobs.Count));

        // dumps that already exist only need their missing uploads: no browser, no new dump
        foreach (var job in jobs.Where(j => j.UploadRunId > 0))
        {
            ct.ThrowIfCancellationRequested();
            Repo.BeginUploadRetry(job.UploadRunId, job.Attempt);
            _log($"[{job.Db.DbName}] " + T("Uploading again (attempt {0} of {1})", job.Attempt, job.MaxAttempts));
            if (!await UploadAsync(job, Repo.GetServer(job.Db.ServerId), job.UploadRunId, ct)) failed++;
        }

        // a fresh Playwright driver + browser per server: after the first server finished, the shared
        // driver process exited, so the next server failed with "Process exited"
        IPlaywright pw = null;
        IBrowser browser = null;
        try
        {
        foreach (var group in jobs.Where(j => j.UploadRunId == 0).GroupBy(j => j.Db.ServerId))
        {
            ct.ThrowIfCancellationRequested();
            var server = Repo.GetServer(group.Key);

            IBrowserContext context;
            IPage page;
            try
            {
                pw = await Playwright.CreateAsync();
                Directory.CreateDirectory(IncompleteFolder);
                browser = await LaunchAsync(pw, server, ForceHeadless || !AppSettings.ShowBrowser, IncompleteFolder);
                context = await browser.NewContextAsync(new() { AcceptDownloads = true });
                page = await context.NewPageAsync();
                page.SetDefaultTimeout(60_000);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // this server can't run, but the other servers still should
                _log($"[{server.Name}] " + T("Could not open the browser: {0}", FileLog.Brief(ex.Message)));
                foreach (var job in group)
                {
                    Fail(job, Repo.StartRun(job.Db.Id, job.Slot, job.Attempt), "Browser: " + FileLog.Brief(ex.Message));
                    failed++;
                }
                await CloseBrowserAsync(browser, server.Name);
                await DisposeDriverAsync(pw);
                browser = null; pw = null;
                continue;
            }

            string loginError = null;
            try
            {
                await LoginAsync(page, server);
            }
            catch (Exception ex)
            {
                loginError = FileLog.Brief(ex.Message);
                _log($"[{server.Name}] " + T("Sign-in failed: {0}", loginError));
                await SaveScreenshot(page, $"login_{server.Name}");
            }

            foreach (var job in group)
            {
                ct.ThrowIfCancellationRequested();
                var db = job.Db;
                var runId = Repo.StartRun(db.Id, job.Slot, job.Attempt);
                RunChanged?.Invoke();
                if (job.Attempt > 1) _log($"[{db.DbName}] " + T("Attempt {0} of {1}", job.Attempt, job.MaxAttempts));

                if (loginError != null)
                {
                    Fail(job, runId, "Login failed: " + loginError);
                    failed++;
                    continue;
                }

                try
                {
                    var (path, size) = await DumpAsync(page, server, db, ct);
                    // saved as "uploads missing" first: if the program dies here, only the uploads are repeated
                    Repo.FinishRun(runId, RunStatus.Success, path, size, null,
                        GoogleDrive.Enabled && db.UploadToDrive, FtpUploader.IsWanted(server));
                    _log($"[{db.DbName}] " + T("Backup done ({0:F2} MB)", size / 1024.0 / 1024.0));
                }
                catch (Exception ex)
                {
                    failed++;
                    var shot = await SaveScreenshot(page, db.DbName);
                    var error = FileLog.Brief(ex.Message);
                    Fail(job, runId, error + (shot != null ? $" | {shot}" : ""));
                    _log($"[{db.DbName}] " + T("Failed: {0}", error));
                    continue;
                }

                if (!await UploadAsync(job, server, runId, ct)) failed++;
                RunChanged?.Invoke();
            }

            await SafeCloseAsync(() => context.CloseAsync(), server.Name);
            await CloseBrowserAsync(browser, server.Name);
            await DisposeDriverAsync(pw);
            browser = null; pw = null;
        }
        }
        finally
        {
            // the work is already saved; a browser that died/was closed must not fail the whole run
            await CloseBrowserAsync(browser, "Browser");
            await DisposeDriverAsync(pw);
            CleanIncomplete();
        }

        _log(T("Finished. Succeeded {0} / failed {1}", jobs.Count - failed, failed));
        return failed;
    }

    void Fail(BackupJob job, int runId, string error)
    {
        Repo.FinishRun(runId, RunStatus.Failed, null, 0, error);
        PlanRetry(job, runId);
        RunChanged?.Invoke();
    }

    static void PlanRetry(BackupJob job, int runId) =>
        Repo.SetNextRetry(runId, job.Attempt < job.MaxAttempts ? DateTime.Now.AddMinutes(Scheduler.RetryMinutes) : null);

    /// Uploads the run's file to every destination it is still missing from, then cleans up old copies.
    /// An option that is switched on but not set up counts as a failure, otherwise nobody would notice.
    async Task<bool> UploadAsync(BackupJob job, ServerInfo server, int runId, CancellationToken ct)
    {
        var db = job.Db;
        var run = Repo.GetRun(runId);
        var path = run.LocalPath;
        // an option switched off in the meantime is no longer wanted
        bool drive = run.PendingDrive && GoogleDrive.Enabled && db.UploadToDrive;
        bool ftpPending = run.PendingFtp && FtpUploader.IsWanted(server);

        if (drive)
        {
            try
            {
                if (!GoogleDrive.IsConnected) throw new Exception(T("Google Drive is not connected (connect it on the Settings page)"));
                var sub = $"{server.Name}/{(string.IsNullOrWhiteSpace(db.DriveFolder) ? db.DbName : db.DriveFolder)}";
                _log($"[{db.DbName}] " + T("Uploading to Google Drive..."));
                var fileId = await GoogleDrive.UploadAsync(path, sub, m => _log($"[{db.DbName}] {m}"), ct);
                Repo.SetRunDrive(runId, fileId);
                drive = false;
                Repo.SetPending(runId, drive, ftpPending);
                _log($"[{db.DbName}] " + T("Uploaded to Google Drive ✔"));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Repo.AddRunError(runId, "Drive: " + ex.Message);
                _log($"[{db.DbName}] " + T("Upload to Drive failed: {0}", ex.Message));
            }
        }

        if (ftpPending)
        {
            try
            {
                // each server uploads to its own FTP when it has one, otherwise to the global FTP
                var ftp = FtpUploader.For(server);
                if (!ftp.IsConfigured) throw new Exception(ftp.OwnServer ? T("The FTP settings of this server are incomplete") : T("The shared FTP settings are incomplete"));
                _log($"[{db.DbName}] " + T("Uploading to FTP ({0})...", ftp.Host));
                // own FTP belongs to this server only, so no server-name folder there
                var remote = await FtpUploader.UploadAsync(ftp, path, ftp.OwnServer ? db.DbName : $"{server.Name}/{db.DbName}",
                    m => _log($"[{db.DbName}] {m}"), ct);
                Repo.SetRunFtp(runId, remote, Crypto.Protect(ftp.Key));
                ftpPending = false;
                _log($"[{db.DbName}] " + T("Uploaded to FTP ✔"));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Repo.AddRunError(runId, "FTP: " + ex.Message);
                _log($"[{db.DbName}] " + T("Upload to FTP failed: {0}", ex.Message));
            }
        }

        Repo.SetPending(runId, drive, ftpPending);
        if (drive || ftpPending)
        {
            PlanRetry(job, runId);
            if (!AppSettings.KeepLocalCopy) _log($"[{db.DbName}] " + T("The local copy was kept because the upload did not finish"));
            return false;
        }

        // free local disk space only when every enabled destination has the file
        run = Repo.GetRun(runId);
        bool onDrive = !string.IsNullOrEmpty(run.DriveFileId), onFtp = !string.IsNullOrEmpty(run.FtpPath);
        if (!AppSettings.KeepLocalCopy && (onDrive || onFtp))
        {
            try
            {
                File.Delete(path);
                Repo.SetRunLocalDeleted(runId);
                _log($"[{db.DbName}] " + T("Local copy deleted (it is on {0})", onDrive && onFtp ? "Drive + FTP" : onDrive ? "Drive" : "FTP"));
            }
            catch (Exception ex) { _log($"[{db.DbName}] " + T("Could not delete the local copy: {0}", ex.Message)); }
        }

        await Retention.ApplyAsync(db, server, _log, ct);
        return true;
    }

    Task DisposeDriverAsync(IPlaywright p) =>
        p == null ? Task.CompletedTask : SafeCloseAsync(() => { p.Dispose(); return Task.CompletedTask; }, "Playwright");

    Task CloseBrowserAsync(IBrowser b, string what) =>
        b == null ? Task.CompletedTask : SafeCloseAsync(() => b.CloseAsync(), what);

    async Task SafeCloseAsync(Func<Task> close, string what)
    {
        try { await close(); }
        catch (Exception ex) { FileLog.Write($"[{what}] " + T("Ignored an error while closing the browser: {0}", ex.Message)); }
    }

    /// Throws UntrustedCertificateException so the screen can show the certificate and ask.
    public async Task<bool> TestLoginAsync(ServerInfo server)
    {
        using var pw = await Playwright.CreateAsync();
        await using var browser = await LaunchAsync(pw, server);
        var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(60_000);
        try
        {
            await LoginAsync(page, server);
            _log($"[{server.Name}] " + T("Signed in"));
            return true;
        }
        catch (Exception ex) when (ex is not UntrustedCertificateException)
        {
            _log($"[{server.Name}] " + T("Sign-in failed: {0}", FileLog.Brief(ex.Message)));
            return false;
        }
    }

    // ------------------------------------------------------------

    static Task<IBrowser> LaunchAsync(IPlaywright pw, ServerInfo server, bool headless, string downloads = null)
    {
        var url = new Uri(server.Url);
        var key = CertTrust.ApprovedKey(CertTrust.Plesk, url.IdnHost, url.Port);
        return pw.Chromium.LaunchAsync(new()
        {
            Channel = "msedge",   // uses Edge installed on Windows
            Headless = headless,
            DownloadsPath = downloads,
            // Edge itself rejects every other certificate that is not valid
            Args = key == "" ? null : new[] { "--ignore-certificate-errors-spki-list=" + key }
        });
    }

    Task<IBrowser> LaunchAsync(IPlaywright pw, ServerInfo server) =>
        LaunchAsync(pw, server, ForceHeadless || !AppSettings.ShowBrowser);

    /// https, or this PC itself.
    public static bool IsSafeAddress(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    static async Task OpenAsync(IPage page, string address)
    {
        try { await page.GotoAsync(address); }
        catch (PlaywrightException ex) when (ex.Message.Contains("ERR_CERT_"))
        {
            if (await CertTrust.ProbeAsync(CertTrust.Plesk, new Uri(address)) is { } untrusted) throw untrusted;
            throw;
        }
    }

    /// Edge also accepts an approved key that is only *attached* to somebody else's certificate, so before
    /// the password is typed the server's own certificate is compared.
    static async Task CheckCertificateAsync(IPage page, ServerInfo server, ICDPSession cdp)
    {
        var approvedFor = new Uri(server.Url);
        var url = new Uri(page.Url);
        if (url.Scheme != Uri.UriSchemeHttps) return;
        var reply = await cdp.SendAsync("Network.getCertificate", new() { ["origin"] = url.GetLeftPart(UriPartial.Authority) });
        var chain = reply.Value.GetProperty("tableNames").EnumerateArray()
            .Select(c => new X509Certificate2(Convert.FromBase64String(c.GetString()))).ToList();
        if (chain.Count == 0) throw new Exception(T("Could not read the certificate of {0}", url.IdnHost));

        if (!CertTrust.IsApproved(CertTrust.Plesk, approvedFor.IdnHost, approvedFor.Port, chain[0]) &&
            !CertTrust.IsValid(chain[0], chain.Skip(1), url.IdnHost))
            throw new UntrustedCertificateException(CertTrust.Plesk, approvedFor.IdnHost, approvedFor.Port, chain[0]);
    }

    async Task LoginAsync(IPage page, ServerInfo server)
    {
        _log($"[{server.Name}] " + T("Signing in..."));
        if (!IsSafeAddress(server.Url)) throw new Exception(T("The address must start with https://, otherwise the password is sent without encryption"));

        // without an approved certificate Edge does the normal checks and there is nothing to compare.
        // Edge only remembers certificates of pages opened after Network.enable.
        var address = new Uri(server.Url);
        ICDPSession cdp = null;
        if (CertTrust.ApprovedKey(CertTrust.Plesk, address.IdnHost, address.Port) != "")
        {
            cdp = await page.Context.NewCDPSessionAsync(page);
            await cdp.SendAsync("Network.enable");
        }
        await OpenAsync(page, server.Url);

        var pass = page.Locator("input[type='password']");
        if (await pass.CountAsync() == 0) return; // already logged in
        if (!IsSafeAddress(page.Url)) throw new Exception(T("Plesk opened a page without encryption, so the password was not sent"));
        if (cdp != null) await CheckCertificateAsync(page, server, cdp);

        await page.Locator("input[name='login_name']").FillAsync(server.Username);
        await pass.FillAsync(Crypto.Unprotect(server.PasswordEnc));
        await pass.PressAsync("Enter");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        if (await page.Locator("input[type='password']").CountAsync() > 0)
            throw new Exception(T("Wrong user name or password"));
    }

    async Task<(string path, long size)> DumpAsync(IPage page, ServerInfo server, DbInfo db, CancellationToken ct)
    {
        _log($"[{db.DbName}] " + T("Opening the dump page..."));
        await OpenAsync(page, db.DumpUrl);

        // session may have expired -> login again and reopen
        if (await page.Locator("input[type='password']").CountAsync() > 0)
        {
            await LoginAsync(page, server);
            await OpenAsync(page, db.DumpUrl);
        }

        var export = await PrepareExportAsync(page, db);
        var datedName = await UseFixedNameAsync(page, db);

        _log($"[{db.DbName}] " + T("Exporting and downloading..."));
        var download = await page.RunAndWaitForDownloadAsync(() => export.ClickAsync(),
            new() { Timeout = AppSettings.TimeoutMinutes * 60_000 }).WaitAsync(ct);
        var file = await WaitForFileAsync(download, ct);

        Verify(file);
        CheckIsNew(file, db);

        var folder = Path.Combine(AppSettings.OutputFolder, Safe(server.Name), Safe(db.DbName));
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, datedName == null ? download.SuggestedFilename
            : Safe(datedName) + Path.GetExtension(download.SuggestedFilename));
        // an older backup is never overwritten
        if (File.Exists(target))
            target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(target)}_{DateTime.Now:yyyyMMdd_HHmmss}{Path.GetExtension(target)}");
        File.Move(file, target);
        return (target, new FileInfo(target).Length);
    }

    /// Downloads arrive here first, on the same drive as the backups. Only a complete, checked file is moved out,
    /// so a partial file never looks like a backup.
    static string IncompleteFolder => Path.Combine(AppSettings.OutputFolder, ".incomplete");

    /// What a stopped program or PC left behind. The caller holds RunLock, so nobody is using it.
    static void CleanIncomplete()
    {
        try { if (Directory.Exists(IncompleteFolder)) Directory.Delete(IncompleteFolder, recursive: true); }
        catch { /* next time */ }
    }

    /// A download that receives nothing for this long is given up. The total time is not limited.
    public static TimeSpan StallTime = TimeSpan.FromMinutes(3);

    static async Task<string> WaitForFileAsync(IDownload download, CancellationToken ct)
    {
        var done = download.PathAsync();
        long last = -1;
        var lastChange = DateTime.UtcNow;
        while (await Task.WhenAny(done, Task.Delay(1000)) != done)
        {
            var size = IncompleteSize();
            if (size != last) { last = size; lastChange = DateTime.UtcNow; }
            bool stalled = DateTime.UtcNow - lastChange > StallTime;
            if (!stalled && !ct.IsCancellationRequested) continue;

            try { await download.CancelAsync().WaitAsync(TimeSpan.FromSeconds(10)); } catch { /* the browser is closed later anyway */ }
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException(T("The download stopped: nothing arrived for {0:0.#} minutes", StallTime.TotalMinutes));
        }
        try { return await done; }
        catch (PlaywrightException ex)
        {
            throw new Exception(T("The download was interrupted ({0}). Check the internet connection and the disk space. Free space: {1}", ex.Message, FreeSpace()));
        }
    }

    static long IncompleteSize()
    {
        long total = 0;
        try
        {
            foreach (var f in Directory.GetFiles(IncompleteFolder))
                try
                {
                    // opened, because Windows does not update the listed size of a file that is being written
                    using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    total += s.Length;
                }
                catch { /* just renamed or removed */ }
        }
        catch { }
        return total;
    }

    static string FreeSpace()
    {
        try { return $"{new DriveInfo(Path.GetFullPath(AppSettings.OutputFolder)).AvailableFreeSpace / 1073741824.0:F1} GB"; }
        catch { return "?"; } // network folder
    }

    /// Ticks "Automatically download" and returns the export button.
    /// The checkbox is found by its id (the same in every language) or its English text. When neither is there,
    /// or the button is not in English, the form is used, and only when it is unambiguous. It never guesses.
    async Task<ILocator> PrepareExportAsync(IPage page, DbInfo db)
    {
        const string id = "#downloadDumpAutomatically";
        var known = page.Locator(id).Or(page.GetByLabel("Automatically download the dump after its creation"));
        var anyForm = page.Locator("form:has(input[type='checkbox'])");

        // without access to the database, Plesk goes to its home page instead
        var limit = DateTime.Now.AddSeconds(60);
        int elsewhere = 0;
        while (await known.CountAsync() == 0)
        {
            bool onDumpPage = new Uri(page.Url).AbsolutePath.TrimEnd('/').EndsWith("/dump", StringComparison.OrdinalIgnoreCase);
            if (onDumpPage && await anyForm.CountAsync() > 0) break;
            elsewhere = onDumpPage ? 0 : elsewhere + 1;
            if (elsewhere >= 10) // 5 seconds, in case it is only passing through
                throw new Exception(T("Plesk did not open the export page of {0}. The database was deleted or moved, or this account has no access to it. Open it in Plesk and copy the address of its Export Dump page again.", db.DbName));
            if (DateTime.Now > limit) throw new TimeoutException(T("The export page of {0} did not load within a minute", db.DbName));
            await Task.Delay(500);
        }

        bool found = await known.CountAsync() > 0;
        if (found)
        {
            var english = page.GetByRole(AriaRole.Button, new() { Name = "Export Dump" });
            if (await english.CountAsync() > 0)
            {
                await TickAsync(known.First);
                return english;
            }
        }

        var form = await page.Locator($"form:has({id})").CountAsync() > 0 ? page.Locator($"form:has({id})") : anyForm;
        var box = found ? known : form.Locator("input[type='checkbox']");
        var submit = form.Locator("button[type='submit']:visible, input[type='submit']:visible");
        if (await form.CountAsync() != 1 || await box.CountAsync() != 1 || await submit.CountAsync() != 1)
            throw new Exception(T("Could not recognise the export page. Set the Plesk interface language to English for this account, then try again."));

        _log($"[{db.DbName}] " + T("The Plesk panel is not in English: using the page layout instead of its texts"));
        await TickAsync(box);
        return submit;
    }

    /// Plesk leaves every dump in the hosting account. Its suggested name has the date in it, so they would fill the
    /// account; with a fixed name each dump replaces the last one. Returns the dated name for the local file,
    /// or null when the name field was not recognised (the backup then runs with the name Plesk chose).
    async Task<string> UseFixedNameAsync(IPage page, DbInfo db)
    {
        var fields = page.Locator("input:visible:not([type='checkbox']):not([type='radio'])");
        ILocator field = null;
        string dated = null;
        for (int i = 0, n = await fields.CountAsync(); i < n; i++)
        {
            var value = await fields.Nth(i).InputValueAsync();
            if (!DatedName.IsMatch(value)) continue;
            if (field != null) { field = null; break; } // not sure which one
            field = fields.Nth(i);
            dated = value;
        }
        if (field == null)
        {
            _log($"[{db.DbName}] " + T("Could not set a fixed file name, so this dump stays in the hosting account next to the older ones"));
            return null;
        }
        await field.FillAsync(DatedName.Replace(dated, "") + "_PleskBackup");
        return dated;
    }

    static readonly Regex DatedName = new(@"_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}$");

    /// Two dumps are never byte-for-byte the same, so an identical file means Plesk sent the previous one.
    static void CheckIsNew(string file, DbInfo db)
    {
        string hash;
        using (var s = File.OpenRead(file)) hash = Convert.ToHexString(SHA256.HashData(s));
        var key = "LastDump:" + db.Id;
        if (Repo.GetSetting(key, "") == hash)
        {
            File.Delete(file);
            throw new Exception(T("Plesk sent the previous dump again instead of a new one"));
        }
        Repo.SetSetting(key, hash);
    }

    /// Plesk draws its own checkbox on top of the real one, so a mouse click never reaches it: click the element itself.
    static async Task TickAsync(ILocator box)
    {
        for (int i = 0; i < 5; i++)
        {
            if (await box.IsCheckedAsync()) return;
            await box.EvaluateAsync("e => e.click()");
            await Task.Delay(300); // the page may redraw the checkbox
        }
        if (!await box.IsCheckedAsync())
            throw new Exception(T("Could not tick \"Automatically download\" on the Plesk page"));
    }

    /// Checks the zip contains a native SQL Server backup (MTF header "TAPE").
    static void Verify(string zipPath)
    {
        var fi = new FileInfo(zipPath);
        if (!fi.Exists || fi.Length < 1024)
            throw new Exception(T("The downloaded file is empty or too small"));

        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.FirstOrDefault()
            ?? throw new Exception(T("The zip file is empty"));

        using var s = entry.Open();
        var header = new byte[4];
        int read = s.Read(header, 0, 4);
        if (read < 4 || System.Text.Encoding.ASCII.GetString(header) != "TAPE")
            throw new Exception(T("The file is not a valid SQL Server backup"));
    }

    async Task<string> SaveScreenshot(IPage page, string name)
    {
        try
        {
            var folder = Path.Combine(FileLog.Folder, "screenshots");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"{Safe(name)}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            await page.ScreenshotAsync(new() { Path = path, FullPage = true });
            return path;
        }
        catch { return null; }
    }

    static string Safe(string s) =>
        string.Join("_", (s ?? "unnamed").Split(Path.GetInvalidFileNameChars())).Trim();
}
