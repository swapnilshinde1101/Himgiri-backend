using Himgiri.Core.Enums;

namespace Himgiri.Core.Interfaces.Services;

public record ResolvedTenantInfo(
    Guid Id,
    string Name,
    string Slug,
    OrganizationStatus Status,
    bool IsActive,
    string? CustomDomain,
    bool IsCustomDomainVerified
);

public interface ITenantResolverService
{
    Task<ResolvedTenantInfo?> ResolveByIdAsync(Guid organizationId, CancellationToken ct = default);
    Task<ResolvedTenantInfo?> ResolveBySlugAsync(string slug, CancellationToken ct = default);
    Task<ResolvedTenantInfo?> ResolveByHostAsync(string host, CancellationToken ct = default);
    Task<bool> IsVerifiedCustomDomainAsync(string host, CancellationToken ct = default);
    void Invalidate(Guid organizationId, string? slug = null, string? customDomain = null);
}
