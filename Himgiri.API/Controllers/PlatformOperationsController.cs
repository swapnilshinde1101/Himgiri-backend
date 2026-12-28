using System.Security.Claims;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

/// <summary>
/// Cross-tenant observability, support, and operator management API for PlatformSuperAdmin.
/// </summary>
[Route("api/platform")]
[Authorize(Policy = "PlatformSuperAdmin")]
public class PlatformOperationsController : BaseController
{
    private readonly IPlatformOperationsService _opsService;

    public PlatformOperationsController(IPlatformOperationsService opsService)
    {
        _opsService = opsService;
    }

    [HttpGet("tenants/{id:guid}/health")]
    public async Task<IActionResult> GetTenantHealth(Guid id, CancellationToken ct)
    {
        var result = await _opsService.GetTenantHealthAsync(id, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("tenants/{id:guid}/staff")]
    public async Task<IActionResult> GetTenantStaff(Guid id, CancellationToken ct)
    {
        var result = await _opsService.GetTenantStaffAsync(id, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("tenants/{id:guid}/staff/{userId:guid}/unlock")]
    public async Task<IActionResult> UnlockTenantStaff(Guid id, Guid userId, CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        var result = await _opsService.UnlockTenantStaffAsync(id, userId, actorId, actorEmail, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("tenants/{id:guid}/staff/{userId:guid}/reset-password")]
    public async Task<IActionResult> ResetTenantStaffPassword(
        Guid id,
        Guid userId,
        [FromBody] PlatformResetPasswordRequest request,
        CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        var result = await _opsService.ResetTenantStaffPasswordAsync(id, userId, request, actorId, actorEmail, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("errors")]
    public async Task<IActionResult> GetErrorLogs(
        [FromQuery] Guid? organizationId,
        [FromQuery] int? statusCode,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var result = await _opsService.GetErrorLogsAsync(organizationId, statusCode, search, page, pageSize, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("audit-logs")]
    public async Task<IActionResult> GetGlobalAuditLogs(
        [FromQuery] Guid? organizationId,
        [FromQuery] string? action,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var result = await _opsService.GetGlobalAuditLogsAsync(organizationId, action, search, page, pageSize, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("admins")]
    public async Task<IActionResult> GetOperators(CancellationToken ct)
    {
        var result = await _opsService.GetPlatformOperatorsAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("admins")]
    public async Task<IActionResult> CreateOperator([FromBody] CreatePlatformOperatorRequest request, CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        var result = await _opsService.CreatePlatformOperatorAsync(request, actorId, actorEmail, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("admins/{id:guid}/status")]
    public async Task<IActionResult> UpdateOperatorStatus(
        Guid id,
        [FromBody] UpdatePlatformOperatorStatusRequest request,
        CancellationToken ct)
    {
        var (actorId, actorEmail) = GetActorClaims();
        if (!actorId.HasValue)
            return Unauthorized(JsonModel<bool>.Error("Invalid token.", 401));

        var result = await _opsService.UpdatePlatformOperatorStatusAsync(id, request, actorId.Value, actorEmail, ct);
        return StatusCode(result.StatusCode, result);
    }

    private (Guid? UserId, string? Email) GetActorClaims()
    {
        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Guid? userId = Guid.TryParse(userIdRaw, out var parsed) ? parsed : null;
        var email = User.FindFirstValue(ClaimTypes.Email);
        return (userId, email);
    }
}
