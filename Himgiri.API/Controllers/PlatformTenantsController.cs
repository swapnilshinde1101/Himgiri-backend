using System.Security.Claims;
using Himgiri.Core.DTOs;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.API.Controllers;

/// <summary>
/// Platform-operator tenant administration API. Strictly restricted to PlatformSuperAdmin
/// (fixing SmartData's unguarded OrganizationController).
/// </summary>
[ApiController]
[Route("api/platform/tenants")]
[Authorize(Policy = "PlatformSuperAdmin")]
public class PlatformTenantsController : BaseController
{
    private readonly HimgiriDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolverService _resolver;
    private readonly ITenantOnboardingService _onboarding;
    private readonly IAuthService _authService;

    public PlatformTenantsController(
        HimgiriDbContext db,
        ITenantContext tenantContext,
        ITenantResolverService resolver,
        ITenantOnboardingService onboarding,
        IAuthService authService)
    {
        _db = db;
        _tenantContext = tenantContext;
        _resolver = resolver;
        _onboarding = onboarding;
        _authService = authService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        using (_tenantContext.BeginPlatformScope())
        {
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
                    _db.UserOrganizationRoles.Count(m => m.OrganizationId == o.Id && !m.IsDeleted),
                    _db.Orders.Count(ord => ord.OrganizationId == o.Id && !ord.IsDeleted),
                    o.CreatedAt
                ))
                .ToListAsync(ct);

            return Ok(JsonModel<List<PlatformTenantSummaryDto>>.Success(orgs));
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations
                .Include(o => o.Branding)
                .Include(o => o.PaymentConfig)
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);

            if (org == null)
                return NotFound(JsonModel<PlatformTenantDetailDto>.Error("Organization not found.", 404));

            var staffCount = await _db.UserOrganizationRoles.CountAsync(m => m.OrganizationId == id && !m.IsDeleted, ct);
            var orderCount = await _db.Orders.CountAsync(o => o.OrganizationId == id && !o.IsDeleted, ct);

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
                org.CreatedAt
            );

            return Ok(JsonModel<PlatformTenantDetailDto>.Success(detail));
        }
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTenantRequest request, CancellationToken ct)
    {
        var result = await _onboarding.CreateTenantAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateTenantRequest request, CancellationToken ct)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return NotFound(JsonModel<bool>.Error("Organization not found.", 404));

            var oldDomain = org.CustomDomain;
            var newDomain = string.IsNullOrWhiteSpace(request.CustomDomain)
                ? null
                : request.CustomDomain.Trim().ToLowerInvariant();

            if (newDomain != null && !string.Equals(newDomain, oldDomain, StringComparison.OrdinalIgnoreCase))
            {
                var domainTaken = await _db.Organizations
                    .AnyAsync(o => o.Id != id && o.CustomDomain != null && o.CustomDomain.ToLower() == newDomain && !o.IsDeleted, ct);
                if (domainTaken)
                    return Conflict(JsonModel<bool>.Error($"Custom domain '{newDomain}' is already in use.", 409));

                // Domain changed -> must be re-verified explicitly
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

            return Ok(JsonModel<bool>.Success(true, "Organization updated successfully."));
        }
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateTenantStatusRequest request, CancellationToken ct)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return NotFound(JsonModel<bool>.Error("Organization not found.", 404));

            org.Status = request.Status;
            org.IsActive = request.IsActive;
            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, org.CustomDomain);
            return Ok(JsonModel<bool>.Success(true, $"Organization status updated to {org.Status}."));
        }
    }

    [HttpPost("{id:guid}/verify-domain")]
    public async Task<IActionResult> VerifyDomain(Guid id, [FromBody] VerifyTenantDomainRequest request, CancellationToken ct)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return NotFound(JsonModel<bool>.Error("Organization not found.", 404));

            if (string.IsNullOrWhiteSpace(org.CustomDomain))
                return BadRequest(JsonModel<bool>.Error("Set a custom domain before toggling verification.", 400));

            org.IsCustomDomainVerified = request.IsVerified;
            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, org.CustomDomain);
            return Ok(JsonModel<bool>.Success(true, $"Custom domain verification set to {request.IsVerified}."));
        }
    }

    [HttpPost("{id:guid}/impersonate")]
    public async Task<IActionResult> Impersonate(Guid id, CancellationToken ct)
    {
        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdRaw, out var userId))
            return Unauthorized(JsonModel<LoginResponse>.Error("Invalid token.", 401));

        using (_tenantContext.BeginPlatformScope())
        {
            var response = await _authService.SwitchOrganizationAsync(userId, id, ct);
            if (response == null)
                return NotFound(JsonModel<LoginResponse>.Error("Organization not found or inactive.", 404));

            return Ok(JsonModel<LoginResponse>.Success(response, "Switched into organization scope."));
        }
    }
}
