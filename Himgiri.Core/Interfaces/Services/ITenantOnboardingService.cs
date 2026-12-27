using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface ITenantOnboardingService
{
    Task<JsonModel<PlatformTenantDetailDto>> CreateTenantAsync(
        CreateTenantRequest request,
        CancellationToken ct = default,
        Guid? actorUserId = null,
        string? actorEmail = null);
}
