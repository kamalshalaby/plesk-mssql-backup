using PleskBackup.Core;

namespace PleskBackup.UI;

// E-mail alerts page
public partial class MainForm
{
    static (string key, string text)[] SummaryModes => new[]
        { (Alerts.Off, T("No summary")), (Alerts.Daily, T("Every day")), (Alerts.Weekly, T("Every week")) };

    CheckBox _mailEnabled;
    TextBox _mailHost, _mailUser, _mailPass, _mailTo;
    NumericUpDown _mailPort;
    ComboBox _mailSummary;

    Control BuildEmailPage()
    {
        var alerts = new FormPanel();
        _mailEnabled = AddCheck(alerts, T("Send an e-mail when a scheduled backup failed after all attempts"), false);
        _mailTo = AddText(alerts, T("Recipients"), ltr: true);
        AddHint(alerts, T("More than one address: separate them with commas"));
        _mailSummary = AddCombo(alerts, T("Summary of all databases (after 9 AM)"));
        _mailSummary.Items.AddRange(SummaryModes.Select(m => (object)m.text).ToArray());
        AddHint(alerts, T("If the summary stops coming, the program itself is not running."));

        var account = new FormPanel();
        _mailUser = AddText(account, T("Sender address"), ltr: true);
        _mailPass = AddText(account, "App Password", ltr: true);
        _mailPass.UseSystemPasswordChar = true;
        AddHint(account, T("Gmail needs an App Password (not your account password) from {0}. Leave empty to keep the saved one.", "myaccount.google.com/apppasswords"));
        _mailHost = AddText(account, T("SMTP host"), ltr: true);
        _mailPort = AddNumber(account, T("Port"), 1, 65535);
        AddHint(account, T("587 (STARTTLS). Port 465 is not supported. Everything is saved encrypted on this PC."));

        var bar = MakeToolbar(
            Theme.Button(T("Save"), Icons.Save, (_, _) => { if (SaveEmail()) Msg(T("Saved")); }, ButtonKind.Primary),
            Theme.Button(T("Send a test e-mail"), Icons.Send, async (s, _) => await TestEmail((Button)s)));
        return MakePage(T("E-mail"), T("Get a message when a backup fails"), bar,
            MakeColumns(new Card(T("What to send"), alerts), new Card(T("Mail account"), account)));
    }

    void LoadEmail()
    {
        _mailEnabled.Checked = Mailer.Enabled;
        _mailHost.Text = Mailer.Host;
        _mailPort.Value = Math.Clamp(Mailer.Port, 1, 65535);
        _mailUser.Text = Mailer.User;
        _mailTo.Text = Mailer.Recipients;
        _mailPass.Text = "";
        _mailPass.PlaceholderText = Mailer.HasPassword ? SavedPassword : "";
        _mailSummary.SelectedIndex = Math.Max(0, Array.FindIndex(SummaryModes, m => m.key == Alerts.SummaryMode));
    }

    bool SaveEmail()
    {
        try { Mailer.ParseRecipients(_mailTo.Text); }
        catch (FormatException ex) { Warn(ex.Message); return false; }
        if (_mailPort.Value == 465) { Warn(T("Port 465 is not supported. Use 587.")); return false; }
        if (_mailEnabled.Checked)
        {
            if (Blank(_mailUser, _mailTo, _mailHost)) return false;
            if (!System.Net.Mail.MailAddress.TryCreate(_mailUser.Text.Trim(), out _)) { Warn(T("The sender address is not valid")); return false; }
            if (!Mailer.HasPassword && string.IsNullOrWhiteSpace(_mailPass.Text)) { Warn(T("Enter the App Password")); return false; }
        }

        Mailer.Host = _mailHost.Text;
        Mailer.Port = (int)_mailPort.Value;
        Mailer.User = _mailUser.Text;
        Mailer.Recipients = _mailTo.Text;
        if (!string.IsNullOrWhiteSpace(_mailPass.Text)) Mailer.SetPassword(_mailPass.Text, Mailer.Host);
        Mailer.Enabled = _mailEnabled.Checked;
        Alerts.SummaryMode = SummaryModes[Math.Max(0, _mailSummary.SelectedIndex)].key;
        LoadEmail();
        return true;
    }

    async Task TestEmail(Button btn)
    {
        if (!SaveEmail()) return;
        if (!Mailer.IsConfigured) { Warn(T("Fill in the sender, App Password and recipients")); return; }
        using var busy = Busy(btn, T("Sending the e-mail..."));
        try
        {
            await Task.Run(() => Mailer.SendAsync(T("✔ Test e-mail from Plesk Backup"), $"<p>{T("E-mail works. You will get a message here when a scheduled backup fails.")}</p>", CancellationToken.None));
            Msg(T("Sent ✔ Check your inbox (and the spam folder).") + (Mailer.Enabled ? "" : "\r\n" + T("Note: sending an e-mail on failure is still off.")));
        }
        catch (Exception ex) { Warn(T("Could not send the e-mail: {0}", ex.InnerException?.Message ?? ex.Message)); }
    }
}
