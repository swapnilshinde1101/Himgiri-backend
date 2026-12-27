using System.Security.Cryptography.X509Certificates;
using Himgiri.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace Himgiri.API.Extensions;

public static class DataProtectionExtensions
{
    public const string ApplicationName = "HimgiriGoods";

    /// <summary>
    /// Configures ASP.NET Core Data Protection keys persisted in Postgres.
    /// When DataProtection:CertificateBase64 or DataProtection:CertificatePath is provided,
    /// keys stored in Postgres are encrypted at rest with that X.509 certificate.
    /// Set DataProtection:RequireCertificate=true in production to fail fast if missing.
    /// </summary>
    public static IServiceCollection AddTenantDataProtection(
        this IServiceCollection services,
        IConfiguration config,
        IHostEnvironment env)
    {
        var dpBuilder = services.AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToDbContext<HimgiriDbContext>();

        var cert = LoadEncryptionCertificate(config);
        if (cert is not null)
        {
            dpBuilder.ProtectKeysWithCertificate(cert);
            Log.Information(
                "DataProtection key encryption enabled with X.509 certificate (Thumbprint={Thumbprint}, ExpiresUtc={ExpiresUtc}).",
                cert.Thumbprint,
                cert.NotAfter.ToUniversalTime());
        }
        else if (!env.IsDevelopment())
        {
            Log.Warning(
                "DataProtection keys are being persisted UNENCRYPTED in Postgres. " +
                "Configure DataProtection:CertificateBase64 or DataProtection:CertificatePath before production cutover.");
        }

        return services;
    }

    public static X509Certificate2? LoadEncryptionCertificate(IConfiguration config)
    {
        var certBase64 = config["DataProtection:CertificateBase64"]?.Trim();
        var certPath = config["DataProtection:CertificatePath"]?.Trim();
        var certPassword = config["DataProtection:CertificatePassword"];
        var requireCert = config.GetValue<bool>("DataProtection:RequireCertificate");

        if (!string.IsNullOrWhiteSpace(certBase64))
        {
            var rawBytes = Convert.FromBase64String(certBase64);
            return new X509Certificate2(rawBytes, certPassword, X509KeyStorageFlags.EphemeralKeySet);
        }

        if (!string.IsNullOrWhiteSpace(certPath))
        {
            if (!File.Exists(certPath))
            {
                throw new FileNotFoundException(
                    "DataProtection encryption certificate file was not found at the configured DataProtection:CertificatePath.");
            }

            return new X509Certificate2(certPath, certPassword, X509KeyStorageFlags.EphemeralKeySet);
        }

        if (requireCert)
        {
            throw new InvalidOperationException(
                "DataProtection:RequireCertificate is true, but neither DataProtection:CertificateBase64 nor DataProtection:CertificatePath is configured.");
        }

        return null;
    }
}
