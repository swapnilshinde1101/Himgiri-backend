using Himgiri.Core.Constants;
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
/// Cross-tenant support and observability service for PlatformSuperAdmin:
/// tenant integration health, staff unlock/reset, API error viewer, global audit feed,
/// and platform operator lifecycle management.
/// </summary>
public sealed class PlatformOperationsService : IPlatformOperationsService
{
    private readonly HimgiriDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ILogger<PlatformOperationsService> _logger;

    public PlatformOperationsService(
        HimgiriDbContext db,
        ITenantContext tenantContext,
        ILogger<PlatformOperationsService> logger)
    {
        _db = db;
        _tenantContext = tenantContext;
        _logger = logger;
    }

    public async Task<JsonModel<PlatformTenantIntegrationHealthDto>> GetTenantHealthAsync(Guid organizationId, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations
                .Include(o => o.Branding)
                .Include(o => o.PaymentConfig)
                .Include(o => o.WhatsAppConfig)
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == organizationId && !o.IsDeleted, ct);

            if (org == null)
                return JsonModel<PlatformTenantIntegrationHealthDto>.Error("Organization not found.", 404);

            var emailConfigured = await _db.EmailConfigurations
                .AsNoTracking()
                .AnyAsync(e => e.OrganizationId == organizationId && !e.IsDeleted && e.IsConfigured && !string.IsNullOrWhiteSpace(e.SmtpHost), ct);

            var brandingConfigured = org.Branding != null &&
                !string.IsNullOrWhiteSpace(org.Branding.StorefrontTitle) &&
                !string.IsNullOrWhiteSpace(org.Branding.SupportEmail);

            var dto = new PlatformTenantIntegrationHealthDto(
                BrandingConfigured: brandingConfigured,
                PaymentEnabled: org.PaymentConfig?.IsEnabled ?? false,
                PaymentMode: org.PaymentConfig?.PaymentMode ?? PaymentMode.PlatformManaged,
                EmailConfigured: emailConfigured,
                WhatsAppEnabled: org.WhatsAppConfig?.IsEnabled ?? false,
                CustomDomain: org.CustomDomain,
                IsCustomDomainVerified: org.IsCustomDomainVerified);

            return JsonModel<PlatformTenantIntegrationHealthDto>.Success(dto);
        }
    }

    public async Task<JsonModel<List<PlatformTenantStaffDto>>> GetTenantStaffAsync(Guid organizationId, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var orgExists = await _db.Organizations.AsNoTracking().AnyAsync(o => o.Id == organizationId && !o.IsDeleted, ct);
            if (!orgExists)
                return JsonModel<List<PlatformTenantStaffDto>>.Error("Organization not found.", 404);

            var nowUtc = DateTime.UtcNow;
            var memberships = await _db.UserOrganizationRoles
                .Include(m => m.User)
                .AsNoTracking()
                .Where(m => m.OrganizationId == organizationId && !m.IsDeleted && !m.User.IsDeleted)
                .OrderByDescending(m => m.IsPrimaryAdmin)
                .ThenBy(m => m.User.Name)
                .ToListAsync(ct);

            var userIds = memberships.Select(m => m.UserId).Distinct().ToList();
            var membershipCounts = await _db.UserOrganizationRoles
                .AsNoTracking()
                .Where(m => userIds.Contains(m.UserId) && !m.IsDeleted && m.IsActive)
                .GroupBy(m => m.UserId)
                .Select(g => new { UserId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);

            var list = memberships.Select(m => new PlatformTenantStaffDto(
                UserId: m.UserId,
                Name: m.User.Name,
                Email: m.User.Email,
                Role: m.Role,
                IsPrimaryAdmin: m.IsPrimaryAdmin,
                IsMembershipActive: m.IsActive,
                IsUserActive: m.User.IsActive,
                IsPlatformSuperAdmin: m.User.IsPlatformSuperAdmin,
                IsLockedOut: m.User.LockoutEnd.HasValue && m.User.LockoutEnd.Value > nowUtc,
                LockoutEnd: m.User.LockoutEnd,
                LastLoginAt: m.User.LastLoginAt,
                MembershipCount: membershipCounts.TryGetValue(m.UserId, out var c) ? c : 0)).ToList();

            return JsonModel<List<PlatformTenantStaffDto>>.Success(list);
        }
    }

    public async Task<JsonModel<bool>> UnlockTenantStaffAsync(
        Guid organizationId,
        Guid userId,
        Guid? actorUserId,
        string? actorEmail,
        CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var membership = await _db.UserOrganizationRoles
                .Include(m => m.User)
                .FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId && !m.IsDeleted && !m.User.IsDeleted, ct);

            if (membership == null)
                return JsonModel<bool>.Error("Staff member not found in this organization.", 404);

            membership.User.AccessFailedCount = 0;
            membership.User.LockoutEnd = null;
            membership.User.UpdatedAt = DateTime.UtcNow;

            _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
            {
                OrganizationId = organizationId,
                ActorUserId = actorUserId,
                ActorEmail = actorEmail,
                Action = "StaffUnlocked",
                FieldName = "LockoutEnd",
                OldValue = "Locked",
                NewValue = "Unlocked",
                Reason = $"Unlocked account {membership.User.Email}"
            });

            await _db.SaveChangesAsync(ct);
            return JsonModel<bool>.Success(true, $"Unlocked {membership.User.Email}.");
        }
    }

    public async Task<JsonModel<bool>> ResetTenantStaffPasswordAsync(
        Guid organizationId,
        Guid userId,
        PlatformResetPasswordRequest request,
        Guid? actorUserId,
        string? actorEmail,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Trim().Length < 8)
            return JsonModel<bool>.Error("New password must be at least 8 characters.", 400);

        using (_tenantContext.BeginPlatformScope())
        {
            var membership = await _db.UserOrganizationRoles
                .Include(m => m.User)
                .FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId && !m.IsDeleted && !m.User.IsDeleted, ct);

            if (membership == null)
                return JsonModel<bool>.Error("Staff member not found in this organization.", 404);

            if (membership.User.IsPlatformSuperAdmin)
                return JsonModel<bool>.Error("Platform administrator passwords must be changed by the user via Change Password.", 403);

            membership.User.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword.Trim(), workFactor: 11);
            membership.User.AccessFailedCount = 0;
            membership.User.LockoutEnd = null;
            membership.User.PermissionVersion += 1;
            membership.User.UpdatedAt = DateTime.UtcNow;

            var activeTokens = await _db.RefreshTokens
                .Where(rt => rt.UserId == userId && rt.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var rt in activeTokens)
            {
                rt.RevokedAt = DateTime.UtcNow;
            }

            _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
            {
                OrganizationId = organizationId,
                ActorUserId = actorUserId,
                ActorEmail = actorEmail,
                Action = "StaffPasswordReset",
                FieldName = "Password",
                OldValue = null,
                NewValue = membership.User.Email,
                Reason = string.IsNullOrWhiteSpace(request.Reason) ? "Platform support reset" : request.Reason.Trim()
            });

            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Platform admin {ActorEmail} reset password for {TargetEmail} in org {OrgId}", actorEmail, membership.User.Email, organizationId);

            return JsonModel<bool>.Success(true, $"Password reset for {membership.User.Email}. Active sessions revoked.");
        }
    }

    public async Task<JsonModel<PagedPlatformResult<PlatformApiErrorLogDto>>> GetErrorLogsAsync(
        Guid? organizationId,
        int? statusCode,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        using (_tenantContext.BeginPlatformScope())
        {
            var query = _db.ApiErrorLogs.AsNoTracking().Where(e => !e.IsDeleted);

            if (organizationId.HasValue && organizationId.Value != Guid.Empty)
                query = query.Where(e => e.OrganizationId == organizationId.Value);

            if (statusCode.HasValue)
            {
                if (statusCode.Value == 4)
                    query = query.Where(e => e.ResponseCode >= 400 && e.ResponseCode < 500);
                else if (statusCode.Value == 5)
                    query = query.Where(e => e.ResponseCode >= 500);
                else
                    query = query.Where(e => e.ResponseCode == statusCode.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(e =>
                    e.Url.ToLower().Contains(term) ||
                    (e.ExceptionMessage != null && e.ExceptionMessage.ToLower().Contains(term)) ||
                    (e.UserEmail != null && e.UserEmail.ToLower().Contains(term)));
            }

            var totalCount = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(e => e.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            var orgIds = rows.Where(r => r.OrganizationId.HasValue).Select(r => r.OrganizationId!.Value).Distinct().ToList();
            var orgNames = orgIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await _db.Organizations
                    .AsNoTracking()
                    .Where(o => orgIds.Contains(o.Id))
                    .ToDictionaryAsync(o => o.Id, o => o.Name, ct);

            var items = rows.Select(r => new PlatformApiErrorLogDto(
                r.Id,
                r.OrganizationId,
                r.OrganizationId.HasValue && orgNames.TryGetValue(r.OrganizationId.Value, out var name) ? name : null,
                r.RequestType,
                r.Url,
                r.QueryParams,
                r.Payload,
                r.Response,
                r.ResponseCode,
                r.UserEmail,
                r.ExceptionMessage,
                r.StackTrace,
                r.IpAddress,
                r.CreatedAt)).ToList();

            return JsonModel<PagedPlatformResult<PlatformApiErrorLogDto>>.Success(
                new PagedPlatformResult<PlatformApiErrorLogDto>(items, totalCount, page, pageSize));
        }
    }

    public async Task<JsonModel<PagedPlatformResult<PlatformAuditLogItemDto>>> GetGlobalAuditLogsAsync(
        Guid? organizationId,
        string? action,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        using (_tenantContext.BeginPlatformScope())
        {
            var query = _db.TenantSubscriptionAuditLogs
                .Include(l => l.Organization)
                .AsNoTracking()
                .Where(l => !l.IsDeleted);

            if (organizationId.HasValue && organizationId.Value != Guid.Empty)
                query = query.Where(l => l.OrganizationId == organizationId.Value);

            if (!string.IsNullOrWhiteSpace(action))
            {
                var a = action.Trim();
                query = query.Where(l => l.Action == a);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(l =>
                    l.FieldName.ToLower().Contains(term) ||
                    (l.ActorEmail != null && l.ActorEmail.ToLower().Contains(term)) ||
                    (l.Reason != null && l.Reason.ToLower().Contains(term)) ||
                    (l.NewValue != null && l.NewValue.ToLower().Contains(term)) ||
                    l.Organization.Name.ToLower().Contains(term));
            }

            var totalCount = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(l => l.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(l => new PlatformAuditLogItemDto(
                    l.Id,
                    l.OrganizationId,
                    l.Organization.Name,
                    l.Organization.Slug,
                    l.ActorUserId,
                    l.ActorEmail,
                    l.Action,
                    l.FieldName,
                    l.OldValue,
                    l.NewValue,
                    l.Reason,
                    l.CreatedAt))
                .ToListAsync(ct);

            return JsonModel<PagedPlatformResult<PlatformAuditLogItemDto>>.Success(
                new PagedPlatformResult<PlatformAuditLogItemDto>(items, totalCount, page, pageSize));
        }
    }

    public async Task<JsonModel<List<PlatformOperatorDto>>> GetPlatformOperatorsAsync(CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var nowUtc = DateTime.UtcNow;
            var admins = await _db.AdminUsers
                .AsNoTracking()
                .Where(u => u.IsPlatformSuperAdmin && !u.IsDeleted)
                .OrderBy(u => u.Name)
                .ToListAsync(ct);

            var ids = admins.Select(a => a.Id).ToList();
            var orgCounts = await _db.UserOrganizationRoles
                .AsNoTracking()
                .Where(m => ids.Contains(m.UserId) && !m.IsDeleted && m.IsActive)
                .GroupBy(m => m.UserId)
                .Select(g => new { UserId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);

            var list = admins.Select(a => new PlatformOperatorDto(
                a.Id,
                a.Name,
                a.Email,
                a.IsActive,
                a.LockoutEnd.HasValue && a.LockoutEnd.Value > nowUtc,
                a.LockoutEnd,
                a.LastLoginAt,
                orgCounts.TryGetValue(a.Id, out var c) ? c : 0,
                a.CreatedAt)).ToList();

            return JsonModel<List<PlatformOperatorDto>>.Success(list);
        }
    }

    public async Task<JsonModel<PlatformOperatorDto>> CreatePlatformOperatorAsync(
        CreatePlatformOperatorRequest request,
        Guid? actorUserId,
        string? actorEmail,
        CancellationToken ct = default)
    {
        var email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(email))
            return JsonModel<PlatformOperatorDto>.Error("Name and valid email are required.", 400);

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Trim().Length < 8)
            return JsonModel<PlatformOperatorDto>.Error("Password must be at least 8 characters.", 400);

        using (_tenantContext.BeginPlatformScope())
        {
            var exists = await _db.AdminUsers.AnyAsync(u => u.Email.ToLower() == email && !u.IsDeleted, ct);
            if (exists)
                return JsonModel<PlatformOperatorDto>.Error("An account with this email already exists.", 409);

            // Until org-less PlatformSuperAdmin JWTs are introduced, AuthService.LoginAsync requires
            // at least one active UserOrganizationRole row so the new operator can log in immediately.
            var homeOrgId = await _db.Organizations
                .AsNoTracking()
                .Where(o => !o.IsDeleted && o.IsActive)
                .OrderByDescending(o => o.Id == TenantConstants.DefaultOrganizationId)
                .ThenBy(o => o.CreatedAt)
                .Select(o => o.Id)
                .FirstOrDefaultAsync(ct);

            if (homeOrgId == Guid.Empty)
                return JsonModel<PlatformOperatorDto>.Error("No active organization exists to anchor the new operator login.", 400);

            var user = new AdminUser
            {
                Id = Guid.NewGuid(),
                Name = request.Name.Trim(),
                Email = email,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password.Trim(), workFactor: 11),
                Role = AdminRole.SuperAdmin,
                IsActive = true,
                IsPlatformSuperAdmin = true,
                PermissionVersion = 1,
                CreatedAt = DateTime.UtcNow
            };

            _db.AdminUsers.Add(user);
            _db.UserOrganizationRoles.Add(new UserOrganizationRole
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                OrganizationId = homeOrgId,
                Role = AdminRole.SuperAdmin,
                IsPrimaryAdmin = false,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });

            _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
            {
                OrganizationId = homeOrgId,
                ActorUserId = actorUserId,
                ActorEmail = actorEmail,
                Action = "PlatformOperatorCreated",
                FieldName = "IsPlatformSuperAdmin",
                OldValue = null,
                NewValue = user.Email,
                Reason = "Added platform operator"
            });

            await _db.SaveChangesAsync(ct);

            return new JsonModel<PlatformOperatorDto>(
                new PlatformOperatorDto(user.Id, user.Name, user.Email, user.IsActive, false, null, null, 1, user.CreatedAt),
                "Platform operator created successfully.",
                201);
        }
    }

    public async Task<JsonModel<bool>> UpdatePlatformOperatorStatusAsync(
        Guid operatorId,
        UpdatePlatformOperatorStatusRequest request,
        Guid currentActorId,
        string? actorEmail,
        CancellationToken ct = default)
    {
        if (operatorId == currentActorId && !request.IsActive)
            return JsonModel<bool>.Error("You cannot deactivate your own platform administrator account.", 400);

        using (_tenantContext.BeginPlatformScope())
        {
            var user = await _db.AdminUsers
                .FirstOrDefaultAsync(u => u.Id == operatorId && u.IsPlatformSuperAdmin && !u.IsDeleted, ct);

            if (user == null)
                return JsonModel<bool>.Error("Platform operator not found.", 404);

            if (!request.IsActive && user.IsActive)
            {
                var activeCount = await _db.AdminUsers
                    .CountAsync(u => u.IsPlatformSuperAdmin && u.IsActive && !u.IsDeleted, ct);
                if (activeCount <= 1)
                    return JsonModel<bool>.Error("Cannot deactivate the last active platform administrator.", 400);
            }

            var oldStatus = user.IsActive;
            user.IsActive = request.IsActive;
            user.PermissionVersion += 1;
            user.UpdatedAt = DateTime.UtcNow;

            if (!request.IsActive)
            {
                var activeTokens = await _db.RefreshTokens
                    .Where(rt => rt.UserId == operatorId && rt.RevokedAt == null)
                    .ToListAsync(ct);
                foreach (var rt in activeTokens)
                {
                    rt.RevokedAt = DateTime.UtcNow;
                }
            }

            var auditOrgId = await _db.UserOrganizationRoles
                .AsNoTracking()
                .Where(m => m.UserId == operatorId && !m.IsDeleted)
                .Select(m => m.OrganizationId)
                .FirstOrDefaultAsync(ct);
            if (auditOrgId == Guid.Empty)
            {
                auditOrgId = await _db.Organizations
                    .AsNoTracking()
                    .Where(o => !o.IsDeleted)
                    .Select(o => o.Id)
                    .FirstOrDefaultAsync(ct);
            }

            if (auditOrgId != Guid.Empty && oldStatus != request.IsActive)
            {
                _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
                {
                    OrganizationId = auditOrgId,
                    ActorUserId = currentActorId,
                    ActorEmail = actorEmail,
                    Action = "PlatformOperatorStatusChanged",
                    FieldName = "IsActive",
                    OldValue = oldStatus.ToString(),
                    NewValue = request.IsActive.ToString(),
                    Reason = string.IsNullOrWhiteSpace(request.Reason) ? user.Email : $"{user.Email}: {request.Reason.Trim()}"
                });
            }

            await _db.SaveChangesAsync(ct);
            return JsonModel<bool>.Success(true, $"Operator {(request.IsActive ? "activated" : "deactivated")}.");
        }
    }
}
