using System.Security.Claims;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

/// <summary>
/// Manages global SaaS platform branding (AppName, logo, tagline, footer attribution, alert email).
/// Public read endpoint returns only non-sensitive display values; updates require PlatformSuperAdmin.
/// </summary>
[Route("api/platform/settings")]
[Authorize(Policy = "PlatformSuperAdmin")]
public class PlatformSettingsController : BaseController
{
    private readonly IPlatformSettingsService _settingsService;

    public PlatformSettingsController(IPlatformSettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    [AllowAnonymous]
    [HttpGet("/api/public/platform-branding")]
    public async Task<IActionResult> GetPublicBranding(CancellationToken ct)
    {
        var dto = await _settingsService.GetPublicBrandingAsync(ct);
        return OkResponse(dto);
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var result = await _settingsService.GetSettingsAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdatePlatformSettingsRequest request, CancellationToken ct)
    {
        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Guid? actorUserId = Guid.TryParse(userIdRaw, out var parsed) ? parsed : null;
        var actorEmail = User.FindFirstValue(ClaimTypes.Email);

        var result = await _settingsService.UpdateSettingsAsync(request, ct, actorUserId, actorEmail);
        return StatusCode(result.StatusCode, result);
    }
}
