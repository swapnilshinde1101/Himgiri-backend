using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

/// <summary>
/// Public storefront tenant discovery endpoint. Returns ONLY non-sensitive display
/// branding and status — never payment keys, SMTP credentials, or tenant internals.
/// </summary>
[Route("api/public/tenants")]
[AllowAnonymous]
public class PublicTenantsController : BaseController
{
    private readonly IPlatformTenantService _platformService;

    public PublicTenantsController(IPlatformTenantService platformService)
    {
        _platformService = platformService;
    }

    [HttpGet("resolve")]
    public async Task<IActionResult> Resolve([FromQuery] string? host, [FromQuery] string? slug, CancellationToken ct)
    {
        var result = await _platformService.ResolvePublicTenantAsync(host, slug, Request.Host.Value ?? string.Empty, ct);
        return StatusCode(result.StatusCode, result);
    }
}
