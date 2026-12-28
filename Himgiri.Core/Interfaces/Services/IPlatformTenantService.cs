using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IPlatformTenantService
{
    Task<JsonModel<PlatformDashboardDto>> GetDashboardAsync(CancellationToken ct = default);
    Task<JsonModel<List<PlatformTenantSummaryDto>>> GetAllTenantsAsync(CancellationToken ct = default);
    Task<JsonModel<PlatformTenantDetailDto>> GetTenantByIdAsync(Guid id, CancellationToken ct = default);
    Task<JsonModel<List<TenantSubscriptionAuditLogDto>>> GetTenantAuditLogsAsync(Guid id, CancellationToken ct = default);
    Task<JsonModel<bool>> UpdateTenantAsync(Guid id, UpdateTenantRequest request, CancellationToken ct = default, Guid? actorUserId = null, string? actorEmail = null);
    Task<JsonModel<bool>> UpdateTenantStatusAsync(Guid id, UpdateTenantStatusRequest request, CancellationToken ct = default, Guid? actorUserId = null, string? actorEmail = null);
    Task<JsonModel<bool>> VerifyTenantDomainAsync(Guid id, VerifyTenantDomainRequest request, CancellationToken ct = default, Guid? actorUserId = null, string? actorEmail = null);
    Task<JsonModel<LoginResponse>> ImpersonateTenantAsync(Guid userId, Guid tenantId, CancellationToken ct = default, string? actorEmail = null);
    Task<JsonModel<LoginResponse>> ExitImpersonationAsync(Guid userId, Guid? previousOrganizationId = null, CancellationToken ct = default, string? actorEmail = null);
    Task<JsonModel<PublicTenantResolveDto>> ResolvePublicTenantAsync(string? host, string? slug, string requestHost, CancellationToken ct = default);
}
