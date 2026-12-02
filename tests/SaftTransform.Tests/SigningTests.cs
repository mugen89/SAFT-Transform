using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using SaftTransform.Core.Building;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Signing;

namespace SaftTransform.Tests;

public class SigningTests
{
    /// <summary>A throw-away self-signed certificate (not trusted — enough to test the CMS structure).</summary>
    private static X509Certificate2 TestCertificate()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=SAF-T Transform Test Signer, O=Demo, C=BG", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, critical: true));
        using var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
        return new X509Certificate2(cert.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.Exportable);
    }

    private static byte[] DemoXml() => ReportBuilder.Build(DemoData.Monthly()).Xml!;

    [Fact]
    public void Detached_signature_verifies_and_detects_changes()
    {
        using var cert = TestCertificate();
        var xml = DemoXml();

        var signature = CadesSigner.Sign(xml, cert, SignatureFormat.Detached, silent: true);
        var check = CadesSigner.Verify(signature, xml);

        Assert.True(check.IsValid, check.ProblemEn);
        Assert.True(check.HasSigningCertificateV2);
        Assert.Equal(cert.Thumbprint, check.Thumbprint);
        Assert.NotNull(check.SigningTimeUtc);
        Assert.False(check.ChainTrusted);           // self-signed

        var changed = (byte[])xml.Clone();
        changed[^20] ^= 0x01;
        Assert.False(CadesSigner.Verify(signature, changed).IsValid);
    }

    [Fact]
    public void Attached_signature_contains_the_file()
    {
        using var cert = TestCertificate();
        var xml = DemoXml();

        var signature = CadesSigner.Sign(xml, cert, SignatureFormat.Attached, silent: true);

        Assert.True(CadesSigner.Verify(signature, null).IsValid);
        Assert.Equal(xml, CadesSigner.ExtractContent(signature));
    }

    [Fact]
    public void Signature_uses_sha256_and_carries_the_signing_certificate()
    {
        using var cert = TestCertificate();
        var signature = CadesSigner.Sign(DemoXml(), cert, SignatureFormat.Detached, silent: true);

        var cms = new SignedCms(new ContentInfo(DemoXml()), detached: true);
        cms.Decode(signature);
        var signer = cms.SignerInfos[0];
        Assert.Equal("2.16.840.1.101.3.4.2.1", signer.DigestAlgorithm.Value);
        Assert.Contains(cms.Certificates.Cast<X509Certificate2>(), c => c.Thumbprint == cert.Thumbprint);
        Assert.Contains(signer.SignedAttributes.Cast<CryptographicAttributeObject>(), a => a.Oid.Value == "1.2.840.113549.1.9.16.2.47");
    }

    [Fact]
    public void Sign_file_writes_p7s_next_to_the_xml()
    {
        using var cert = TestCertificate();
        var folder = TestSupport.TempFolder();
        try
        {
            var xmlPath = Path.Combine(folder, "999000009_11_2026.xml");
            File.WriteAllBytes(xmlPath, DemoXml());

            var sigPath = CadesSigner.SignFile(xmlPath, cert, SignatureFormat.Detached, silent: true);

            Assert.Equal(xmlPath + ".p7s", sigPath);
            Assert.True(CadesSigner.VerifyFile(sigPath).IsValid);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
