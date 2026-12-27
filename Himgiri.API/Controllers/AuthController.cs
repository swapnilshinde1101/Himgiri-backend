using Himgiri.API.Security;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Himgiri.API.Controllers;

[Route("api/auth")]
public class AuthController : BaseController
{
    private readonly IAuthService _authService;
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;

    public AuthController(IAuthService authService, IConfiguration config, IHostEnvironment env)
    {
        _authService = authService;
        _config = config;
        _env = env;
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

            RefreshTokenCookieHelper.AppendRefreshTokenCookie(Request, Response, result.RefreshToken, _config, _env);
            return OkResponse(result with { RefreshToken = string.Empty }, "Login successful.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return ErrorResponse(ex.Message, 401);
        }
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("AuthPolicy")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest? request, CancellationToken ct)
    {
        var cookieToken = RefreshTokenCookieHelper.GetRefreshTokenFromCookie(Request);
        if (cookieToken is not null && !RefreshTokenCookieHelper.PassesCsrfCheck(Request, _config))
            return ErrorResponse("Invalid CSRF verification header or origin.", 403);

        var refreshToken = cookieToken ?? request?.RefreshToken;
        if (string.IsNullOrWhiteSpace(refreshToken))
            return ErrorResponse("Session expired. Please log in again.", 401);

        var result = await _authService.RefreshAsync(refreshToken, ct);

        if (result is null)
        {
            RefreshTokenCookieHelper.ClearRefreshTokenCookie(Request, Response, _config, _env);
            return ErrorResponse("Session expired. Please log in again.", 401);
        }

        RefreshTokenCookieHelper.AppendRefreshTokenCookie(Request, Response, result.RefreshToken, _config, _env);
        return OkResponse(result with { RefreshToken = string.Empty }, "Token refreshed.");
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout([FromBody] RefreshTokenRequest? request, CancellationToken ct)
    {
        var cookieToken = RefreshTokenCookieHelper.GetRefreshTokenFromCookie(Request);
        if (cookieToken is not null && !RefreshTokenCookieHelper.PassesCsrfCheck(Request, _config))
            return ErrorResponse("Invalid CSRF verification header or origin.", 403);

        var refreshToken = cookieToken ?? request?.RefreshToken;
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            await _authService.RevokeRefreshTokenAsync(refreshToken, ct);
        }

        RefreshTokenCookieHelper.ClearRefreshTokenCookie(Request, Response, _config, _env);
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

            RefreshTokenCookieHelper.AppendRefreshTokenCookie(Request, Response, result.RefreshToken, _config, _env);
            return OkResponse(result with { RefreshToken = string.Empty }, "Organization switched successfully.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return ErrorResponse(ex.Message, 403);
        }
    }

    [HttpPost("change-password")]
    [Authorize]
    [EnableRateLimiting("AuthPolicy")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
            return ErrorResponse("Invalid authentication token.", 401);

        var result = await _authService.ChangePasswordAsync(userId, request, ct);
        if (result.StatusCode == 200)
        {
            RefreshTokenCookieHelper.ClearRefreshTokenCookie(Request, Response, _config, _env);
        }

        return StatusCode(result.StatusCode, result);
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
