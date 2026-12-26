using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Models;
using Himgiri.Core.Security;
using Himgiri.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
[Route("api/whatsapp-settings")]
public class WhatsAppSettingsController : BaseController
{
    private readonly HimgiriDbContext _db;
    private readonly IDataProtector _apiKeyProtector;

    public WhatsAppSettingsController(HimgiriDbContext db, IDataProtectionProvider dataProtectionProvider)
    {
        _db = db;
        _apiKeyProtector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.WhatsAppApiKey);
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return BadRequest(JsonModel<WhatsAppSettingsDto>.Error("Active organization context is required."));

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

        var dto = new WhatsAppSettingsDto(
            cfg.Provider,
            cfg.ApiUrl,
            cfg.PhoneNumberId,
            cfg.SenderName,
            cfg.IsEnabled,
            HasApiKey: !string.IsNullOrWhiteSpace(cfg.ApiKeyEncrypted)
        );

        return Ok(JsonModel<WhatsAppSettingsDto>.Success(dto));
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateWhatsAppSettingsRequest request, CancellationToken ct)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return BadRequest(JsonModel<WhatsAppSettingsDto>.Error("Active organization context is required."));

        if (request == null)
            return BadRequest(JsonModel<WhatsAppSettingsDto>.Error("Invalid request body."));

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
            cfg.ApiKeyEncrypted = _apiKeyProtector.Protect(request.ApiKey.Trim());
        }

        cfg.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var dto = new WhatsAppSettingsDto(
            cfg.Provider,
            cfg.ApiUrl,
            cfg.PhoneNumberId,
            cfg.SenderName,
            cfg.IsEnabled,
            HasApiKey: !string.IsNullOrWhiteSpace(cfg.ApiKeyEncrypted)
        );

        return Ok(JsonModel<WhatsAppSettingsDto>.Success(dto, "WhatsApp settings saved successfully."));
    }
}
