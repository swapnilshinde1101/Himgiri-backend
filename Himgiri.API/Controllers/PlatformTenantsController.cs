using System.Security.Claims;
using Himgiri.API.Security;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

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
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;

    public PlatformTenantsController(
        IPlatformTenantService platformService,
        ITenantOnboardingService onboarding,
        IConfiguration config,
        IHostEnvironment env)
    {
        _platformService = platformService;
        _onboarding = onboarding;
        _config = config;
        _env = env;
    }

    [HttpGet("/api/platform/dashboard")]
    public async Task<IActionResult> GetDashboard(CancellationToken ct)
    {
        var result = await _platformService.GetDashboardAsync(ct);
        return StatusCode(result.StatusCode, result);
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

    [HttpGet("{id:guid}/audit-logs")]
    public async Task<IActionResult> GetAuditLogs(Guid id, CancellationToken ct)
    {
        var result = await _platformService.GetTenantAuditLogsAsync(id, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTenantRequest request, CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        var result = await _onboarding.CreateTenantAsync(request, ct, actorId, actorEmail);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateTenantRequest request, CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        var result = await _platformService.UpdateTenantAsync(id, request, ct, actorId, actorEmail);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateTenantStatusRequest request, CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        var result = await _platformService.UpdateTenantStatusAsync(id, request, ct, actorId, actorEmail);
        return StatusCode(result.StatusCode, result);
    }

    private (Guid? UserId, string? Email) GetActorClaims()
    {
        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Guid? userId = Guid.TryParse(userIdRaw, out var parsed) ? parsed : null;
        var email = User.FindFirstValue(ClaimTypes.Email);
        return (userId, email);
    }

    [HttpPost("{id:guid}/verify-domain")]
    public async Task<IActionResult> VerifyDomain(Guid id, [FromBody] VerifyTenantDomainRequest request, CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        var result = await _platformService.VerifyTenantDomainAsync(id, request, ct, actorId, actorEmail);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:guid}/impersonate")]
    public async Task<IActionResult> Impersonate(Guid id, CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        if (!actorId.HasValue)
            return Unauthorized(JsonModel<LoginResponse>.Error("Invalid token.", 401));

        var result = await _platformService.ImpersonateTenantAsync(actorId.Value, id, ct, actorEmail);
        if (result.StatusCode == 200 && result.Data is not null)
        {
            RefreshTokenCookieHelper.AppendRefreshTokenCookie(Request, Response, result.Data.RefreshToken, _config, _env);
            var safePayload = result.Data with { RefreshToken = string.Empty };
            return StatusCode(result.StatusCode, JsonModel<LoginResponse>.Success(safePayload, result.Message));
        }
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("/api/platform/exit-impersonation")]
    public async Task<IActionResult> ExitImpersonation(CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        if (!actorId.HasValue)
            return Unauthorized(JsonModel<LoginResponse>.Error("Invalid token.", 401));

        var orgClaimRaw = User.FindFirstValue("org_id");
        Guid? prevOrgId = Guid.TryParse(orgClaimRaw, out var parsedOrg) && parsedOrg != Guid.Empty ? parsedOrg : null;

        var result = await _platformService.ExitImpersonationAsync(actorId.Value, prevOrgId, ct, actorEmail);
        if (result.StatusCode == 200 && result.Data is not null)
        {
            RefreshTokenCookieHelper.AppendRefreshTokenCookie(Request, Response, result.Data.RefreshToken, _config, _env);
            var safePayload = result.Data with { RefreshToken = string.Empty };
            return StatusCode(result.StatusCode, JsonModel<LoginResponse>.Success(safePayload, result.Message));
        }
        return StatusCode(result.StatusCode, result);
    }
}
