using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Himgiri.Core.Constants;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Himgiri.Infrastructure.Services;

public class AuthService : IAuthService
{
    private readonly HimgiriDbContext _db;
    private readonly IConfiguration _config;
    private readonly ILogger<AuthService>? _logger;

    // Short-lived access token: even a stolen token is only useful for a few minutes,
    // and a deactivated account is locked out of getting a new one on the very next
    // refresh instead of staying valid for hours.
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(7);

    public AuthService(HimgiriDbContext db, IConfiguration config, ILogger<AuthService>? logger = null)
    {
        _db = db;
        _config = config;
        _logger = logger;
    }

    // Dummy hash used to equalize execution time when an email does not exist (prevents timing attacks)
    private const string DummyPasswordHash = "$2a$11$e87.tZtKj7F2C0vVvFhT7.vV9vB/lC1fMZe6TjJ3O0M9jB3mD8eK6";

    public async Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var email = request.Email.ToLower().Trim();

        var user = await _db.AdminUsers
            .FirstOrDefaultAsync(u => u.Email.ToLower() == email && !u.IsDeleted, ct);

        if (user is null)
        {
            // Defend against timing attacks: run dummy verification so response times match valid users
            BCrypt.Net.BCrypt.Verify(request.Password, DummyPasswordHash);
            return null;
        }

        if (!user.IsActive)
        {
            throw new UnauthorizedAccessException("Account is disabled. Please contact the administrator.");
        }

        // 1. Check if account is locked out
        if (user.LockoutEnd.HasValue && user.LockoutEnd > DateTime.UtcNow)
            throw new UnauthorizedAccessException($"Account is locked until {user.LockoutEnd.Value.ToLocalTime():HH:mm}. Too many failed attempts.");

        // 2. Verify BCrypt password hash
        bool isPasswordValid = BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash);

        if (!isPasswordValid)
        {
            // Increment failed attempts
            user.AccessFailedCount++;

            // Lock out after 5 failed attempts for 15 minutes
            if (user.AccessFailedCount >= 5)
            {
                user.LockoutEnd = DateTime.UtcNow.AddMinutes(15);
                user.AccessFailedCount = 0; // Reset count for next cycle
            }

            await _db.SaveChangesAsync(ct);
            return null;
        }

        // 3. Load active organization memberships (multi-org support via UserOrganizationRole)
        var memberships = await _db.UserOrganizationRoles
            .Include(m => m.Organization)
            .Where(m => m.UserId == user.Id && m.IsActive && !m.IsDeleted &&
                        m.Organization.IsActive && !m.Organization.IsDeleted)
            .OrderByDescending(m => m.IsPrimaryAdmin)
            .ThenBy(m => m.Organization.Name)
            .ToListAsync(ct);

        var orgSummaries = memberships
            .Select(m => new OrganizationSummaryDto(
                m.Organization.Id,
                m.Organization.Name,
                m.Organization.Slug,
                m.Role,
                m.IsPrimaryAdmin,
                m.Organization.Status))
            .ToList();

        // 4. Reset failed attempts on successful login
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAt = DateTime.UtcNow;

        // PlatformSuperAdmin accounts always log into an org-less platform session
        // (zero dependency on any tenant UserOrganizationRole membership).
        // To enter a school workspace, they explicitly impersonate it from the console.
        if (user.IsPlatformSuperAdmin)
        {
            var platformPermissions = Core.Security.RolePermissionMapping.GetPermissionsForRole(AdminRole.SuperAdmin);
            var platformExpiry = DateTime.UtcNow.Add(AccessTokenLifetime);
            var platformToken = GenerateToken(user, Guid.Empty, AdminRole.SuperAdmin, platformPermissions);
            var (platformRefreshToken, _) = IssueRefreshToken(user.Id, Guid.Empty);

            await _db.SaveChangesAsync(ct);

            return new LoginResponse(
                platformToken,
                platformRefreshToken,
                user.Name,
                user.Email,
                AdminRole.SuperAdmin,
                platformExpiry,
                platformPermissions,
                ActiveOrganizationId: null,
                ActiveOrganizationSlug: null,
                ActiveOrganizationName: null,
                IsPlatformSuperAdmin: true,
                Organizations: orgSummaries,
                IsImpersonated: false);
        }

        if (!memberships.Any())
        {
            throw new UnauthorizedAccessException("Account is not assigned to any active organization.");
        }

        var activeMembership = memberships.FirstOrDefault(m => m.Organization.Status != OrganizationStatus.Suspended);
        if (activeMembership is null)
        {
            throw new UnauthorizedAccessException("Your organization account is currently suspended.");
        }

        var activeOrg = activeMembership.Organization;
        var permissions = activeMembership.GetEffectivePermissions();
        var expiry = DateTime.UtcNow.Add(AccessTokenLifetime);
        var token = GenerateToken(user, activeOrg.Id, activeMembership.Role, permissions);
        var (refreshToken, _) = IssueRefreshToken(user.Id, activeOrg.Id);

        await _db.SaveChangesAsync(ct);

        return new LoginResponse(
            token,
            refreshToken,
            user.Name,
            user.Email,
            activeMembership.Role,
            expiry,
            permissions,
            activeOrg.Id,
            activeOrg.Slug,
            activeOrg.Name,
            user.IsPlatformSuperAdmin,
            orgSummaries);
    }

    public async Task<LoginResponse?> SwitchOrganizationAsync(Guid userId, Guid targetOrganizationId, CancellationToken ct = default, Guid? impersonatedByUserId = null)
    {
        if (userId == Guid.Empty || targetOrganizationId == Guid.Empty)
            return null;

        var user = await _db.AdminUsers
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct);

        if (user is null || !user.IsActive || (user.LockoutEnd.HasValue && user.LockoutEnd > DateTime.UtcNow))
            return null;

        var targetOrg = await _db.Organizations
            .FirstOrDefaultAsync(o => o.Id == targetOrganizationId && o.IsActive && !o.IsDeleted, ct);

        if (targetOrg is null)
            return null;

        if (targetOrg.Status == OrganizationStatus.Suspended && !user.IsPlatformSuperAdmin)
            throw new UnauthorizedAccessException("This organization account is currently suspended.");

        var membership = await _db.UserOrganizationRoles
            .FirstOrDefaultAsync(m =>
                m.UserId == userId &&
                m.OrganizationId == targetOrganizationId &&
                m.IsActive && !m.IsDeleted, ct);

        AdminRole effectiveRole;
        IReadOnlyList<string> permissions;

        if (membership != null)
        {
            effectiveRole = membership.Role;
            permissions = membership.GetEffectivePermissions();
        }
        else if (user.IsPlatformSuperAdmin)
        {
            // Platform super admins may switch into any active tenant with SuperAdmin scope.
            effectiveRole = AdminRole.SuperAdmin;
            permissions = Core.Security.RolePermissionMapping.GetPermissionsForRole(AdminRole.SuperAdmin);
        }
        else
        {
            return null;
        }

        var allMemberships = await _db.UserOrganizationRoles
            .Include(m => m.Organization)
            .Where(m => m.UserId == userId && m.IsActive && !m.IsDeleted &&
                        m.Organization.IsActive && !m.Organization.IsDeleted)
            .OrderByDescending(m => m.IsPrimaryAdmin)
            .ThenBy(m => m.Organization.Name)
            .ToListAsync(ct);

        var expiry = DateTime.UtcNow.Add(AccessTokenLifetime);
        var token = GenerateToken(user, targetOrg.Id, effectiveRole, permissions, impersonatedByUserId);
        var (refreshToken, _) = IssueRefreshToken(user.Id, targetOrg.Id, impersonatedByUserId);

        await _db.SaveChangesAsync(ct);

        if (impersonatedByUserId.HasValue)
        {
            _logger?.LogInformation(
                "[Audit:Impersonation] Platform admin {AdminId} entered organization {OrgId} ({Slug})",
                impersonatedByUserId.Value, targetOrg.Id, targetOrg.Slug);
        }

        var orgSummaries = allMemberships
            .Select(m => new OrganizationSummaryDto(
                m.Organization.Id,
                m.Organization.Name,
                m.Organization.Slug,
                m.Role,
                m.IsPrimaryAdmin,
                m.Organization.Status))
            .ToList();

        return new LoginResponse(
            token,
            refreshToken,
            user.Name,
            user.Email,
            effectiveRole,
            expiry,
            permissions,
            targetOrg.Id,
            targetOrg.Slug,
            targetOrg.Name,
            user.IsPlatformSuperAdmin,
            orgSummaries,
            IsImpersonated: impersonatedByUserId.HasValue);
    }

    public async Task<LoginResponse?> ExitImpersonationAsync(Guid userId, CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
            return null;

        var user = await _db.AdminUsers
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct);

        if (user is null || !user.IsActive || !user.IsPlatformSuperAdmin ||
            (user.LockoutEnd.HasValue && user.LockoutEnd > DateTime.UtcNow))
        {
            return null;
        }

        var memberships = await _db.UserOrganizationRoles
            .Include(m => m.Organization)
            .Where(m => m.UserId == userId && m.IsActive && !m.IsDeleted &&
                        m.Organization.IsActive && !m.Organization.IsDeleted)
            .OrderByDescending(m => m.IsPrimaryAdmin)
            .ThenBy(m => m.Organization.Name)
            .ToListAsync(ct);

        var orgSummaries = memberships
            .Select(m => new OrganizationSummaryDto(
                m.Organization.Id,
                m.Organization.Name,
                m.Organization.Slug,
                m.Role,
                m.IsPrimaryAdmin,
                m.Organization.Status))
            .ToList();

        var permissions = Core.Security.RolePermissionMapping.GetPermissionsForRole(AdminRole.SuperAdmin);
        var expiry = DateTime.UtcNow.Add(AccessTokenLifetime);
        var token = GenerateToken(user, Guid.Empty, AdminRole.SuperAdmin, permissions);
        var (refreshToken, _) = IssueRefreshToken(user.Id, Guid.Empty);

        await _db.SaveChangesAsync(ct);

        return new LoginResponse(
            token,
            refreshToken,
            user.Name,
            user.Email,
            AdminRole.SuperAdmin,
            expiry,
            permissions,
            ActiveOrganizationId: null,
            ActiveOrganizationSlug: null,
            ActiveOrganizationName: null,
            IsPlatformSuperAdmin: true,
            Organizations: orgSummaries,
            IsImpersonated: false);
    }

    public async Task<RefreshTokenResponse?> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        var tokenHash = HashToken(refreshToken);
        var existing = await _db.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (existing is null)
        {
            return null;
        }

        if (existing.RevokedAt != null)
        {
            // Reuse of an already-rotated token is a strong signal the token was stolen
            // (a legitimate client only ever presents the latest one in the chain) — revoke
            // every active token for this user so the attacker's session dies too.
            await RevokeAllRefreshTokensForUserAsync(existing.UserId, ct);
            return null;
        }

        if (existing.ExpiresAt <= DateTime.UtcNow)
        {
            return null;
        }

        var user = existing.User;
        if (user is null || user.IsDeleted || !user.IsActive ||
            (user.LockoutEnd.HasValue && user.LockoutEnd > DateTime.UtcNow))
        {
            existing.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return null;
        }

        // Resolve and re-verify active membership for the token's ActiveOrganizationId
        Guid targetOrgId = existing.ActiveOrganizationId ?? Guid.Empty;
        UserOrganizationRole? membership = null;

        if (targetOrgId == Guid.Empty && user.IsPlatformSuperAdmin)
        {
            // Org-less platform-only refresh token: stay scoped to platform with no org_id claim.
            var platformPermissions = Core.Security.RolePermissionMapping.GetPermissionsForRole(AdminRole.SuperAdmin);
            var (platformNewRt, platformNewRtId) = IssueRefreshToken(user.Id, Guid.Empty);
            existing.RevokedAt = DateTime.UtcNow;
            existing.ReplacedByTokenId = platformNewRtId;

            var platformNewJwt = GenerateToken(user, Guid.Empty, AdminRole.SuperAdmin, platformPermissions);
            var platformNewExpiry = DateTime.UtcNow.Add(AccessTokenLifetime);

            await _db.SaveChangesAsync(ct);
            return new RefreshTokenResponse(platformNewJwt, platformNewRt, platformNewExpiry, ActiveOrganizationId: null);
        }

        if (targetOrgId != Guid.Empty)
        {
            membership = await _db.UserOrganizationRoles
                .Include(m => m.Organization)
                .FirstOrDefaultAsync(m =>
                    m.UserId == user.Id &&
                    m.OrganizationId == targetOrgId &&
                    m.IsActive && !m.IsDeleted &&
                    m.Organization.IsActive && !m.Organization.IsDeleted, ct);
        }
        else
        {
            membership = await _db.UserOrganizationRoles
                .Include(m => m.Organization)
                .Where(m => m.UserId == user.Id && m.IsActive && !m.IsDeleted &&
                            m.Organization.IsActive && !m.Organization.IsDeleted)
                .OrderByDescending(m => m.IsPrimaryAdmin)
                .FirstOrDefaultAsync(ct);
            targetOrgId = membership?.OrganizationId ?? Guid.Empty;
        }

        if (membership is null)
        {
            // Membership revoked or org deactivated since token was issued — fail refresh.
            if (!user.IsPlatformSuperAdmin || targetOrgId == Guid.Empty)
            {
                existing.RevokedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                return null;
            }
        }
        else if (membership.Organization.Status == OrganizationStatus.Suspended && !user.IsPlatformSuperAdmin)
        {
            existing.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return null;
        }

        var effectiveRole = membership?.Role ?? AdminRole.SuperAdmin;
        var permissions = membership?.GetEffectivePermissions()
                          ?? Core.Security.RolePermissionMapping.GetPermissionsForRole(effectiveRole);

        // Rotate: issue a new pair, preserve impersonation metadata, revoke the old one and link it.
        var (newRefreshToken, newRefreshTokenId) = IssueRefreshToken(user.Id, targetOrgId, existing.ImpersonatedByUserId);

        existing.RevokedAt = DateTime.UtcNow;
        existing.ReplacedByTokenId = newRefreshTokenId;

        var newAccessToken = GenerateToken(user, targetOrgId, effectiveRole, permissions, existing.ImpersonatedByUserId);
        var newExpiry = DateTime.UtcNow.Add(AccessTokenLifetime);

        await _db.SaveChangesAsync(ct);

        return new RefreshTokenResponse(newAccessToken, newRefreshToken, newExpiry, targetOrgId);
    }

    public async Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var tokenHash = HashToken(refreshToken);
        var existing = await _db.RefreshTokens.FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);
        if (existing != null && existing.RevokedAt == null)
        {
            existing.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<Himgiri.Core.Models.JsonModel<bool>> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
            return Himgiri.Core.Models.JsonModel<bool>.Error("Invalid user context.", 401);

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            return Himgiri.Core.Models.JsonModel<bool>.Error("Current password is required.", 400);

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return Himgiri.Core.Models.JsonModel<bool>.Error("New password must be at least 8 characters.", 400);

        var user = await _db.AdminUsers
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted && u.IsActive, ct);

        if (user is null)
            return Himgiri.Core.Models.JsonModel<bool>.Error("Account not found or inactive.", 404);

        if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
            return Himgiri.Core.Models.JsonModel<bool>.Error("Current password is incorrect.", 400);

        if (string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
            return Himgiri.Core.Models.JsonModel<bool>.Error("New password must be different from your current password.", 400);

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword, workFactor: 11);
        user.PermissionVersion++;
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.UpdatedAt = DateTime.UtcNow;

        // Revokes all active refresh tokens and saves the updated user in one SaveChangesAsync call.
        await RevokeAllRefreshTokensForUserAsync(user.Id, ct);

        return Himgiri.Core.Models.JsonModel<bool>.Success(true, "Password changed successfully. Please sign in again.");
    }

    private async Task RevokeAllRefreshTokensForUserAsync(Guid userId, CancellationToken ct)
    {
        var activeTokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == userId && rt.RevokedAt == null)
            .ToListAsync(ct);

        foreach (var token in activeTokens)
        {
            token.RevokedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
    }

    // Not saved here — the caller's own SaveChangesAsync persists this alongside whatever
    // else it's doing in the same unit of work (e.g. revoking the token being rotated out).
    // BaseEntity.Id is generated client-side at construction, so the Id is known immediately
    // without a round-trip to the database.
    private (string RawToken, Guid TokenId) IssueRefreshToken(Guid userId, Guid activeOrganizationId, Guid? impersonatedByUserId = null)
    {
        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        var entity = new RefreshToken
        {
            UserId = userId,
            ActiveOrganizationId = activeOrganizationId == Guid.Empty ? null : activeOrganizationId,
            ImpersonatedByUserId = impersonatedByUserId,
            TokenHash = HashToken(rawToken),
            ExpiresAt = DateTime.UtcNow.Add(RefreshTokenLifetime)
        };

        _db.RefreshTokens.Add(entity);

        return (rawToken, entity.Id);
    }

    private static string HashToken(string rawToken)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
    }

    public string GenerateToken(AdminUser user)
    {
        return GenerateToken(user, TenantConstants.DefaultOrganizationId, user.Role, user.GetEffectivePermissions());
    }

    public string GenerateToken(AdminUser user, Guid organizationId, AdminRole role, IReadOnlyList<string> permissions, Guid? impersonatedByUserId = null)
    {
        var jwtKey = _config["Jwt:Key"] ?? throw new InvalidOperationException("JWT Key not configured");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.Name),
            new Claim(ClaimTypes.Role, role.ToString()),
            new Claim("role", role.ToString()), // extra for easy frontend reading
            new Claim("pv", user.PermissionVersion.ToString())
        };

        if (organizationId != Guid.Empty)
        {
            claims.Add(new Claim("org_id", organizationId.ToString()));
        }

        if (user.IsPlatformSuperAdmin)
        {
            claims.Add(new Claim("is_platform_admin", "true"));
        }

        if (impersonatedByUserId.HasValue)
        {
            claims.Add(new Claim("impersonated_by", impersonatedByUserId.Value.ToString()));
        }

        foreach (var permission in permissions)
        {
            claims.Add(new Claim("permission", permission));
        }

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.Add(AccessTokenLifetime),
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
