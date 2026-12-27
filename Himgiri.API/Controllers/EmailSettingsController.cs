using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
[Route("api/email-settings")]
public class EmailSettingsController : BaseController
{
    private readonly IEmailSettingsService _emailSettingsService;

    public EmailSettingsController(IEmailSettingsService emailSettingsService)
    {
        _emailSettingsService = emailSettingsService;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var result = await _emailSettingsService.GetSettingsAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateEmailSettingsRequest request, CancellationToken ct)
    {
        var result = await _emailSettingsService.UpdateSettingsAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("test")]
    public async Task<IActionResult> TestConnection([FromBody] TestEmailRequest request, CancellationToken ct)
    {
        var result = await _emailSettingsService.TestConnectionAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }
}
