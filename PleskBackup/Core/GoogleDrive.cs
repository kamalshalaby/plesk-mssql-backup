using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Upload;
using Google.Apis.Util.Store;
using PleskBackup.Data;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace PleskBackup.Core;

/// Google Drive link (OAuth "Desktop app" client).
/// - client_secret.json is copied to data\google_client_secret.json
/// - the token (refresh token) is saved in data\google-token after the first sign-in,
///   so later runs (including Task Scheduler) upload without opening the browser.
/// Scope is drive.file: the app only sees the folders/files it created itself.
public static class GoogleDrive
{
    const string UserKey = "user";
    const string FolderMime = "application/vnd.google-apps.folder";
    static readonly string[] Scopes = { DriveService.Scope.DriveFile };

    // Both the client secret and the token are stored encrypted with DPAPI (same Windows user only).
    static string ClientSecretPath => Path.Combine(Db.DataFolder, "google_client_secret.dat");
    static string TokenFolder => Path.Combine(Db.DataFolder, "google-token-enc");
    static IDataStore Store => new ProtectedDataStore(TokenFolder);

    // files written in plain text by the first version -> migrated once, then deleted
    static string OldPlainSecret => Path.Combine(Db.DataFolder, "google_client_secret.json");
    static string OldPlainTokenFolder => Path.Combine(Db.DataFolder, "google-token");

    public static bool HasClientSecret { get { MigratePlainFiles(); return File.Exists(ClientSecretPath); } }

    static void MigratePlainFiles()
    {
        try
        {
            if (File.Exists(OldPlainSecret))
            {
                if (!File.Exists(ClientSecretPath))
                    File.WriteAllText(ClientSecretPath, Crypto.Protect(File.ReadAllText(OldPlainSecret)));
                File.Delete(OldPlainSecret);
            }
            if (Directory.Exists(OldPlainTokenFolder))
            {
                var old = new FileDataStore(OldPlainTokenFolder, fullPath: true).GetAsync<TokenResponse>(UserKey).GetAwaiter().GetResult();
                if (old != null) Store.StoreAsync(UserKey, old).GetAwaiter().GetResult();
                Directory.Delete(OldPlainTokenFolder, recursive: true);
            }
        }
        catch (Exception ex) { FileLog.Write("Drive migrate: " + ex.Message); }
    }

    static GoogleClientSecrets ReadSecrets(string json)
    {
        using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        return GoogleClientSecrets.FromStream(ms);
    }

    public static bool IsConnected =>
        HasClientSecret && Store.GetAsync<TokenResponse>(UserKey).GetAwaiter().GetResult()?.RefreshToken != null;

    public static string ConnectedEmail
    {
        get { try { return Crypto.Unprotect(Repo.GetSetting("DriveEmailEnc", "")); } catch { return ""; } }
        private set => Repo.SetSetting("DriveEmailEnc", Crypto.Protect(value));
    }

    /// Optional destination: off by default (local download is the main destination).
    public static bool Enabled
    {
        get { var v = Repo.GetSetting("DriveEnabled", null); return v == null ? IsConnected : v == "1"; }
        set => Repo.SetSetting("DriveEnabled", value ? "1" : "0");
    }

    public static string RootFolder
    {
        get => Repo.GetSetting("DriveRootFolder", "PleskBackup");
        set => Repo.SetSetting("DriveRootFolder", string.IsNullOrWhiteSpace(value) ? "PleskBackup" : value.Trim());
    }

    public static void ImportClientSecret(string sourcePath)
    {
        // validate it is a Desktop-app OAuth client, then store it encrypted
        var json = File.ReadAllText(sourcePath);
        GoogleClientSecrets parsed;
        try { parsed = ReadSecrets(json); } catch { parsed = null; }
        if (string.IsNullOrEmpty(parsed?.Secrets?.ClientId))
            throw new Exception(T("This is not a valid client_secret file (OAuth client of type Desktop app)"));
        Directory.CreateDirectory(Db.DataFolder);
        File.WriteAllText(ClientSecretPath, Crypto.Protect(json));
    }

    /// Opens the browser automatically for Google sign-in, then saves the token. Returns the account email.
    public static async Task<string> ConnectAsync(CancellationToken ct)
    {
        if (!HasClientSecret) throw new Exception(T("Choose the client_secret.json file first"));
        var cred = await AuthorizeAsync(ct);
        using var svc = Service(cred);
        var about = svc.About.Get();
        about.Fields = "user(emailAddress)";
        var email = (await about.ExecuteAsync(ct)).User?.EmailAddress ?? "";
        ConnectedEmail = email;
        return email;
    }

    public static async Task DisconnectAsync()
    {
        try
        {
            var token = await Store.GetAsync<TokenResponse>(UserKey);
            if (token != null && HasClientSecret)
            {
                var cred = await AuthorizeAsync(CancellationToken.None);
                await cred.RevokeTokenAsync(CancellationToken.None);
            }
        }
        catch { /* revoke is best effort */ }
        await Store.ClearAsync();
        ConnectedEmail = "";
    }

    /// Uploads a file into RootFolder/subPath (folders are created if missing). Returns the Drive file id.
    public static async Task<string> UploadAsync(string localPath, string subPath, Action<string> log, CancellationToken ct)
    {
        if (!IsConnected) throw new Exception(T("Google Drive is not connected"));
        var cred = await AuthorizeAsync(ct); // uses the saved token, no browser
        using var svc = Service(cred);

        var parentId = "root";
        var sep = new[] { '/', '\\' };
        var opts = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
        var parts = RootFolder.Split(sep, opts) // root may be nested, e.g. "Backups/Plesk"
            .Concat((subPath ?? "").Split(sep, opts));
        foreach (var name in parts)
            parentId = await FindOrCreateFolderAsync(svc, name, parentId, ct);

        var meta = new DriveFile { Name = Path.GetFileName(localPath), Parents = new[] { parentId } };
        await using var stream = File.OpenRead(localPath);
        var req = svc.Files.Create(meta, stream, "application/zip");
        req.Fields = "id";
        req.ChunkSize = 10 * ResumableUpload.MinimumChunkSize; // 2.5 MB

        long total = stream.Length;
        int lastPct = -1;
        req.ProgressChanged += p =>
        {
            if (p.Status != UploadStatus.Uploading || total == 0) return;
            int pct = (int)(p.BytesSent * 100 / total) / 25 * 25;
            if (pct > lastPct && pct < 100) { lastPct = pct; log?.Invoke(T("Uploading to Drive {0}%", pct)); }
        };

        var result = await req.UploadAsync(ct);
        if (result.Status != UploadStatus.Completed)
            throw result.Exception ?? new Exception(T("Upload to Google Drive failed"));
        return req.ResponseBody.Id;
    }

    /// Moves files the app uploaded to the Drive trash (Google empties it after 30 days).
    public static async Task TrashAsync(IEnumerable<string> fileIds, Action<string> onDone, Action<string, string> onError, CancellationToken ct)
    {
        if (!IsConnected) throw new Exception(T("Google Drive is not connected"));
        var cred = await AuthorizeAsync(ct);
        using var svc = Service(cred);
        foreach (var id in fileIds)
        {
            try
            {
                await svc.Files.Update(new DriveFile { Trashed = true }, id).ExecuteAsync(ct);
                onDone(id);
            }
            catch (Google.GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound) { onDone(id); }
            catch (Exception ex) when (ex is not OperationCanceledException) { onError(id, ex.Message); }
        }
    }

    // ------------------------------------------------------------

    static async Task<UserCredential> AuthorizeAsync(CancellationToken ct)
    {
        var secrets = ReadSecrets(Crypto.Unprotect(await File.ReadAllTextAsync(ClientSecretPath, ct))).Secrets;
        // If a saved token exists it is reused; otherwise the default browser opens for sign-in.
        return await GoogleWebAuthorizationBroker.AuthorizeAsync(secrets, Scopes, UserKey, ct, Store);
    }

    static DriveService Service(UserCredential cred) =>
        new(new BaseClientService.Initializer { HttpClientInitializer = cred, ApplicationName = "PleskBackup" });

    static async Task<string> FindOrCreateFolderAsync(DriveService svc, string name, string parentId, CancellationToken ct)
    {
        var list = svc.Files.List();
        list.Q = $"mimeType='{FolderMime}' and name='{name.Replace("\\", "\\\\").Replace("'", "\\'")}' " +
                 $"and '{parentId}' in parents and trashed=false";
        list.Fields = "files(id)";
        list.Spaces = "drive";
        var found = (await list.ExecuteAsync(ct)).Files?.FirstOrDefault();
        if (found != null) return found.Id;

        var create = svc.Files.Create(new DriveFile { Name = name, MimeType = FolderMime, Parents = new[] { parentId } });
        create.Fields = "id";
        return (await create.ExecuteAsync(ct)).Id;
    }
}
