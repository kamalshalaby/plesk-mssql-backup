using System.Security.Cryptography;
using System.Text;

namespace PleskBackup.Core;

/// Windows DPAPI: encrypted values can only be decrypted by the same Windows user on the same machine.
public static class Crypto
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PleskBackup.v1");

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(data);
    }

    public static string Unprotect(string enc)
    {
        if (string.IsNullOrEmpty(enc)) return "";
        var data = ProtectedData.Unprotect(Convert.FromBase64String(enc), Entropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(data);
    }
}
