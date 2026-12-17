using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Fiscalapi.Credentials.Core;

namespace Fiscalapi.XmlDownloader.Tests;

/// <summary>
/// Self-signed certificate and encrypted key with the RFC in x500UniqueIdentifier, like a FIEL. Each
/// <see cref="Create"/> yields a new certificate (new serial number), so tests never share cached tokens.
/// </summary>
internal sealed record TestFiel(string Base64Cer, string Base64Key)
{
    private const string Password = "fake-sat-password";

    public static TestFiel Create(string rfc)
    {
        using var rsa = RSA.Create(2048);

        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName("PRUEBA XML DOWNLOADER");
        subject.Add("2.5.4.45", rfc);

        var request = new CertificateRequest(subject.Build(), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

        var encryptedKey = rsa.ExportEncryptedPkcs8PrivateKey(Password,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 10_000));

        return new TestFiel(Convert.ToBase64String(certificate.RawData), Convert.ToBase64String(encryptedKey));
    }

    // A new instance per job, as fapi-back builds one from the stored FIEL every time.
    public ICredential ToCredential() =>
        new Credential(new Certificate(Base64Cer), new PrivateKey(Base64Key, Password));
}
