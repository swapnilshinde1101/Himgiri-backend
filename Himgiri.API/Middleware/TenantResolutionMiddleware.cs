using System.Security.Claims;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.API.Middleware;

/// <summary>
/// Resolves the active tenant strictly and fails closed:
/// - Authenticated requests use the signed JWT org_id claim, reject mismatched
///   X-Organization-Id headers, verify active UserOrganizationRole membership
///   (fixing SmartData's commented-out membership check), and verify PermissionVersion (pv).
/// - Anonymous storefront requests resolve via verified custom domain -> subdomain ->
///   X-Tenant-Slug header (supporting both subdomain and /s/:slug storefronts).
/// </summary>
public sealed class TenantResolutionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<TenantResolutionMiddleware> _logger;

    private static readonly string[] SkippedPrefixes =
    {
        "/swagger",
        "/hangfire",
        "/api/public/tenants",
        "/api/public/platform-branding",
        "/api/auth/login",
        "/api/auth/refresh",
        "/api/auth/logout",
        "/api/payments/webhook"
    };

    public TenantResolutionMiddleware(RequestDelegate next, ILogger<TenantResolutionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantContext tenantContext,
        ITenantResolverService resolver,
        HimgiriDbContext db)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        if (HttpMethods.IsOptions(context.Request.Method) ||
            SkippedPrefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            await _next(context);
            return;
        }

        // 0. Platform operator & org-less auth endpoints: skip tenant scoping, but still enforce live DB
        // revocation (IsActive, PermissionVersion, IsPlatformSuperAdmin) so disabled or
        // demoted platform admins lose access immediately instead of waiting for JWT expiry.
        var isPlatformPath = path.StartsWith("/api/platform", StringComparison.OrdinalIgnoreCase);
        var isAuthUtilityPath = path.Equals("/api/auth/validate", StringComparison.OrdinalIgnoreCase)
                                || path.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase)
                                || path.Equals("/api/auth/switch-organization", StringComparison.OrdinalIgnoreCase);

        if (isPlatformPath || (isAuthUtilityPath && context.User?.Identity?.IsAuthenticated == true &&
            string.IsNullOrWhiteSpace(context.User.FindFirst("org_id")?.Value)))
        {
            if (context.User?.Identity?.IsAuthenticated == true)
            {
                var platformUserIdRaw = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!Guid.TryParse(platformUserIdRaw, out var platformUserId))
                {
                    await WriteJsonError(context, StatusCodes.Status401Unauthorized, "Invalid authentication token.");
                    return;
                }

                var platformUser = await db.AdminUsers
                    .AsNoTracking()
                    .Where(u => u.Id == platformUserId && !u.IsDeleted)
                    .Select(u => new { u.IsActive, u.PermissionVersion, u.IsPlatformSuperAdmin })
                    .FirstOrDefaultAsync(context.RequestAborted);

                if (platformUser is null || !platformUser.IsActive)
                {
                    await WriteJsonError(context, StatusCodes.Status401Unauthorized, "Account is disabled or no longer exists.");
                    return;
                }

                var platformPvRaw = context.User.FindFirst("pv")?.Value;
                if (int.TryParse(platformPvRaw, out var platformTokenPv) && platformUser.PermissionVersion != platformTokenPv)
                {
                    await WriteJsonError(context, StatusCodes.Status401Unauthorized, "Permissions changed. Please log in again.");
                    return;
                }

                if (!platformUser.IsPlatformSuperAdmin)
                {
                    await WriteJsonError(
                        context,
                        isPlatformPath ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized,
                        isPlatformPath ? "Platform administrator access revoked." : "Token is missing organization context. Please log in again.");
                    return;
                }
            }

            await _next(context);
            return;
        }

        // 1. Authenticated path: trust signed JWT org_id claim and verify live membership + pv
        if (context.User?.Identity?.IsAuthenticated == true)
        {
            var userIdRaw = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var orgClaimRaw = context.User.FindFirst("org_id")?.Value;
            var headerOrgRaw = context.Request.Headers["X-Organization-Id"].FirstOrDefault();
            var isPlatformAdmin = string.Equals(context.User.FindFirst("is_platform_admin")?.Value, "true", StringComparison.OrdinalIgnoreCase);

            if (!Guid.TryParse(userIdRaw, out var userId))
            {
                await WriteJsonError(context, StatusCodes.Status401Unauthorized, "Invalid authentication token.");
                return;
            }

            if (!Guid.TryParse(orgClaimRaw, out var orgId) || orgId == Guid.Empty)
            {
                await WriteJsonError(context, StatusCodes.Status401Unauthorized, "Token is missing organization context. Please log in again.");
                return;
            }

            // Reject client header spoofing / stale multi-tab org mismatch
            if (!string.IsNullOrWhiteSpace(headerOrgRaw))
            {
                if (!Guid.TryParse(headerOrgRaw, out var headerOrgId) || headerOrgId != orgId)
                {
                    _logger.LogWarning("Rejected mismatched X-Organization-Id header ({HeaderOrg}) for user {UserId} with JWT org_id {ClaimOrg}.",
                        headerOrgRaw, userId, orgId);
                    await WriteJsonError(context, StatusCodes.Status403Forbidden,
                        "Organization mismatch detected. Please switch organization cleanly and retry.");
                    return;
                }
            }

            var tenant = await resolver.ResolveByIdAsync(orgId, context.RequestAborted);
            if (tenant is null || !tenant.IsActive)
            {
                await WriteJsonError(context, StatusCodes.Status404NotFound, "Organization not found or inactive.");
                return;
            }

            if (tenant.Status == OrganizationStatus.Suspended && !isPlatformAdmin)
            {
                await WriteJsonError(context, StatusCodes.Status403Forbidden, "This organization account is currently suspended.");
                return;
            }

            // Verify live user state, PermissionVersion (pv), and active membership in orgId
            var userRecord = await db.AdminUsers
                .AsNoTracking()
                .Where(u => u.Id == userId && !u.IsDeleted)
                .Select(u => new { u.IsActive, u.PermissionVersion, u.IsPlatformSuperAdmin })
                .FirstOrDefaultAsync(context.RequestAborted);

            if (userRecord is null || !userRecord.IsActive)
            {
                await WriteJsonError(context, StatusCodes.Status401Unauthorized, "Account is disabled or no longer exists.");
                return;
            }

            var pvRaw = context.User.FindFirst("pv")?.Value;
            if (int.TryParse(pvRaw, out var tokenPv) && userRecord.PermissionVersion != tokenPv)
            {
                await WriteJsonError(context, StatusCodes.Status401Unauthorized, "Permissions changed. Please log in again.");
                return;
            }

            if (!userRecord.IsPlatformSuperAdmin)
            {
                var hasMembership = await db.UserOrganizationRoles
                    .AsNoTracking()
                    .AnyAsync(m => m.UserId == userId && m.OrganizationId == orgId && m.IsActive && !m.IsDeleted, context.RequestAborted);

                if (!hasMembership)
                {
                    _logger.LogWarning("Blocked unauthorized tenant access: user {UserId} has no active membership in org {OrgId}.", userId, orgId);
                    await WriteJsonError(context, StatusCodes.Status403Forbidden, "You do not have access to this organization.");
                    return;
                }
            }

            using (tenantContext.BeginScope(tenant.Id, tenant.Slug))
            {
                context.Items["OrganizationId"] = tenant.Id;
                context.Items["OrganizationSlug"] = tenant.Slug;
                await _next(context);
            }
            return;
        }

        // 2. Anonymous storefront path: verified custom domain -> subdomain -> X-Tenant-Slug header -> ?org= query fallback (for emailed direct links)
        var slugHeader = context.Request.Headers["X-Tenant-Slug"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(slugHeader))
        {
            slugHeader = context.Request.Query["org"].FirstOrDefault();
        }
        ResolvedTenantInfo? storefrontTenant = await resolver.ResolveByHostAsync(context.Request.Host.Value ?? string.Empty, context.RequestAborted);

        if (storefrontTenant is null && !string.IsNullOrWhiteSpace(slugHeader))
        {
            storefrontTenant = await resolver.ResolveBySlugAsync(slugHeader, context.RequestAborted);
            if (storefrontTenant is null)
            {
                await WriteJsonError(context, StatusCodes.Status404NotFound, "Store not found.");
                return;
            }
        }

        if (storefrontTenant != null)
        {
            if (!storefrontTenant.IsActive)
            {
                await WriteJsonError(context, StatusCodes.Status404NotFound, "Store not found.");
                return;
            }

            if (storefrontTenant.Status == OrganizationStatus.Suspended)
            {
                await WriteJsonError(context, StatusCodes.Status403Forbidden, "This store is temporarily unavailable.");
                return;
            }

            using (tenantContext.BeginScope(storefrontTenant.Id, storefrontTenant.Slug))
            {
                context.Items["OrganizationId"] = storefrontTenant.Id;
                context.Items["OrganizationSlug"] = storefrontTenant.Slug;
                await _next(context);
            }
            return;
        }

        // No tenant resolved: proceed fail-closed (OrganizationId == Guid.Empty -> 0 rows on tenant entities).
        await _next(context);
    }

    private static async Task WriteJsonError(HttpContext context, int statusCode, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(JsonModel<object>.Error(message, statusCode));
    }
}
