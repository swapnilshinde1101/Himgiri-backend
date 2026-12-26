using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Core.Security;
using Himgiri.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Manages per-tenant white-label branding, payment gateway credentials, and WhatsApp
/// notification configs inside the active organization scope. Encrypts reversible secrets
/// with ASP.NET Core Data Protection and never exposes raw secret values on reads.
/// </summary>
public sealed class TenantSettingsService : ITenantSettingsService
{
    private readonly HimgiriDbContext _db;
    private readonly ITenantResolverService _resolver;
    private readonly IDataProtector _paymentApiKeyProtector;
    private readonly IDataProtector _paymentWebhookProtector;
    private readonly IDataProtector _whatsAppApiKeyProtector;

    public TenantSettingsService(
        HimgiriDbContext db,
        ITenantResolverService resolver,
        IDataProtectionProvider dataProtectionProvider)
    {
        _db = db;
        _resolver = resolver;
        _paymentApiKeyProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.PaymentApiKey);
        _paymentWebhookProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.PaymentWebhookSecret);
        _whatsAppApiKeyProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.WhatsAppApiKey);
    }

    public async Task<JsonModel<BrandingSettingsDto>> GetBrandingSettingsAsync(CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<BrandingSettingsDto>.Error("Active organization context is required.");

        var branding = await _db.OrganizationBrandings.FirstOrDefaultAsync(b => !b.IsDeleted, ct);
        if (branding == null)
        {
            var org = await _db.Organizations
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == _db.CurrentOrganizationId && !o.IsDeleted, ct);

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

        return JsonModel<BrandingSettingsDto>.Success(MapBranding(branding));
    }

    public async Task<JsonModel<BrandingSettingsDto>> UpdateBrandingSettingsAsync(UpdateBrandingSettingsRequest request, CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<BrandingSettingsDto>.Error("Active organization context is required.");

        if (request == null || string.IsNullOrWhiteSpace(request.StorefrontTitle))
            return JsonModel<BrandingSettingsDto>.Error("Storefront title is required.");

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

        var org = await _db.Organizations
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == _db.CurrentOrganizationId, ct);
        _resolver.Invalidate(_db.CurrentOrganizationId, org?.Slug, org?.CustomDomain);

        return JsonModel<BrandingSettingsDto>.Success(MapBranding(branding), "Branding settings updated successfully.");
    }

    public async Task<JsonModel<PaymentSettingsDto>> GetPaymentSettingsAsync(string apiBaseUrl, CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<PaymentSettingsDto>.Error("Active organization context is required.");

        var cfg = await _db.OrganizationPaymentConfigs.FirstOrDefaultAsync(c => !c.IsDeleted, ct);
        if (cfg == null)
        {
            cfg = new OrganizationPaymentConfig
            {
                Id = Guid.NewGuid(),
                OrganizationId = _db.CurrentOrganizationId,
                PaymentMode = PaymentMode.PlatformManaged,
                Provider = "Jodo",
                IsEnabled = false,
                IsLiveMode = false,
                CreatedAt = DateTime.UtcNow
            };
            _db.OrganizationPaymentConfigs.Add(cfg);
            await _db.SaveChangesAsync(ct);
        }

        var orgSlug = await GetActiveOrgSlugAsync(ct);
        return JsonModel<PaymentSettingsDto>.Success(MapPayment(cfg, apiBaseUrl, orgSlug));
    }

    public async Task<JsonModel<PaymentSettingsDto>> UpdatePaymentSettingsAsync(UpdatePaymentSettingsRequest request, string apiBaseUrl, CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<PaymentSettingsDto>.Error("Active organization context is required.");

        if (request == null)
            return JsonModel<PaymentSettingsDto>.Error("Invalid request body.");

        var cfg = await _db.OrganizationPaymentConfigs.FirstOrDefaultAsync(c => !c.IsDeleted, ct);
        if (cfg == null)
        {
            cfg = new OrganizationPaymentConfig
            {
                Id = Guid.NewGuid(),
                OrganizationId = _db.CurrentOrganizationId,
                CreatedAt = DateTime.UtcNow
            };
            _db.OrganizationPaymentConfigs.Add(cfg);
        }

        cfg.PaymentMode = request.PaymentMode;
        cfg.Provider = string.IsNullOrWhiteSpace(request.Provider) ? "Jodo" : request.Provider.Trim();
        cfg.BaseUrl = string.IsNullOrWhiteSpace(request.BaseUrl) ? null : request.BaseUrl.Trim().TrimEnd('/');
        cfg.SubMerchantId = string.IsNullOrWhiteSpace(request.SubMerchantId) ? null : request.SubMerchantId.Trim();
        cfg.IsEnabled = request.IsEnabled;
        cfg.IsLiveMode = request.IsLiveMode;

        if (!string.IsNullOrWhiteSpace(request.ApiKey) && !request.ApiKey.Contains("•••"))
        {
            cfg.ApiKeyEncrypted = _paymentApiKeyProtector.Protect(request.ApiKey.Trim());
        }

        if (!string.IsNullOrWhiteSpace(request.WebhookSecret) && !request.WebhookSecret.Contains("•••"))
        {
            cfg.WebhookSecretEncrypted = _paymentWebhookProtector.Protect(request.WebhookSecret.Trim());
        }

        cfg.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var orgSlug = await GetActiveOrgSlugAsync(ct);
        return JsonModel<PaymentSettingsDto>.Success(MapPayment(cfg, apiBaseUrl, orgSlug), "Payment settings saved successfully.");
    }

    public async Task<JsonModel<WhatsAppSettingsDto>> GetWhatsAppSettingsAsync(CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<WhatsAppSettingsDto>.Error("Active organization context is required.");

        var cfg = await _db.OrganizationWhatsAppConfigs.FirstOrDefaultAsync(c => !c.IsDeleted, ct);
        if (cfg == null)
        {
            cfg = new OrganizationWhatsAppConfig
            {
                Id = Guid.NewGuid(),
                OrganizationId = _db.CurrentOrganizationId,
                Provider = "Simulated",
                IsEnabled = true,
                CreatedAt = DateTime.UtcNow
            };
            _db.OrganizationWhatsAppConfigs.Add(cfg);
            await _db.SaveChangesAsync(ct);
        }

        return JsonModel<WhatsAppSettingsDto>.Success(MapWhatsApp(cfg));
    }

    public async Task<JsonModel<WhatsAppSettingsDto>> UpdateWhatsAppSettingsAsync(UpdateWhatsAppSettingsRequest request, CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<WhatsAppSettingsDto>.Error("Active organization context is required.");

        if (request == null)
            return JsonModel<WhatsAppSettingsDto>.Error("Invalid request body.");

        var cfg = await _db.OrganizationWhatsAppConfigs.FirstOrDefaultAsync(c => !c.IsDeleted, ct);
        if (cfg == null)
        {
            cfg = new OrganizationWhatsAppConfig
            {
                Id = Guid.NewGuid(),
                OrganizationId = _db.CurrentOrganizationId,
                CreatedAt = DateTime.UtcNow
            };
            _db.OrganizationWhatsAppConfigs.Add(cfg);
        }

        cfg.Provider = string.IsNullOrWhiteSpace(request.Provider) ? "Simulated" : request.Provider.Trim();
        cfg.ApiUrl = string.IsNullOrWhiteSpace(request.ApiUrl) ? null : request.ApiUrl.Trim();
        cfg.PhoneNumberId = string.IsNullOrWhiteSpace(request.PhoneNumberId) ? null : request.PhoneNumberId.Trim();
        cfg.SenderName = string.IsNullOrWhiteSpace(request.SenderName) ? null : request.SenderName.Trim();
        cfg.IsEnabled = request.IsEnabled;

        if (!string.IsNullOrWhiteSpace(request.ApiKey) && !request.ApiKey.Contains("•••"))
        {
            cfg.ApiKeyEncrypted = _whatsAppApiKeyProtector.Protect(request.ApiKey.Trim());
        }

        cfg.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return JsonModel<WhatsAppSettingsDto>.Success(MapWhatsApp(cfg), "WhatsApp settings saved successfully.");
    }

    private Task<string> GetActiveOrgSlugAsync(CancellationToken ct)
    {
        return _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == _db.CurrentOrganizationId)
            .Select(o => o.Slug)
            .FirstOrDefaultAsync(ct)
            .ContinueWith(t => t.Result ?? string.Empty, ct);
    }

    private static BrandingSettingsDto MapBranding(OrganizationBranding b) => new(
        b.StorefrontTitle,
        b.LogoUrl,
        b.FaviconUrl,
        b.PrimaryColor,
        b.SecondaryColor,
        b.AccentColor,
        b.SupportEmail,
        b.SupportPhone,
        b.FooterText,
        b.InvoiceFooterNote
    );

    private static PaymentSettingsDto MapPayment(OrganizationPaymentConfig cfg, string apiBaseUrl, string orgSlug) => new(
        cfg.PaymentMode,
        cfg.Provider,
        cfg.BaseUrl,
        cfg.SubMerchantId,
        cfg.IsEnabled,
        cfg.IsLiveMode,
        HasApiKey: !string.IsNullOrWhiteSpace(cfg.ApiKeyEncrypted),
        HasWebhookSecret: !string.IsNullOrWhiteSpace(cfg.WebhookSecretEncrypted),
        WebhookUrl: $"{apiBaseUrl.TrimEnd('/')}/api/payments/webhook/{orgSlug}"
    );

    private static WhatsAppSettingsDto MapWhatsApp(OrganizationWhatsAppConfig cfg) => new(
        cfg.Provider,
        cfg.ApiUrl,
        cfg.PhoneNumberId,
        cfg.SenderName,
        cfg.IsEnabled,
        HasApiKey: !string.IsNullOrWhiteSpace(cfg.ApiKeyEncrypted)
    );
}
