using Himgiri.Core.DTOs;
using Himgiri.Core.Enums;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.API.Controllers;

/// <summary>
/// Public storefront tenant discovery endpoint. Returns ONLY non-sensitive display
/// branding and status — never payment keys, SMTP credentials, or tenant internals.
/// </summary>
[ApiController]
[Route("api/public/tenants")]
[AllowAnonymous]
public class PublicTenantsController : BaseController
{
    private readonly ITenantResolverService _resolver;
    private readonly HimgiriDbContext _db;

    public PublicTenantsController(ITenantResolverService resolver, HimgiriDbContext db)
    {
        _resolver = resolver;
        _db = db;
    }

    [HttpGet("resolve")]
    public async Task<IActionResult> Resolve([FromQuery] string? host, [FromQuery] string? slug, CancellationToken ct)
    {
        ResolvedTenantInfo? resolved = null;

        if (!string.IsNullOrWhiteSpace(slug))
        {
            resolved = await _resolver.ResolveBySlugAsync(slug, ct);
        }
        else if (!string.IsNullOrWhiteSpace(host))
        {
            resolved = await _resolver.ResolveByHostAsync(host, ct);
        }
        else
        {
            resolved = await _resolver.ResolveByHostAsync(Request.Host.Value ?? string.Empty, ct);
        }

        if (resolved == null || !resolved.IsActive)
        {
            return NotFound(JsonModel<PublicTenantResolveDto>.Error("Store not found.", 404));
        }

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

        return Ok(JsonModel<PublicTenantResolveDto>.Success(dto));
    }
}
