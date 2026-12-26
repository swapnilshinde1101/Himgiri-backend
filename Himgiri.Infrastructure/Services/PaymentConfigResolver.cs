using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Security;
using Himgiri.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Resolves effective payment gateway credentials for an organization, supporting both
/// TenantOwnGateway (decrypted per-tenant keys) and PlatformManaged (platform config fallback).
/// Uses IgnoreQueryFilters() with an explicit OrganizationId predicate so webhook processing
/// can resolve credentials cleanly before or during scope activation.
/// </summary>
public sealed class PaymentConfigResolver : IPaymentConfigResolver
{
    private readonly HimgiriDbContext _db;
    private readonly IConfiguration _config;
    private readonly IDataProtector _apiKeyProtector;
    private readonly IDataProtector _webhookSecretProtector;
    private readonly ILogger<PaymentConfigResolver> _logger;

    public PaymentConfigResolver(
        HimgiriDbContext db,
        IConfiguration config,
        IDataProtectionProvider dataProtectionProvider,
        ILogger<PaymentConfigResolver> logger)
    {
        _db = db;
        _config = config;
        _apiKeyProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.PaymentApiKey);
        _webhookSecretProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.PaymentWebhookSecret);
        _logger = logger;
    }

    public async Task<ResolvedPaymentConfig?> ResolveAsync(Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            return null;

        var record = await _db.OrganizationPaymentConfigs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.OrganizationId == organizationId && !c.IsDeleted, ct);

        var platformBaseUrl = _config["Jodo:BaseUrl"] ?? string.Empty;
        var platformApiKey = _config["Jodo:ApiKey"] ?? string.Empty;
        var platformWebhookSecret = _config["Jodo:WebhookSecret"] ?? string.Empty;

        if (record == null || record.PaymentMode == PaymentMode.PlatformManaged)
        {
            return new ResolvedPaymentConfig(
                OrganizationId: organizationId,
                Mode: PaymentMode.PlatformManaged,
                Provider: record?.Provider ?? "Jodo",
                BaseUrl: !string.IsNullOrWhiteSpace(record?.BaseUrl) ? record.BaseUrl : platformBaseUrl,
                ApiKey: platformApiKey,
                WebhookSecret: platformWebhookSecret,
                SubMerchantId: record?.SubMerchantId,
                IsEnabled: record?.IsEnabled ?? !string.IsNullOrWhiteSpace(platformApiKey),
                IsLiveMode: record?.IsLiveMode ?? false
            );
        }

        // TenantOwnGateway: never silently fall back to platform credentials — fail closed if missing/corrupt.
        return new ResolvedPaymentConfig(
            OrganizationId: organizationId,
            Mode: PaymentMode.TenantOwnGateway,
            Provider: record.Provider,
            BaseUrl: !string.IsNullOrWhiteSpace(record.BaseUrl) ? record.BaseUrl : platformBaseUrl,
            ApiKey: UnprotectOrEmpty(_apiKeyProtector, record.ApiKeyEncrypted, organizationId, "ApiKey"),
            WebhookSecret: UnprotectOrEmpty(_webhookSecretProtector, record.WebhookSecretEncrypted, organizationId, "WebhookSecret"),
            SubMerchantId: record.SubMerchantId,
            IsEnabled: record.IsEnabled,
            IsLiveMode: record.IsLiveMode
        );
    }

    private string UnprotectOrEmpty(IDataProtector protector, string? encryptedValue, Guid orgId, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(encryptedValue))
            return string.Empty;

        try
        {
            return protector.Unprotect(encryptedValue);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to decrypt payment {Field} for org {OrgId}. Treating as unconfigured.", fieldName, orgId);
            return string.Empty;
        }
    }
}
