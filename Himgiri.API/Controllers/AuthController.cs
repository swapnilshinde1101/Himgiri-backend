using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Himgiri.API.Controllers;

[Route("api/auth")]
public class AuthController : BaseController
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("AuthPolicy")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        try
        {
            var result = await _authService.LoginAsync(request, ct);

            if (result is null)
                return ErrorResponse("Invalid email or password.", 401);

            return OkResponse(result, "Login successful.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return ErrorResponse(ex.Message, 401);
        }
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("AuthPolicy")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        var result = await _authService.RefreshAsync(request.RefreshToken, ct);

        if (result is null)
            return ErrorResponse("Session expired. Please log in again.", 401);

        return OkResponse(result, "Token refreshed.");
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        await _authService.RevokeRefreshTokenAsync(request.RefreshToken, ct);
        return OkResponse<object?>(null, "Logged out.");
    }

    [HttpPost("switch-organization")]
    [Authorize]
    public async Task<IActionResult> SwitchOrganization([FromBody] SwitchOrganizationRequest request, CancellationToken ct)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
            return ErrorResponse("Invalid authentication token.", 401);

        try
        {
            var result = await _authService.SwitchOrganizationAsync(userId, request.OrganizationId, ct);
            if (result is null)
                return ErrorResponse("You do not have access to this organization.", 403);

            return OkResponse(result, "Organization switched successfully.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return ErrorResponse(ex.Message, 403);
        }
    }

    /// <summary>
    /// Checks if the current token is valid and the server is alive.
    /// </summary>
    [HttpGet("validate")]
    [Authorize]
    public IActionResult ValidateToken()
    {
        return OkResponse(new { valid = true, time = DateTime.UtcNow }, "Session is active.");
    }
}
