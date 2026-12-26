using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
[Route("api/branding-settings")]
public class BrandingSettingsController : BaseController
{
    private readonly ITenantSettingsService _settingsService;

    public BrandingSettingsController(ITenantSettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var result = await _settingsService.GetBrandingSettingsAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateBrandingSettingsRequest request, CancellationToken ct)
    {
        var result = await _settingsService.UpdateBrandingSettingsAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }
}
