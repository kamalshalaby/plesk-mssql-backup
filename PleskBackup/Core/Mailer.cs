using System.Net;
using System.Net.Mail;
using PleskBackup.Data;

namespace PleskBackup.Core;

/// SMTP e-mail. Account, password and recipients are stored encrypted with DPAPI.
public static class Mailer
{
    static string Secret(string key) => Crypto.Unprotect(Repo.GetSetting(key, ""));
    static void SetSecret(string key, string v) => Repo.SetSetting(key, Crypto.Protect(v?.Trim() ?? ""));

    public static bool Enabled
    {
        get => Repo.GetSetting("SmtpEnabled", "0") == "1";
        set => Repo.SetSetting("SmtpEnabled", value ? "1" : "0");
    }

    public static string Host
    {
        get { var h = Secret("SmtpHostEnc"); return h == "" ? "smtp.gmail.com" : h; }
        set => SetSecret("SmtpHostEnc", value);
    }

    public static int Port
    {
        get => int.TryParse(Repo.GetSetting("SmtpPort", "587"), out var p) ? p : 587;
        set => Repo.SetSetting("SmtpPort", value.ToString());
    }

    public static string User { get => Secret("SmtpUserEnc"); set => SetSecret("SmtpUserEnc", value); }
    public static string Recipients { get => Secret("SmtpToEnc"); set => SetSecret("SmtpToEnc", value); }

    /// Write-only from the UI. Google shows app passwords with spaces that are not part of them.
    public static void SetPassword(string plain, string host) =>
        SetSecret("SmtpPassEnc", host.EndsWith("gmail.com", StringComparison.OrdinalIgnoreCase) ? plain.Replace(" ", "") : plain);
    public static bool HasPassword => Repo.GetSetting("SmtpPassEnc", "") != "";

    public static bool IsConfigured => User != "" && HasPassword && ParseRecipients(Recipients).Count > 0;

    public static List<MailAddress> ParseRecipients(string text) =>
        (text ?? "").Split(new[] { ',', ';', '،', '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(a => MailAddress.TryCreate(a, out var m) ? m : throw new FormatException(T("\"{0}\" is not a valid e-mail address", a))).ToList();

    public static async Task SendAsync(string subject, string body, CancellationToken ct)
    {
        if (!IsConfigured) throw new Exception(T("The e-mail settings are incomplete"));
        using var msg = new MailMessage
        {
            From = new MailAddress(User, "Plesk Backup"),
            Subject = subject,
            SubjectEncoding = System.Text.Encoding.UTF8,
            Body = $"<div dir=\"{(IsArabic ? "rtl" : "ltr")}\" style=\"font-family:Segoe UI,Tahoma,sans-serif;font-size:14px\">{body}</div>",
            BodyEncoding = System.Text.Encoding.UTF8,
            IsBodyHtml = true
        };
        foreach (var to in ParseRecipients(Recipients)) msg.To.Add(to);

        // STARTTLS is required, so the password never goes out in plain text
        using var smtp = new SmtpClient(Host, Port) { EnableSsl = true, Credentials = new NetworkCredential(User, Secret("SmtpPassEnc")) };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(1));
        try { await smtp.SendMailAsync(msg, cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(T("The mail server did not answer within a minute")); }
    }
}
