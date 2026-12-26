using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Models;
using Himgiri.Core.Security;
using Himgiri.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
[Route("api/payment-settings")]
public class PaymentSettingsController : BaseController
{
    private readonly HimgiriDbContext _db;
    private readonly IConfiguration _config;
    private readonly IDataProtector _apiKeyProtector;
    private readonly IDataProtector _webhookSecretProtector;

    public PaymentSettingsController(
        HimgiriDbContext db,
        IConfiguration config,
        IDataProtectionProvider dataProtectionProvider)
    {
        _db = db;
        _config = config;
        _apiKeyProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.PaymentApiKey);
        _webhookSecretProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.PaymentWebhookSecret);
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return BadRequest(JsonModel<PaymentSettingsDto>.Error("Active organization context is required."));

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

        var orgSlug = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == _db.CurrentOrganizationId)
            .Select(o => o.Slug)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var apiBase = (_config["App:ApiBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');

        var dto = new PaymentSettingsDto(
            cfg.PaymentMode,
            cfg.Provider,
            cfg.BaseUrl,
            cfg.SubMerchantId,
            cfg.IsEnabled,
            cfg.IsLiveMode,
            HasApiKey: !string.IsNullOrWhiteSpace(cfg.ApiKeyEncrypted),
            HasWebhookSecret: !string.IsNullOrWhiteSpace(cfg.WebhookSecretEncrypted),
            WebhookUrl: $"{apiBase}/api/payments/webhook/{orgSlug}"
        );

        return Ok(JsonModel<PaymentSettingsDto>.Success(dto));
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdatePaymentSettingsRequest request, CancellationToken ct)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return BadRequest(JsonModel<PaymentSettingsDto>.Error("Active organization context is required."));

        if (request == null)
            return BadRequest(JsonModel<PaymentSettingsDto>.Error("Invalid request body."));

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
            cfg.ApiKeyEncrypted = _apiKeyProtector.Protect(request.ApiKey.Trim());
        }

        if (!string.IsNullOrWhiteSpace(request.WebhookSecret) && !request.WebhookSecret.Contains("•••"))
        {
            cfg.WebhookSecretEncrypted = _webhookSecretProtector.Protect(request.WebhookSecret.Trim());
        }

        cfg.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var orgSlug = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == _db.CurrentOrganizationId)
            .Select(o => o.Slug)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var apiBase = (_config["App:ApiBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');

        var dto = new PaymentSettingsDto(
            cfg.PaymentMode,
            cfg.Provider,
            cfg.BaseUrl,
            cfg.SubMerchantId,
            cfg.IsEnabled,
            cfg.IsLiveMode,
            HasApiKey: !string.IsNullOrWhiteSpace(cfg.ApiKeyEncrypted),
            HasWebhookSecret: !string.IsNullOrWhiteSpace(cfg.WebhookSecretEncrypted),
            WebhookUrl: $"{apiBase}/api/payments/webhook/{orgSlug}"
        );

        return Ok(JsonModel<PaymentSettingsDto>.Success(dto, "Payment settings saved successfully."));
    }
}
