using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IPlatformOperationsService
{
    Task<JsonModel<PlatformTenantIntegrationHealthDto>> GetTenantHealthAsync(Guid organizationId, CancellationToken ct = default);
    Task<JsonModel<List<PlatformTenantStaffDto>>> GetTenantStaffAsync(Guid organizationId, CancellationToken ct = default);
    Task<JsonModel<bool>> UnlockTenantStaffAsync(Guid organizationId, Guid userId, Guid? actorUserId, string? actorEmail, CancellationToken ct = default);
    Task<JsonModel<bool>> ResetTenantStaffPasswordAsync(Guid organizationId, Guid userId, PlatformResetPasswordRequest request, Guid? actorUserId, string? actorEmail, CancellationToken ct = default);
    Task<JsonModel<PagedPlatformResult<PlatformApiErrorLogDto>>> GetErrorLogsAsync(Guid? organizationId, int? statusCode, string? search, int page, int pageSize, CancellationToken ct = default);
    Task<JsonModel<PagedPlatformResult<PlatformAuditLogItemDto>>> GetGlobalAuditLogsAsync(Guid? organizationId, string? action, string? search, int page, int pageSize, CancellationToken ct = default);
    Task<JsonModel<List<PlatformOperatorDto>>> GetPlatformOperatorsAsync(CancellationToken ct = default);
    Task<JsonModel<PlatformOperatorDto>> CreatePlatformOperatorAsync(CreatePlatformOperatorRequest request, Guid? actorUserId, string? actorEmail, CancellationToken ct = default);
    Task<JsonModel<bool>> UpdatePlatformOperatorStatusAsync(Guid operatorId, UpdatePlatformOperatorStatusRequest request, Guid currentActorId, string? actorEmail, CancellationToken ct = default);
}
