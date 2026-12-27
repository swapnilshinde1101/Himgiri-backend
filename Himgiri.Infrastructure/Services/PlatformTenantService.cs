using Himgiri.Core.DTOs;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Platform-level tenant management and public storefront discovery service.
/// Keeps EF Core queries and platform scope handling out of API controllers.
/// </summary>
public sealed class PlatformTenantService : IPlatformTenantService
{
    private readonly HimgiriDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolverService _resolver;
    private readonly IAuthService _authService;

    public PlatformTenantService(
        HimgiriDbContext db,
        ITenantContext tenantContext,
        ITenantResolverService resolver,
        IAuthService authService)
    {
        _db = db;
        _tenantContext = tenantContext;
        _resolver = resolver;
        _authService = authService;
    }

    public async Task<JsonModel<List<PlatformTenantSummaryDto>>> GetAllTenantsAsync(CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var (monthStartUtc, monthEndUtc) = IstDateHelper.GetCurrentMonthBoundariesUtc();
            var nowUtc = DateTime.UtcNow;

            var orgs = await _db.Organizations
                .AsNoTracking()
                .Where(o => !o.IsDeleted)
                .OrderBy(o => o.Name)
                .Select(o => new PlatformTenantSummaryDto(
                    o.Id,
                    o.Name,
                    o.Slug,
                    o.CustomDomain,
                    o.IsCustomDomainVerified,
                    o.Status,
                    o.PlanTier,
                    o.TrialEndsAt,
                    o.MaxOrdersPerMonth,
                    o.MaxStaffUsers,
                    o.IsActive,
                    _db.UserOrganizationRoles.Count(m => m.OrganizationId == o.Id && !m.IsDeleted && m.IsActive && !m.User.IsDeleted),
                    _db.Orders.Count(ord => ord.OrganizationId == o.Id && !ord.IsDeleted),
                    o.CreatedAt,
                    _db.Orders.Count(ord =>
                        ord.OrganizationId == o.Id &&
                        !ord.IsDeleted &&
                        ord.CreatedAt >= monthStartUtc &&
                        ord.CreatedAt < monthEndUtc &&
                        ord.Status != OrderStatus.Refunded &&
                        ord.Status != OrderStatus.Cancelled &&
                        ord.PaymentStatus != PaymentStatus.Failed),
                    o.Status == OrganizationStatus.Trial && o.TrialEndsAt != null && o.TrialEndsAt < nowUtc
                ))
                .ToListAsync(ct);

            return JsonModel<List<PlatformTenantSummaryDto>>.Success(orgs);
        }
    }

    public async Task<JsonModel<PlatformTenantDetailDto>> GetTenantByIdAsync(Guid id, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations
                .Include(o => o.Branding)
                .Include(o => o.PaymentConfig)
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);

            if (org == null)
                return JsonModel<PlatformTenantDetailDto>.Error("Organization not found.", 404);

            var (monthStartUtc, monthEndUtc) = IstDateHelper.GetCurrentMonthBoundariesUtc();
            var staffCount = await _db.UserOrganizationRoles.CountAsync(m => m.OrganizationId == id && !m.IsDeleted && m.IsActive && !m.User.IsDeleted, ct);
            var orderCount = await _db.Orders.CountAsync(o => o.OrganizationId == id && !o.IsDeleted, ct);
            var ordersThisMonth = await _db.Orders.CountAsync(ord =>
                ord.OrganizationId == id &&
                !ord.IsDeleted &&
                ord.CreatedAt >= monthStartUtc &&
                ord.CreatedAt < monthEndUtc &&
                ord.Status != OrderStatus.Refunded &&
                ord.Status != OrderStatus.Cancelled &&
                ord.PaymentStatus != PaymentStatus.Failed, ct);
            var isTrialExpired = TenantQuotaService.IsTrialExpired(org.Status, org.TrialEndsAt);

            var detail = new PlatformTenantDetailDto(
                org.Id,
                org.Name,
                org.Slug,
                org.CustomDomain,
                org.IsCustomDomainVerified,
                org.Status,
                org.PlanTier,
                org.TrialEndsAt,
                org.MaxOrdersPerMonth,
                org.MaxStaffUsers,
                org.IsActive,
                org.Branding == null ? null : new BrandingSettingsDto(
                    org.Branding.StorefrontTitle,
                    org.Branding.LogoUrl,
                    org.Branding.FaviconUrl,
                    org.Branding.PrimaryColor,
                    org.Branding.SecondaryColor,
                    org.Branding.AccentColor,
                    org.Branding.SupportEmail,
                    org.Branding.SupportPhone,
                    org.Branding.FooterText,
                    org.Branding.InvoiceFooterNote),
                org.PaymentConfig?.PaymentMode ?? PaymentMode.PlatformManaged,
                org.PaymentConfig?.IsEnabled ?? false,
                staffCount,
                orderCount,
                org.CreatedAt,
                ordersThisMonth,
                isTrialExpired
            );

            return JsonModel<PlatformTenantDetailDto>.Success(detail);
        }
    }

    public async Task<JsonModel<bool>> UpdateTenantAsync(Guid id, UpdateTenantRequest request, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return JsonModel<bool>.Error("Organization not found.", 404);

            var oldDomain = org.CustomDomain;
            var newDomain = string.IsNullOrWhiteSpace(request.CustomDomain)
                ? null
                : request.CustomDomain.Trim().ToLowerInvariant();

            if (newDomain != null && !string.Equals(newDomain, oldDomain, StringComparison.OrdinalIgnoreCase))
            {
                var domainTaken = await _db.Organizations
                    .AnyAsync(o => o.Id != id && o.CustomDomain != null && o.CustomDomain.ToLower() == newDomain && !o.IsDeleted, ct);
                if (domainTaken)
                    return JsonModel<bool>.Error($"Custom domain '{newDomain}' is already in use.", 409);

                org.IsCustomDomainVerified = false;
            }
            else if (newDomain == null)
            {
                org.IsCustomDomainVerified = false;
            }

            org.Name = request.Name.Trim();
            org.CustomDomain = newDomain;
            org.PlanTier = string.IsNullOrWhiteSpace(request.PlanTier) ? org.PlanTier : request.PlanTier.Trim();
            org.TrialEndsAt = request.TrialEndsAt;
            org.MaxOrdersPerMonth = request.MaxOrdersPerMonth;
            org.MaxStaffUsers = request.MaxStaffUsers;

            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, oldDomain);
            _resolver.Invalidate(org.Id, org.Slug, newDomain);

            return JsonModel<bool>.Success(true, "Organization updated successfully.");
        }
    }

    public async Task<JsonModel<bool>> UpdateTenantStatusAsync(Guid id, UpdateTenantStatusRequest request, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return JsonModel<bool>.Error("Organization not found.", 404);

            org.Status = request.Status;
            org.IsActive = request.IsActive;
            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, org.CustomDomain);
            return JsonModel<bool>.Success(true, $"Organization status updated to {org.Status}.");
        }
    }

    public async Task<JsonModel<bool>> VerifyTenantDomainAsync(Guid id, VerifyTenantDomainRequest request, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return JsonModel<bool>.Error("Organization not found.", 404);

            if (string.IsNullOrWhiteSpace(org.CustomDomain))
                return JsonModel<bool>.Error("Set a custom domain before toggling verification.", 400);

            org.IsCustomDomainVerified = request.IsVerified;
            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, org.CustomDomain);
            return JsonModel<bool>.Success(true, $"Custom domain verification set to {request.IsVerified}.");
        }
    }

    public async Task<JsonModel<LoginResponse>> ImpersonateTenantAsync(Guid userId, Guid tenantId, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var response = await _authService.SwitchOrganizationAsync(userId, tenantId, ct, impersonatedByUserId: userId);
            if (response == null)
                return JsonModel<LoginResponse>.Error("Organization not found or inactive.", 404);

            return JsonModel<LoginResponse>.Success(response, "Switched into organization scope.");
        }
    }

    public async Task<JsonModel<PublicTenantResolveDto>> ResolvePublicTenantAsync(
        string? host,
        string? slug,
        string requestHost,
        CancellationToken ct = default)
    {
        ResolvedTenantInfo? resolved;
        if (!string.IsNullOrWhiteSpace(slug))
            resolved = await _resolver.ResolveBySlugAsync(slug, ct);
        else if (!string.IsNullOrWhiteSpace(host))
            resolved = await _resolver.ResolveByHostAsync(host, ct);
        else
            resolved = await _resolver.ResolveByHostAsync(requestHost, ct);

        if (resolved == null || !resolved.IsActive)
            return JsonModel<PublicTenantResolveDto>.Error("Store not found.", 404);

        var branding = await _db.OrganizationBrandings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.OrganizationId == resolved.Id && !b.IsDeleted, ct);

        var dto = new PublicTenantResolveDto(
            resolved.Id,
            resolved.Name,
            resolved.Slug,
            resolved.Status,
            new PublicTenantBrandingDto(
                StorefrontTitle: !string.IsNullOrWhiteSpace(branding?.StorefrontTitle) ? branding!.StorefrontTitle : resolved.Name,
                LogoUrl: branding?.LogoUrl,
                FaviconUrl: branding?.FaviconUrl,
                PrimaryColor: !string.IsNullOrWhiteSpace(branding?.PrimaryColor) ? branding!.PrimaryColor : "#0F172A",
                SecondaryColor: !string.IsNullOrWhiteSpace(branding?.SecondaryColor) ? branding!.SecondaryColor : "#4F46E5",
                AccentColor: !string.IsNullOrWhiteSpace(branding?.AccentColor) ? branding!.AccentColor : "#10B981",
                SupportEmail: branding?.SupportEmail,
                SupportPhone: branding?.SupportPhone,
                FooterText: branding?.FooterText
            )
        );

        return JsonModel<PublicTenantResolveDto>.Success(dto);
    }
}
