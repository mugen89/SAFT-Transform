using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace SaftTransform.Core.Signing;

public enum SignatureFormat
{
    /// <summary>Detached CAdES-BES (.p7s next to the unchanged XML) — the default.</summary>
    Detached,
    /// <summary>Attached CAdES-BES (.p7m containing the XML).</summary>
    Attached,
}

public sealed record SignatureCheck(
    bool IsValid, string? Signer, string? Issuer, string? Thumbprint, DateTime? SigningTimeUtc, DateTime? CertificateNotAfter,
    bool? ChainTrusted, bool HasSigningCertificateV2, string? ProblemBg, string? ProblemEn);

/// <summary>
/// CAdES-BES signatures (CMS/PKCS #7, SHA-256, signing time and ESS signing-certificate-v2) for the
/// generated SAF-T file, with a qualified certificate (КЕП) from the Windows store — smart card or
/// token, the PIN is asked by the card's driver — or from a .pfx/.p12 file.
/// </summary>
public static class CadesSigner
{
    private const string Sha256Oid = "2.16.840.1.101.3.4.2.1";
    private const string SigningCertificateV2Oid = "1.2.840.113549.1.9.16.2.47";

    /// <param name="silent">false lets the token driver show its PIN dialog.</param>
    public static byte[] Sign(byte[] content, X509Certificate2 certificate, SignatureFormat format = SignatureFormat.Detached, bool silent = false)
    {
        if (!certificate.HasPrivateKey)
            throw new CryptographicException("The certificate has no private key. Choose a signing certificate (КЕП) installed with its key.");
        var cms = new SignedCms(new ContentInfo(content), detached: format == SignatureFormat.Detached);
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, certificate)
        {
            DigestAlgorithm = new Oid(Sha256Oid),
            IncludeOption = X509IncludeOption.WholeChain,
        };
        signer.SignedAttributes.Add(new Pkcs9SigningTime(DateTime.UtcNow));
        signer.SignedAttributes.Add(new AsnEncodedData(new Oid(SigningCertificateV2Oid), SigningCertificateV2(certificate)));
        try
        {
            cms.ComputeSignature(signer, silent);
        }
        catch (CryptographicException) when (signer.IncludeOption == X509IncludeOption.WholeChain)
        {
            // The chain could not be built (missing intermediate certificates): include the signer certificate only.
            signer.IncludeOption = X509IncludeOption.EndCertOnly;
            cms.ComputeSignature(signer, silent);
        }
        return cms.Encode();
    }

    /// <summary>Signs a file and writes "file.xml.p7s" (detached) or "file.xml.p7m" (attached). Returns the signature path.</summary>
    public static string SignFile(string path, X509Certificate2 certificate, SignatureFormat format = SignatureFormat.Detached, bool silent = false)
    {
        var signature = Sign(File.ReadAllBytes(path), certificate, format, silent);
        var output = path + (format == SignatureFormat.Detached ? ".p7s" : ".p7m");
        File.WriteAllBytes(output, signature);
        return output;
    }

    /// <summary>ESS SigningCertificateV2 (RFC 5035) with the SHA-256 hash and issuer/serial of the signing certificate.</summary>
    internal static byte[] SigningCertificateV2(X509Certificate2 certificate)
    {
        var w = new AsnWriter(AsnEncodingRules.DER);
        using (w.PushSequence())                 // SigningCertificateV2
        using (w.PushSequence())                 // certs SEQUENCE OF ESSCertIDv2
        using (w.PushSequence())                 // ESSCertIDv2 (hashAlgorithm omitted = SHA-256 default)
        {
            w.WriteOctetString(SHA256.HashData(certificate.RawData));
            using (w.PushSequence())             // IssuerSerial
            {
                using (w.PushSequence())         // GeneralNames
                using (w.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 4, isConstructed: true))) // directoryName [4] EXPLICIT Name
                    w.WriteEncodedValue(certificate.IssuerName.RawData);
                var serial = certificate.SerialNumberBytes.Span;
                try { w.WriteInteger(serial); }
                catch (ArgumentException) { w.WriteIntegerUnsigned(serial); }
            }
        }
        return w.Encode();
    }

    /// <summary>Checks a signature. <paramref name="content"/> is the signed file for a detached signature, null for an attached one.</summary>
    public static SignatureCheck Verify(byte[] signature, byte[]? content, bool checkChain = true)
    {
        var cms = content is null ? new SignedCms() : new SignedCms(new ContentInfo(content), detached: true);
        try
        {
            cms.Decode(signature);
        }
        catch (CryptographicException ex)
        {
            return new SignatureCheck(false, null, null, null, null, null, null, false,
                "Файлът не е валиден подпис (CMS/PKCS #7): " + ex.Message, "The file is not a valid CMS/PKCS #7 signature: " + ex.Message);
        }
        if (cms.SignerInfos.Count == 0)
            return new SignatureCheck(false, null, null, null, null, null, null, false, "Подписът не съдържа подписващ.", "The signature has no signer.");

        var si = cms.SignerInfos[0];
        var cert = si.Certificate;
        DateTime? time = null;
        var hasV2 = false;
        foreach (var attr in si.SignedAttributes)
        {
            if (attr.Oid.Value == "1.2.840.113549.1.9.5" && attr.Values.Count > 0)
                time = new Pkcs9SigningTime(attr.Values[0].RawData).SigningTime.ToUniversalTime();
            if (attr.Oid.Value == SigningCertificateV2Oid) hasV2 = true;
        }

        string? problemBg = null, problemEn = null;
        var valid = true;
        try
        {
            si.CheckSignature(verifySignatureOnly: true);
        }
        catch (CryptographicException ex)
        {
            valid = false;
            problemBg = "Подписът е невалиден — файлът е променян след подписването или подписът не е за този файл. " + ex.Message;
            problemEn = "The signature is invalid — the file was changed after signing or the signature belongs to another file. " + ex.Message;
        }

        bool? trusted = null;
        if (valid && checkChain && cert is not null)
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.ExtraStore.AddRange(cms.Certificates);
            if (time is { } t) chain.ChainPolicy.VerificationTime = t.ToLocalTime();
            trusted = chain.Build(cert);
            if (trusted == false)
            {
                var status = string.Join("; ", chain.ChainStatus.Select(s => s.StatusInformation.Trim()).Where(s => s.Length > 0).Distinct());
                problemBg = "Подписът е математически валиден, но веригата на удостоверението не е доверена на този компютър: " + status;
                problemEn = "The signature is mathematically valid, but the certificate chain is not trusted on this computer: " + status;
            }
        }

        return new SignatureCheck(valid, cert?.GetNameInfo(X509NameType.SimpleName, false), cert?.GetNameInfo(X509NameType.SimpleName, true),
            cert?.Thumbprint, time, cert?.NotAfter, trusted, hasV2, problemBg, problemEn);
    }

    /// <summary>Verifies "file.xml.p7s" (with file.xml) or "file.xml.p7m".</summary>
    public static SignatureCheck VerifyFile(string signaturePath, string? contentPath = null)
    {
        var signature = File.ReadAllBytes(signaturePath);
        if (contentPath is null && signaturePath.EndsWith(".p7s", StringComparison.OrdinalIgnoreCase))
            contentPath = signaturePath[..^4];
        return Verify(signature, contentPath is null ? null : File.ReadAllBytes(contentPath));
    }

    /// <summary>The XML contained in an attached (.p7m) signature.</summary>
    public static byte[] ExtractContent(byte[] attachedSignature)
    {
        var cms = new SignedCms();
        cms.Decode(attachedSignature);
        return cms.ContentInfo.Content;
    }
}
