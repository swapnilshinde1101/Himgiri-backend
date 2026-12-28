using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Manages staff memberships strictly within the active organization
/// (_db.CurrentOrganizationId) via UserOrganizationRoles. Never reads or mutates
/// users belonging only to other tenants or platform-only accounts.
/// </summary>
public class StaffService : IStaffService
{
    private readonly HimgiriDbContext _db;
    private readonly ILogger<StaffService>? _logger;
    private readonly ITenantQuotaService? _quotaService;

    public StaffService(
        HimgiriDbContext db,
        ILogger<StaffService>? logger = null,
        ITenantQuotaService? quotaService = null)
    {
        _db = db;
        _logger = logger;
        _quotaService = quotaService;
    }

    private Guid RequireActiveOrgId()
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
        {
            throw new UnauthorizedAccessException("An active organization scope is required to manage staff.");
        }
        return _db.CurrentOrganizationId;
    }

    private Task<UserOrganizationRole?> GetMembershipAsync(Guid userId, Guid orgId, CancellationToken ct)
    {
        return _db.UserOrganizationRoles
            .Include(m => m.User)
            .FirstOrDefaultAsync(m =>
                m.UserId == userId &&
                m.OrganizationId == orgId &&
                !m.IsDeleted &&
                !m.User.IsDeleted, ct);
    }

    private Task<int> CountActiveSuperAdminsAsync(Guid orgId, CancellationToken ct)
    {
        return _db.UserOrganizationRoles
            .CountAsync(m =>
                m.OrganizationId == orgId &&
                m.Role == AdminRole.SuperAdmin &&
                m.IsActive &&
                !m.IsDeleted &&
                m.User.IsActive &&
                !m.User.IsDeleted, ct);
    }

    private async Task LockOrganizationRowAsync(Guid orgId, CancellationToken ct)
    {
        if (_db.Database.IsNpgsql())
        {
            // Serializes concurrent staff additions/reactivations per organization on Postgres
            // so two requests cannot both slip past MaxStaffUsers.
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Organizations\" WHERE \"Id\" = {orgId} FOR UPDATE", ct);
        }
    }

    public async Task<JsonModel<List<StaffMemberDto>>> GetAllStaffAsync(CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
        {
            return JsonModel<List<StaffMemberDto>>.Success(new List<StaffMemberDto>(), "No active organization.");
        }

        var orgId = _db.CurrentOrganizationId;
        var memberships = await _db.UserOrganizationRoles
            .Include(m => m.User)
            .Where(m => m.OrganizationId == orgId && !m.IsDeleted && !m.User.IsDeleted)
            .OrderBy(m => m.Role)
            .ThenBy(m => m.User.Name)
            .ToListAsync(ct);

        var staffList = memberships.Select(MapToDto).ToList();

        return JsonModel<List<StaffMemberDto>>.Success(staffList, "Staff members retrieved successfully.");
    }

    public async Task<JsonModel<StaffMemberDto>> GetStaffByIdAsync(Guid id, CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();
        var membership = await GetMembershipAsync(id, orgId, ct);

        if (membership == null)
        {
            return JsonModel<StaffMemberDto>.Error("Staff member not found.", 404);
        }

        return JsonModel<StaffMemberDto>.Success(MapToDto(membership));
    }

    public async Task<JsonModel<StaffMemberDto>> CreateStaffAsync(CreateStaffRequest request, CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return JsonModel<StaffMemberDto>.Error("Staff member name is required.", 400);
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return JsonModel<StaffMemberDto>.Error("Email address is required.", 400);
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        if (!normalizedEmail.Contains('@') || !normalizedEmail.Contains('.'))
        {
            return JsonModel<StaffMemberDto>.Error("A valid email address is required.", 400);
        }

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Trim().Length < 8)
        {
            return JsonModel<StaffMemberDto>.Error("Password must be at least 8 characters.", 400);
        }

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password.Trim(), 11);

        var customPerms = request.CustomPermissions != null && request.CustomPermissions.Count > 0
            ? string.Join(',', request.CustomPermissions.Where(p => Himgiri.Core.Security.Permissions.All.Contains(p)).Distinct())
            : null;

        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        await LockOrganizationRowAsync(orgId, ct);

        if (_quotaService != null)
        {
            var quotaCheck = await _quotaService.EnsureCanAddStaffAsync(orgId, ct);
            if (quotaCheck.StatusCode != 200)
            {
                await transaction.RollbackAsync(ct);
                return JsonModel<StaffMemberDto>.Error(quotaCheck.Message, quotaCheck.StatusCode);
            }
        }

        var emailExists = await _db.AdminUsers
            .AnyAsync(u => u.Email.ToLower() == normalizedEmail && !u.IsDeleted, ct);

        if (emailExists)
        {
            await transaction.RollbackAsync(ct);
            return JsonModel<StaffMemberDto>.Error("A staff member with this email already exists.", 400);
        }

        var newUser = new AdminUser
        {
            Name = request.Name.Trim(),
            Email = normalizedEmail,
            PasswordHash = passwordHash,
            Role = request.Role,
            CustomPermissions = customPerms,
            IsActive = true,
            PermissionVersion = 1,
            CreatedAt = DateTime.UtcNow
        };

        var membership = new UserOrganizationRole
        {
            UserId = newUser.Id,
            OrganizationId = orgId,
            Role = request.Role,
            CustomPermissions = customPerms,
            IsPrimaryAdmin = false,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            User = newUser
        };

        _db.AdminUsers.Add(newUser);
        _db.UserOrganizationRoles.Add(membership);

        try
        {
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return JsonModel<StaffMemberDto>.Error("A staff member with this email already exists.", 400);
        }

        _logger?.LogInformation("New staff user created in org {OrgId}: {Email} with role {Role}", orgId, newUser.Email, membership.Role);

        return new JsonModel<StaffMemberDto>(MapToDto(membership), "Staff member created successfully.", 201);
    }

    public async Task<JsonModel<StaffMemberDto>> UpdateStaffRoleAsync(
        Guid targetUserId,
        UpdateStaffRoleRequest request,
        Guid currentUserId,
        CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();
        var membership = await GetMembershipAsync(targetUserId, orgId, ct);

        if (membership == null)
        {
            return JsonModel<StaffMemberDto>.Error("Staff member not found.", 404);
        }

        if (membership.User.IsPlatformSuperAdmin && !_db.IsPlatformBypass)
        {
            return JsonModel<StaffMemberDto>.Error("Forbidden: Cannot change role for a platform administrator.", 403);
        }

        // Guard: Prevent self-demotion from SuperAdmin
        if (targetUserId == currentUserId && request.Role != AdminRole.SuperAdmin)
        {
            return JsonModel<StaffMemberDto>.Error("You cannot remove your own SuperAdmin privileges.", 400);
        }

        // Guard: Prevent demoting the only active SuperAdmin in this organization
        if (membership.Role == AdminRole.SuperAdmin && request.Role != AdminRole.SuperAdmin)
        {
            if (await CountActiveSuperAdminsAsync(orgId, ct) <= 1)
            {
                return JsonModel<StaffMemberDto>.Error("Cannot demote the only active SuperAdmin. Promote another staff member first.", 400);
            }
        }

        membership.Role = request.Role;
        membership.User.PermissionVersion += 1;

        // Revoke active tokens for this organization so stale role claims stop working immediately.
        await RevokeActiveTokensForUserInOrgAsync(targetUserId, orgId, ct);

        await _db.SaveChangesAsync(ct);

        _logger?.LogInformation("Staff role updated in org {OrgId} for {Email} to {Role}", orgId, membership.User.Email, membership.Role);

        return JsonModel<StaffMemberDto>.Success(MapToDto(membership), "Staff role updated successfully.");
    }

    public async Task<JsonModel<StaffMemberDto>> UpdateStaffStatusAsync(
        Guid targetUserId,
        UpdateStaffStatusRequest request,
        Guid currentUserId,
        CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();
        var membership = await GetMembershipAsync(targetUserId, orgId, ct);

        if (membership == null)
        {
            return JsonModel<StaffMemberDto>.Error("Staff member not found.", 404);
        }

        if (membership.User.IsPlatformSuperAdmin && !_db.IsPlatformBypass)
        {
            return JsonModel<StaffMemberDto>.Error("Forbidden: Cannot change status for a platform administrator.", 403);
        }

        // Guard: Prevent self-deactivation
        if (targetUserId == currentUserId && !request.IsActive)
        {
            return JsonModel<StaffMemberDto>.Error("You cannot deactivate your own administrative account.", 400);
        }

        // Guard: Prevent deactivating the only active SuperAdmin in this organization
        if (membership.Role == AdminRole.SuperAdmin && !request.IsActive)
        {
            if (await CountActiveSuperAdminsAsync(orgId, ct) <= 1)
            {
                return JsonModel<StaffMemberDto>.Error("Cannot deactivate the only active SuperAdmin. Assign another SuperAdmin first.", 400);
            }
        }

        // Guard: Serialize reactivation with Organization row lock so concurrent reactivations
        // cannot bypass MaxStaffUsers.
        if (request.IsActive && !membership.IsActive)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            await LockOrganizationRowAsync(orgId, ct);

            if (_quotaService != null)
            {
                var quotaCheck = await _quotaService.EnsureCanAddStaffAsync(orgId, ct);
                if (quotaCheck.StatusCode != 200)
                {
                    await transaction.RollbackAsync(ct);
                    return JsonModel<StaffMemberDto>.Error(quotaCheck.Message, quotaCheck.StatusCode);
                }
            }

            membership.IsActive = true;
            membership.User.PermissionVersion += 1;
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        else
        {
            // Deactivate the tenant membership (does NOT lock out a multi-org operator from other tenants).
            membership.IsActive = request.IsActive;
            membership.User.PermissionVersion += 1;

            if (!request.IsActive)
            {
                await RevokeActiveTokensForUserInOrgAsync(targetUserId, orgId, ct);
            }

            await _db.SaveChangesAsync(ct);
        }

        _logger?.LogInformation("Staff membership status updated in org {OrgId} for {Email}: IsActive = {IsActive}", orgId, membership.User.Email, membership.IsActive);

        return JsonModel<StaffMemberDto>.Success(MapToDto(membership), $"Staff member {(membership.IsActive ? "activated" : "deactivated")} successfully.");
    }

    public async Task<JsonModel<bool>> ResetStaffPasswordAsync(
        Guid targetUserId,
        ResetStaffPasswordRequest request,
        CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();
        var membership = await GetMembershipAsync(targetUserId, orgId, ct);

        if (membership == null)
        {
            return JsonModel<bool>.Error("Staff member not found.", 404);
        }

        // Prevent a tenant admin from resetting the password of a Platform SuperAdmin or
        // a shared multi-org operator belonging to other organizations.
        if (membership.User.IsPlatformSuperAdmin && !_db.IsPlatformBypass)
        {
            return JsonModel<bool>.Error("Forbidden: Cannot reset password for a platform administrator.", 403);
        }

        var hasOtherOrgMemberships = await _db.UserOrganizationRoles
            .AnyAsync(m => m.UserId == targetUserId && m.OrganizationId != orgId && !m.IsDeleted, ct);
        if (hasOtherOrgMemberships && !_db.IsPlatformBypass)
        {
            return JsonModel<bool>.Error("This user belongs to multiple organizations. Password reset must be performed by the user or platform support.", 403);
        }

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Trim().Length < 8)
        {
            return JsonModel<bool>.Error("New password must be at least 8 characters.", 400);
        }

        membership.User.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword.Trim(), 11);
        membership.User.AccessFailedCount = 0;
        membership.User.LockoutEnd = null;
        membership.User.PermissionVersion += 1;

        await RevokeAllActiveTokensForUserAsync(targetUserId, ct);
        await _db.SaveChangesAsync(ct);

        _logger?.LogInformation("Password reset in org {OrgId} for staff user: {Email}", orgId, membership.User.Email);

        return JsonModel<bool>.Success(true, "Password has been reset successfully. Existing sessions have been terminated.");
    }

    public async Task<JsonModel<bool>> UnlockStaffAccountAsync(Guid targetUserId, CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();
        var membership = await GetMembershipAsync(targetUserId, orgId, ct);

        if (membership == null)
        {
            return JsonModel<bool>.Error("Staff member not found.", 404);
        }

        membership.User.AccessFailedCount = 0;
        membership.User.LockoutEnd = null;

        await _db.SaveChangesAsync(ct);

        _logger?.LogInformation("Account lockout cleared in org {OrgId} for staff user: {Email}", orgId, membership.User.Email);

        return JsonModel<bool>.Success(true, "Account has been unlocked successfully.");
    }

    public async Task<JsonModel<StaffMemberDto>> UpdateStaffPermissionsAsync(
        Guid targetUserId,
        UpdateStaffPermissionsRequest request,
        Guid currentUserId,
        CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();
        var membership = await GetMembershipAsync(targetUserId, orgId, ct);

        if (membership == null)
        {
            return JsonModel<StaffMemberDto>.Error("Staff member not found.", 404);
        }

        if (membership.User.IsPlatformSuperAdmin && !_db.IsPlatformBypass)
        {
            return JsonModel<StaffMemberDto>.Error("Forbidden: Cannot modify permissions for a platform administrator.", 403);
        }

        if (targetUserId == currentUserId && request.Permissions != null && !request.Permissions.Contains(Himgiri.Core.Security.Permissions.StaffManage))
        {
            return JsonModel<StaffMemberDto>.Error("You cannot revoke your own staff management permission.", 400);
        }

        if (membership.Role == AdminRole.SuperAdmin && request.Permissions != null && !request.Permissions.Contains(Himgiri.Core.Security.Permissions.StaffManage))
        {
            if (await CountActiveSuperAdminsAsync(orgId, ct) <= 1)
            {
                return JsonModel<StaffMemberDto>.Error("The only active SuperAdmin must retain staff management permission.", 400);
            }
        }

        if (request.Permissions == null || request.Permissions.Count == 0)
        {
            membership.CustomPermissions = null;
        }
        else
        {
            var validPerms = request.Permissions
                .Where(p => Himgiri.Core.Security.Permissions.All.Contains(p))
                .Distinct()
                .ToList();

            membership.CustomPermissions = string.Join(',', validPerms);
        }

        // Bump PermissionVersion so TenantResolutionMiddleware immediately rejects stale JWTs.
        membership.User.PermissionVersion += 1;
        await RevokeActiveTokensForUserInOrgAsync(targetUserId, orgId, ct);

        await _db.SaveChangesAsync(ct);

        _logger?.LogInformation("Custom permissions updated in org {OrgId} for staff user: {Email}", orgId, membership.User.Email);

        return JsonModel<StaffMemberDto>.Success(MapToDto(membership), "Permissions updated successfully.");
    }

    public async Task<JsonModel<bool>> DeleteStaffAsync(
        Guid targetUserId,
        Guid currentUserId,
        CancellationToken ct = default)
    {
        var orgId = RequireActiveOrgId();
        var membership = await GetMembershipAsync(targetUserId, orgId, ct);

        if (membership == null)
        {
            return JsonModel<bool>.Error("Staff member not found.", 404);
        }

        if (membership.User.IsPlatformSuperAdmin && !_db.IsPlatformBypass)
        {
            return JsonModel<bool>.Error("Forbidden: Cannot remove a platform administrator.", 403);
        }

        if (targetUserId == currentUserId)
        {
            return JsonModel<bool>.Error("You cannot delete your own administrative account.", 400);
        }

        if (membership.Role == AdminRole.SuperAdmin)
        {
            if (await CountActiveSuperAdminsAsync(orgId, ct) <= 1)
            {
                return JsonModel<bool>.Error("Cannot delete the only active SuperAdmin. Assign another SuperAdmin first.", 400);
            }
        }

        // Soft-delete only this tenant's membership (do NOT delete another tenant's operator!).
        membership.IsDeleted = true;
        membership.IsActive = false;
        membership.User.PermissionVersion += 1;

        await RevokeActiveTokensForUserInOrgAsync(targetUserId, orgId, ct);

        await _db.SaveChangesAsync(ct);

        _logger?.LogInformation("Staff membership removed (soft) in org {OrgId} for {Email}", orgId, membership.User.Email);

        return JsonModel<bool>.Success(true, "Staff member removed from this organization successfully.");
    }

    private async Task RevokeActiveTokensForUserInOrgAsync(Guid userId, Guid orgId, CancellationToken ct)
    {
        var activeTokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == userId &&
                         (rt.ActiveOrganizationId == orgId || rt.ActiveOrganizationId == null) &&
                         rt.RevokedAt == null)
            .ToListAsync(ct);

        foreach (var token in activeTokens)
        {
            token.RevokedAt = DateTime.UtcNow;
        }
    }

    private async Task RevokeAllActiveTokensForUserAsync(Guid userId, CancellationToken ct)
    {
        var activeTokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == userId && rt.RevokedAt == null)
            .ToListAsync(ct);

        foreach (var token in activeTokens)
        {
            token.RevokedAt = DateTime.UtcNow;
        }
    }

    private static StaffMemberDto MapToDto(UserOrganizationRole m)
    {
        var u = m.User;
        var custom = !string.IsNullOrWhiteSpace(m.CustomPermissions)
            ? m.CustomPermissions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : null;

        return new StaffMemberDto(
            Id: u.Id,
            Name: u.Name,
            Email: u.Email,
            Role: m.Role,
            RoleName: m.Role.ToString(),
            IsActive: m.IsActive && u.IsActive,
            LastLoginAt: u.LastLoginAt,
            AccessFailedCount: u.AccessFailedCount,
            IsLockedOut: u.LockoutEnd.HasValue && u.LockoutEnd.Value > DateTime.UtcNow,
            LockoutEnd: u.LockoutEnd,
            CreatedAt: u.CreatedAt,
            CustomPermissions: custom,
            EffectivePermissions: m.GetEffectivePermissions().ToList()
        );
    }
}
