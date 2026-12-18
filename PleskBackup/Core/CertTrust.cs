using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PleskBackup.Data;

namespace PleskBackup.Core;

/// Certificates that are not valid by themselves (self-signed, other name, expired) are accepted only after the
/// user approved that exact key for that exact address. Valid certificates never need an approval.
public static class CertTrust
{
    public const string Plesk = "plesk", Ftp = "ftp";

    // the address is hashed because FTP hosts are never stored in plain text
    static string SettingKey(string kind, string host, int port) =>
        "Trust:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{host}:{port}".ToLowerInvariant())));

    /// Base64 SHA-256 of the approved public key, or "" when nothing was approved.
    public static string ApprovedKey(string kind, string host, int port) => Repo.GetSetting(SettingKey(kind, host, port), "");

    public static bool IsApproved(string kind, string host, int port, X509Certificate2 cert) =>
        ApprovedKey(kind, host, port) == KeyHash(cert);

    public static void Approve(UntrustedCertificateException e) =>
        Repo.SetSetting(SettingKey(e.Kind, e.Host, e.Port), KeyHash(e.Certificate));

    static string KeyHash(X509Certificate2 cert) =>
        Convert.ToBase64String(SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo()));

    /// The normal checks: trusted issuer, dates and host name.
    public static bool IsValid(X509Certificate2 cert, IEnumerable<X509Certificate2> intermediates, string host)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1")); // server authentication
        foreach (var i in intermediates) chain.ChainPolicy.ExtraStore.Add(i);
        return chain.Build(cert) && cert.MatchesHostname(host);
    }

    /// Reads the certificate of an address without sending anything. Returns null when it is valid.
    public static async Task<UntrustedCertificateException> ProbeAsync(string kind, Uri url)
    {
        X509Certificate2 cert = null;
        var errors = SslPolicyErrors.None;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(url.IdnHost, url.Port, cts.Token);
        await using var ssl = new SslStream(tcp.GetStream());
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = url.IdnHost,
            RemoteCertificateValidationCallback = (_, c, _, e) =>
            {
                cert = c == null ? null : new X509Certificate2(c);
                errors = e;
                return true; // only looking; the connection is closed right away
            }
        }, cts.Token);
        return cert == null || errors == SslPolicyErrors.None ? null : new(kind, url.IdnHost, url.Port, cert);
    }
}

/// The server's certificate is neither valid nor approved by the user.
public class UntrustedCertificateException : Exception
{
    public string Kind { get; }
    public string Host { get; }
    public int Port { get; }
    public X509Certificate2 Certificate { get; }

    /// Another certificate was approved for this address before.
    public bool Changed { get; }

    public UntrustedCertificateException(string kind, string host, int port, X509Certificate2 cert)
        : this(kind, host, port, cert, CertTrust.ApprovedKey(kind, host, port) != "") { }

    UntrustedCertificateException(string kind, string host, int port, X509Certificate2 cert, bool changed)
        : base(changed
            ? T("The certificate of {0} is not the one you approved. Nothing was sent. Press the Test button in the program to review it.", host)
            : T("The certificate of {0} is not trusted. Nothing was sent. Press the Test button in the program to review it.", host))
    {
        Kind = kind; Host = host; Port = port; Certificate = cert; Changed = changed;
    }

    public string Reason
    {
        get
        {
            var why = new List<string>();
            if (Certificate.Subject == Certificate.Issuer) why.Add(T("self-signed"));
            if (!Certificate.MatchesHostname(Host)) why.Add(T("made for another name"));
            if (DateTime.Now > Certificate.NotAfter || DateTime.Now < Certificate.NotBefore) why.Add(T("expired or not valid yet"));
            return why.Count > 0 ? string.Join(Comma, why) : T("issued by an unknown authority");
        }
    }

    /// SHA-256 fingerprint as browsers show it, on two lines.
    public string Fingerprint
    {
        get
        {
            var pairs = Certificate.GetCertHash(HashAlgorithmName.SHA256).Select(b => b.ToString("X2")).ToArray();
            return string.Join(":", pairs.Take(16)) + "\r\n" + string.Join(":", pairs.Skip(16));
        }
    }
}
