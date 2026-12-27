using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Himgiri.API.Security;

public static class RefreshTokenCookieHelper
{
    public const string CookieName = "himgiri_rt";
    public const string CookiePath = "/api/auth";
    public const string CsrfHeaderName = "X-Requested-With";
    public const string CsrfHeaderValue = "XMLHttpRequest";
    private static readonly TimeSpan CookieMaxAge = TimeSpan.FromDays(7);

    public static void AppendRefreshTokenCookie(
        HttpRequest request,
        HttpResponse response,
        string refreshToken,
        IConfiguration config,
        IHostEnvironment env)
    {
        var options = BuildCookieOptions(request, config, env, includeExpiry: true);
        response.Cookies.Append(CookieName, refreshToken, options);
    }

    public static void ClearRefreshTokenCookie(
        HttpRequest request,
        HttpResponse response,
        IConfiguration config,
        IHostEnvironment env)
    {
        var options = BuildCookieOptions(request, config, env, includeExpiry: false);
        response.Cookies.Delete(CookieName, options);
    }

    public static string? GetRefreshTokenFromCookie(HttpRequest request)
    {
        return request.Cookies.TryGetValue(CookieName, out var token) && !string.IsNullOrWhiteSpace(token)
            ? token
            : null;
    }

    /// <summary>
    /// Guards cookie-authenticated endpoints (/api/auth/refresh, /api/auth/logout) against CSRF.
    /// Requires the non-simple X-Requested-With header and validates Origin when present.
    /// </summary>
    public static bool PassesCsrfCheck(HttpRequest request, IConfiguration config)
    {
        if (!request.Headers.TryGetValue(CsrfHeaderName, out var headerValues) ||
            !string.Equals(headerValues.ToString(), CsrfHeaderValue, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (request.Headers.TryGetValue("Origin", out var originValues))
        {
            var origin = originValues.ToString();
            if (!string.IsNullOrWhiteSpace(origin) && !IsTrustedOrigin(origin, request, config))
            {
                return false;
            }
        }

        return true;
    }

    private static CookieOptions BuildCookieOptions(
        HttpRequest request,
        IConfiguration config,
        IHostEnvironment env,
        bool includeExpiry)
    {
        var sameSite = ParseSameSite(config["Auth:CookieSameSite"]);
        var isSecure = request.IsHttps || !env.IsDevelopment() || sameSite == SameSiteMode.None;
        var domain = config["Auth:CookieDomain"]?.Trim();

        var options = new CookieOptions
        {
            HttpOnly = true,
            Secure = isSecure,
            SameSite = sameSite,
            Path = CookiePath,
            IsEssential = true,
        };

        if (!string.IsNullOrWhiteSpace(domain))
        {
            options.Domain = domain;
        }

        if (includeExpiry)
        {
            options.MaxAge = CookieMaxAge;
        }

        return options;
    }

    private static SameSiteMode ParseSameSite(string? raw)
    {
        if (string.Equals(raw, "None", StringComparison.OrdinalIgnoreCase))
            return SameSiteMode.None;
        if (string.Equals(raw, "Strict", StringComparison.OrdinalIgnoreCase))
            return SameSiteMode.Strict;
        return SameSiteMode.Lax;
    }

    private static bool IsTrustedOrigin(string origin, HttpRequest request, IConfiguration config)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
            return false;

        var requestOrigin = $"{request.Scheme}://{request.Host}";
        if (string.Equals(origin, requestOrigin, StringComparison.OrdinalIgnoreCase))
            return true;

        var allowedOrigins = (config["AllowedOrigins"] ?? "http://localhost:5173")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (allowedOrigins.Any(o => string.Equals(o, origin, StringComparison.OrdinalIgnoreCase)))
            return true;

        if (uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        var baseDomain = config["Saas:BaseDomain"]?.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(baseDomain) &&
            (string.Equals(uri.Host, baseDomain, StringComparison.OrdinalIgnoreCase) ||
             uri.Host.EndsWith($".{baseDomain}", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }
}
