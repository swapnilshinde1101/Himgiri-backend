using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Himgiri.API.Extensions;
using Microsoft.Extensions.Configuration;

namespace Himgiri.Tests.Unit;

public class DataProtectionExtensionsTests
{
    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static string CreateSelfSignedPfxBase64(string password)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=HimgiriDataProtectionTest", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(30));
        return Convert.ToBase64String(cert.Export(X509ContentType.Pfx, password));
    }

    [Fact]
    public void LoadEncryptionCertificate_NoConfigAndNotRequired_ReturnsNull()
    {
        var config = BuildConfig(new());
        Assert.Null(DataProtectionExtensions.LoadEncryptionCertificate(config));
    }

    [Fact]
    public void LoadEncryptionCertificate_RequireCertificateTrueAndMissing_Throws()
    {
        var config = BuildConfig(new() { ["DataProtection:RequireCertificate"] = "true" });
        Assert.Throws<InvalidOperationException>(() => DataProtectionExtensions.LoadEncryptionCertificate(config));
    }

    [Fact]
    public void LoadEncryptionCertificate_MissingFilePath_ThrowsFileNotFoundException()
    {
        var config = BuildConfig(new() { ["DataProtection:CertificatePath"] = "Z:/nonexistent/dp-cert.pfx" });
        Assert.Throws<FileNotFoundException>(() => DataProtectionExtensions.LoadEncryptionCertificate(config));
    }

    [Fact]
    public void LoadEncryptionCertificate_ValidBase64Pfx_LoadsWithPrivateKey()
    {
        const string password = "test-pfx-password";
        var pfxBase64 = CreateSelfSignedPfxBase64(password);

        var config = BuildConfig(new()
        {
            ["DataProtection:CertificateBase64"] = pfxBase64,
            ["DataProtection:CertificatePassword"] = password,
            ["DataProtection:RequireCertificate"] = "true"
        });

        using var loaded = DataProtectionExtensions.LoadEncryptionCertificate(config);
        Assert.NotNull(loaded);
        Assert.True(loaded!.HasPrivateKey);
        Assert.Equal("CN=HimgiriDataProtectionTest", loaded.Subject);
    }
}
