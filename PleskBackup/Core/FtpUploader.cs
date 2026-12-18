using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using FluentFTP;
using FluentFTP.Exceptions;
using PleskBackup.Data;

namespace PleskBackup.Core;

/// FTP / FTPS upload. All connection data (host, user, password) is stored encrypted with DPAPI.
public static class FtpUploader
{
    public static bool Enabled
    {
        get => Repo.GetSetting("FtpEnabled", "0") == "1";
        set => Repo.SetSetting("FtpEnabled", value ? "1" : "0");
    }

    public static string Host
    {
        get => Crypto.Unprotect(Repo.GetSetting("FtpHostEnc", ""));
        set => Repo.SetSetting("FtpHostEnc", Crypto.Protect(value?.Trim() ?? ""));
    }

    public static int Port
    {
        get => int.TryParse(Repo.GetSetting("FtpPort", "21"), out var p) ? p : 21;
        set => Repo.SetSetting("FtpPort", value.ToString());
    }

    public static string User
    {
        get => Crypto.Unprotect(Repo.GetSetting("FtpUserEnc", ""));
        set => Repo.SetSetting("FtpUserEnc", Crypto.Protect(value?.Trim() ?? ""));
    }

    /// Write-only from the UI: the saved password is never shown again.
    public static void SetPassword(string plain) => Repo.SetSetting("FtpPassEnc", Crypto.Protect(plain ?? ""));
    public static bool HasPassword => !string.IsNullOrEmpty(Repo.GetSetting("FtpPassEnc", ""));
    static string Password => Crypto.Unprotect(Repo.GetSetting("FtpPassEnc", ""));

    public static string RootFolder
    {
        get => Repo.GetSetting("FtpRoot", "/PleskBackup");
        set => Repo.SetSetting("FtpRoot", "/" + (value ?? "").Trim().Trim('/'));
    }

    /// Off by default: without it, a server that has no TLS is refused before the password is sent.
    public static bool AllowPlain
    {
        get => Repo.GetSetting("FtpPlain", "0") == "1";
        set => Repo.SetSetting("FtpPlain", value ? "1" : "0");
    }

    /// Global (default) FTP is complete.
    public static bool IsConfigured => Global.IsConfigured;

    public static FtpTarget Global => new(Host, Port, User, Password, RootFolder, OwnServer: false, AllowPlain);

    /// The FTP a server uploads to: its own when set, otherwise the global one.
    public static FtpTarget For(ServerInfo s) =>
        s.FtpOwn
            ? new(Crypto.Unprotect(s.FtpHostEnc), s.FtpPort <= 0 ? 21 : s.FtpPort, Crypto.Unprotect(s.FtpUserEnc),
                  Crypto.Unprotect(s.FtpPassEnc), NormalizeRoot(s.FtpRoot), OwnServer: true, s.FtpPlain)
            : Global;

    /// A server uploads to FTP when it has its own FTP (always on), or when the global FTP is enabled.
    public static bool IsWanted(ServerInfo s) => s.FtpOwn || Enabled;

    public static string NormalizeRoot(string root) =>
        "/" + (string.IsNullOrWhiteSpace(root) ? "PleskBackup" : root.Trim().Trim('/'));

    public static async Task TestAsync(FtpTarget t, CancellationToken ct)
    {
        await using var client = await ConnectAsync(t, ct);
        await client.CreateDirectory(t.Root, true, ct);
    }

    /// Uploads to Root/subPath/fileName. Returns the remote path.
    public static async Task<string> UploadAsync(FtpTarget t, string localPath, string subPath, Action<string> log, CancellationToken ct)
    {
        if (!t.IsConfigured) throw new Exception(T("The FTP settings are incomplete"));
        await using var client = await ConnectAsync(t, ct);

        var dir = t.Root.TrimEnd('/');
        foreach (var part in (subPath ?? "").Split('/', '\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            dir += "/" + part;
        var remote = $"{dir}/{Path.GetFileName(localPath)}";

        int lastPct = -1;
        var progress = new Progress<FtpProgress>(p =>
        {
            int pct = (int)p.Progress / 25 * 25;
            if (pct > lastPct && pct > 0 && pct < 100) { lastPct = pct; log?.Invoke(T("Uploading to FTP {0}%", pct)); }
        });

        var status = await client.UploadFile(localPath, remote, FtpRemoteExists.Overwrite, createRemoteDir: true,
            FtpVerify.Retry, progress, ct);
        if (status != FtpStatus.Success) throw new Exception(T("Upload to FTP failed"));

        // make sure the full file arrived
        var remoteSize = await client.GetFileSize(remote, -1, ct);
        var localSize = new FileInfo(localPath).Length;
        if (remoteSize >= 0 && remoteSize != localSize)
            throw new Exception(T("The file size on FTP ({0}) does not match the original ({1})", remoteSize, localSize));

        return remote;
    }

    /// Deletes the given files (full remote paths). onDone is called for each file that is gone, onError for the rest.
    public static async Task DeleteAsync(FtpTarget t, IEnumerable<string> paths, Action<string> onDone, Action<string, string> onError, CancellationToken ct)
    {
        await using var client = await ConnectAsync(t, ct);
        foreach (var path in paths)
        {
            try
            {
                if (await client.FileExists(path, ct)) await client.DeleteFile(path, ct);
                onDone(path);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { onError(path, ex.Message); }
        }
    }

    static async Task<AsyncFtpClient> ConnectAsync(FtpTarget t, CancellationToken ct)
    {
        var client = new AsyncFtpClient(t.Host, new NetworkCredential(t.User, t.Password), t.Port);
        // Explicit = TLS or nothing. Auto = TLS first, plain FTP when the server doesn't support it.
        client.Config.EncryptionMode = t.AllowPlain ? FtpEncryptionMode.Auto : FtpEncryptionMode.Explicit;
        client.Config.ValidateCertificateRevocation = false; // like browsers: an unreachable revocation list is not an error
        UntrustedCertificateException untrusted = null;
        client.ValidateCertificate += (_, e) =>
        {
            var cert = new X509Certificate2(e.Certificate);
            e.Accept = e.PolicyErrors == SslPolicyErrors.None || CertTrust.IsApproved(CertTrust.Ftp, t.Host, t.Port, cert);
            if (!e.Accept) untrusted = new(CertTrust.Ftp, t.Host, t.Port, cert);
        };
        client.Config.ConnectTimeout = 30_000;
        client.Config.DataConnectionType = FtpDataConnectionType.AutoPassive;
        try
        {
            await client.Connect(ct);
            return client;
        }
        catch (Exception ex)
        {
            var reply = $"{client.LastReply.Code} {client.LastReply.Message}".Trim();
            await client.DisposeAsync();
            if (untrusted != null) throw untrusted;
            if (ex is FtpSecurityNotAvailableException)
                throw new Exception(T("The FTP server could not start an encrypted connection, so nothing was sent. It answered: {0}\r\nAsk your hosting company to fix FTP over TLS, use another FTP, or turn on \"Allow FTP without encryption\" for it.", reply));
            throw;
        }
    }
}

/// Connection data for one FTP destination (already decrypted, kept in memory only).
public record FtpTarget(string Host, int Port, string User, string Password, string Root, bool OwnServer, bool AllowPlain)
{
    public bool IsConfigured => !string.IsNullOrEmpty(Host) && !string.IsNullOrEmpty(User) && !string.IsNullOrEmpty(Password);

    /// Identifies the account a file was uploaded to, so it is never deleted from another one.
    public string Key => $"{User}@{Host}:{Port}".ToLowerInvariant();
}
