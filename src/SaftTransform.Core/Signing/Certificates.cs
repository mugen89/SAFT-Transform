using System.Security.Cryptography.X509Certificates;

namespace SaftTransform.Core.Signing;

/// <summary>A certificate that can be offered for signing.</summary>
public sealed record SigningCertificate(
    string Thumbprint, string Subject, string Name, string Issuer, DateTime NotBefore, DateTime NotAfter, bool IsValidNow, bool IsQualified)
{
    public string Display => $"{Name} — {Issuer} (до {NotAfter:dd.MM.yyyy})";
}

/// <summary>Finds signing certificates (КЕП) in the Windows store or loads them from a .pfx/.p12 file.</summary>
public static class Certificates
{
    /// <summary>
    /// Certificates with a private key in CurrentUser\My that allow digital signatures. Smart cards and
    /// tokens appear here once their driver (e.g. B-Trust, InfoNotary, Evrotrust, StampIT) is installed and the card is inserted.
    /// </summary>
    public static IReadOnlyList<SigningCertificate> List(bool includeExpired = false)
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var now = DateTime.Now;
        var result = new List<SigningCertificate>();
        foreach (var c in store.Certificates)
        {
            using (c)
            {
                if (!c.HasPrivateKey || !CanSign(c)) continue;
                var valid = c.NotBefore <= now && c.NotAfter >= now;
                if (!valid && !includeExpired) continue;
                result.Add(new SigningCertificate(c.Thumbprint, c.Subject, c.GetNameInfo(X509NameType.SimpleName, false),
                    c.GetNameInfo(X509NameType.SimpleName, true), c.NotBefore, c.NotAfter, valid, IsQualified(c)));
            }
        }
        return result.OrderByDescending(r => r.IsQualified).ThenByDescending(r => r.IsValidNow).ThenBy(r => r.Name).ToList();
    }

    /// <summary>Opens a certificate from CurrentUser\My by thumbprint (with its private key).</summary>
    public static X509Certificate2 Open(string thumbprint)
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint.Replace(" ", ""), validOnly: false);
        if (found.Count == 0) throw new InvalidOperationException($"Certificate {thumbprint} was not found in the personal store.");
        return found[0];
    }

    /// <summary>Loads a .pfx/.p12 file (software certificate) with its private key.</summary>
    public static X509Certificate2 LoadPfx(string path, string? password) =>
        new(path, password, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);

    private static bool CanSign(X509Certificate2 c)
    {
        var ku = c.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        return ku is null || ku.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature) || ku.KeyUsages.HasFlag(X509KeyUsageFlags.NonRepudiation);
    }

    /// <summary>Qualified certificates carry the QCStatements extension (1.3.6.1.5.5.7.1.3) and usually non-repudiation.</summary>
    public static bool IsQualified(X509Certificate2 c) =>
        c.Extensions.Cast<X509Extension>().Any(e => e.Oid?.Value == "1.3.6.1.5.5.7.1.3")
        || c.Extensions.OfType<X509KeyUsageExtension>().Any(k => k.KeyUsages.HasFlag(X509KeyUsageFlags.NonRepudiation));
}
