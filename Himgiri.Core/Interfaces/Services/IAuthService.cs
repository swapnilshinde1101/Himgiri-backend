using Himgiri.Core.DTOs;

namespace Himgiri.Core.Interfaces.Services;

public interface IAuthService
{
    Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken ct = default);
    string GenerateToken(Core.Entities.AdminUser user);
    string GenerateToken(Core.Entities.AdminUser user, Guid organizationId, Core.Enums.AdminRole role, IReadOnlyList<string> permissions, Guid? impersonatedByUserId = null);
    Task<RefreshTokenResponse?> RefreshAsync(string refreshToken, CancellationToken ct = default);
    Task<LoginResponse?> SwitchOrganizationAsync(Guid userId, Guid targetOrganizationId, CancellationToken ct = default, Guid? impersonatedByUserId = null);
    Task<LoginResponse?> ExitImpersonationAsync(Guid userId, CancellationToken ct = default);
    Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default);
    Task<Core.Models.JsonModel<bool>> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken ct = default);
}
