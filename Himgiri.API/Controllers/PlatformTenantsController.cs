using System.Security.Claims;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

/// <summary>
/// Platform-operator tenant administration API. Strictly restricted to PlatformSuperAdmin.
/// </summary>
[Route("api/platform/tenants")]
[Authorize(Policy = "PlatformSuperAdmin")]
public class PlatformTenantsController : BaseController
{
    private readonly IPlatformTenantService _platformService;
    private readonly ITenantOnboardingService _onboarding;

    public PlatformTenantsController(
        IPlatformTenantService platformService,
        ITenantOnboardingService onboarding)
    {
        _platformService = platformService;
        _onboarding = onboarding;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var result = await _platformService.GetAllTenantsAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var result = await _platformService.GetTenantByIdAsync(id, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTenantRequest request, CancellationToken ct)
    {
        var result = await _onboarding.CreateTenantAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateTenantRequest request, CancellationToken ct)
    {
        var result = await _platformService.UpdateTenantAsync(id, request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateTenantStatusRequest request, CancellationToken ct)
    {
        var result = await _platformService.UpdateTenantStatusAsync(id, request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:guid}/verify-domain")]
    public async Task<IActionResult> VerifyDomain(Guid id, [FromBody] VerifyTenantDomainRequest request, CancellationToken ct)
    {
        var result = await _platformService.VerifyTenantDomainAsync(id, request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:guid}/impersonate")]
    public async Task<IActionResult> Impersonate(Guid id, CancellationToken ct)
    {
        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdRaw, out var userId))
            return Unauthorized(JsonModel<LoginResponse>.Error("Invalid token.", 401));

        var result = await _platformService.ImpersonateTenantAsync(userId, id, ct);
        return StatusCode(result.StatusCode, result);
    }
}
