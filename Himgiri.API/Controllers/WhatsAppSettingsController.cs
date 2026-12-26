using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
[Route("api/whatsapp-settings")]
public class WhatsAppSettingsController : BaseController
{
    private readonly ITenantSettingsService _settingsService;

    public WhatsAppSettingsController(ITenantSettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var result = await _settingsService.GetWhatsAppSettingsAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateWhatsAppSettingsRequest request, CancellationToken ct)
    {
        var result = await _settingsService.UpdateWhatsAppSettingsAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }
}
