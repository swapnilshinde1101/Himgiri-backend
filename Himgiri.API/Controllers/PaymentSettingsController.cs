using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
[Route("api/payment-settings")]
public class PaymentSettingsController : BaseController
{
    private readonly ITenantSettingsService _settingsService;
    private readonly IConfiguration _config;

    public PaymentSettingsController(ITenantSettingsService settingsService, IConfiguration config)
    {
        _settingsService = settingsService;
        _config = config;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var apiBase = _config["App:ApiBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}";
        var result = await _settingsService.GetPaymentSettingsAsync(apiBase, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdatePaymentSettingsRequest request, CancellationToken ct)
    {
        var apiBase = _config["App:ApiBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}";
        var result = await _settingsService.UpdatePaymentSettingsAsync(request, apiBase, ct);
        return StatusCode(result.StatusCode, result);
    }
}
