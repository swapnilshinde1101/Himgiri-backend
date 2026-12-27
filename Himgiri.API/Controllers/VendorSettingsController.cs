using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

[Authorize(Policy = "SuperAdmin")]
public class VendorSettingsController : BaseController
{
    private readonly IVendorSettingsService _vendorSettingsService;

    public VendorSettingsController(IVendorSettingsService vendorSettingsService)
    {
        _vendorSettingsService = vendorSettingsService;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var result = await _vendorSettingsService.GetSettingsAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateVendorSettingsRequest request, CancellationToken ct)
    {
        var result = await _vendorSettingsService.UpdateSettingsAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }
}
