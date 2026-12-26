using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
[Route("api/branding-settings")]
public class BrandingSettingsController : BaseController
{
    private readonly HimgiriDbContext _db;
    private readonly ITenantResolverService _resolver;

    public BrandingSettingsController(HimgiriDbContext db, ITenantResolverService resolver)
    {
        _db = db;
        _resolver = resolver;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return BadRequest(JsonModel<BrandingSettingsDto>.Error("Active organization context is required."));

        var branding = await _db.OrganizationBrandings.FirstOrDefaultAsync(b => !b.IsDeleted, ct);
        if (branding == null)
        {
            var org = await _db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == _db.CurrentOrganizationId && !o.IsDeleted, ct);
            branding = new OrganizationBranding
            {
                Id = Guid.NewGuid(),
                OrganizationId = _db.CurrentOrganizationId,
                StorefrontTitle = org?.Name ?? string.Empty,
                PrimaryColor = "#0F172A",
                SecondaryColor = "#4F46E5",
                AccentColor = "#10B981",
                CreatedAt = DateTime.UtcNow
            };
            _db.OrganizationBrandings.Add(branding);
            await _db.SaveChangesAsync(ct);
        }

        var dto = new BrandingSettingsDto(
            branding.StorefrontTitle,
            branding.LogoUrl,
            branding.FaviconUrl,
            branding.PrimaryColor,
            branding.SecondaryColor,
            branding.AccentColor,
            branding.SupportEmail,
            branding.SupportPhone,
            branding.FooterText,
            branding.InvoiceFooterNote
        );

        return Ok(JsonModel<BrandingSettingsDto>.Success(dto));
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateBrandingSettingsRequest request, CancellationToken ct)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return BadRequest(JsonModel<BrandingSettingsDto>.Error("Active organization context is required."));

        if (request == null || string.IsNullOrWhiteSpace(request.StorefrontTitle))
            return BadRequest(JsonModel<BrandingSettingsDto>.Error("Storefront title is required."));

        var branding = await _db.OrganizationBrandings.FirstOrDefaultAsync(b => !b.IsDeleted, ct);
        if (branding == null)
        {
            branding = new OrganizationBranding
            {
                Id = Guid.NewGuid(),
                OrganizationId = _db.CurrentOrganizationId,
                CreatedAt = DateTime.UtcNow
            };
            _db.OrganizationBrandings.Add(branding);
        }

        branding.StorefrontTitle = request.StorefrontTitle.Trim();
        branding.LogoUrl = string.IsNullOrWhiteSpace(request.LogoUrl) ? null : request.LogoUrl.Trim();
        branding.FaviconUrl = string.IsNullOrWhiteSpace(request.FaviconUrl) ? null : request.FaviconUrl.Trim();
        branding.PrimaryColor = string.IsNullOrWhiteSpace(request.PrimaryColor) ? "#0F172A" : request.PrimaryColor.Trim();
        branding.SecondaryColor = string.IsNullOrWhiteSpace(request.SecondaryColor) ? "#4F46E5" : request.SecondaryColor.Trim();
        branding.AccentColor = string.IsNullOrWhiteSpace(request.AccentColor) ? "#10B981" : request.AccentColor.Trim();
        branding.SupportEmail = string.IsNullOrWhiteSpace(request.SupportEmail) ? null : request.SupportEmail.Trim();
        branding.SupportPhone = string.IsNullOrWhiteSpace(request.SupportPhone) ? null : request.SupportPhone.Trim();
        branding.FooterText = string.IsNullOrWhiteSpace(request.FooterText) ? null : request.FooterText.Trim();
        branding.InvoiceFooterNote = string.IsNullOrWhiteSpace(request.InvoiceFooterNote) ? null : request.InvoiceFooterNote.Trim();
        branding.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        var org = await _db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == _db.CurrentOrganizationId, ct);
        _resolver.Invalidate(_db.CurrentOrganizationId, org?.Slug, org?.CustomDomain);

        var dto = new BrandingSettingsDto(
            branding.StorefrontTitle,
            branding.LogoUrl,
            branding.FaviconUrl,
            branding.PrimaryColor,
            branding.SecondaryColor,
            branding.AccentColor,
            branding.SupportEmail,
            branding.SupportPhone,
            branding.FooterText,
            branding.InvoiceFooterNote
        );

        return Ok(JsonModel<BrandingSettingsDto>.Success(dto, "Branding settings updated successfully."));
    }
}
