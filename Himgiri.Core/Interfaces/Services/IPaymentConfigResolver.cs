using Himgiri.Core.Enums;

namespace Himgiri.Core.Interfaces.Services;

public record ResolvedPaymentConfig(
    Guid OrganizationId,
    PaymentMode Mode,
    string Provider,
    string BaseUrl,
    string ApiKey,
    string WebhookSecret,
    string? SubMerchantId,
    bool IsEnabled,
    bool IsLiveMode
);

/// <summary>
/// Resolves effective payment gateway credentials for a tenant without coupling
/// checkout or webhook services to either BYO-gateway or platform-central settlement.
/// </summary>
public interface IPaymentConfigResolver
{
    Task<ResolvedPaymentConfig?> ResolveAsync(Guid organizationId, CancellationToken ct = default);
}
