using Himgiri.API.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Himgiri.Tests.Unit;

public class RefreshTokenCookieTests
{
    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Himgiri.API";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public void AppendRefreshTokenCookie_SetsHttpOnlySecureSameSiteLaxAndScopedPath()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("app.schoolkit.example");

        var config = BuildConfig(new() { ["AllowedOrigins"] = "https://app.schoolkit.example" });
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Production };

        RefreshTokenCookieHelper.AppendRefreshTokenCookie(ctx.Request, ctx.Response, "raw-secret-rt", config, env);

        var setCookie = ctx.Response.Headers.SetCookie.ToString();
        Assert.Contains("himgiri_rt=raw-secret-rt", setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ClearRefreshTokenCookie_ExpiresCookieAtAuthPath()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("app.schoolkit.example");

        var config = BuildConfig(new());
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Production };

        RefreshTokenCookieHelper.ClearRefreshTokenCookie(ctx.Request, ctx.Response, config, env);

        var setCookie = ctx.Response.Headers.SetCookie.ToString();
        Assert.Contains("himgiri_rt=", setCookie);
        Assert.Contains("path=/api/auth", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1970", setCookie);
    }

    [Fact]
    public void PassesCsrfCheck_MissingHeader_ReturnsFalse()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("app.schoolkit.example");
        ctx.Request.Headers.Origin = "https://app.schoolkit.example";

        var config = BuildConfig(new() { ["AllowedOrigins"] = "https://app.schoolkit.example" });
        Assert.False(RefreshTokenCookieHelper.PassesCsrfCheck(ctx.Request, config));
    }

    [Fact]
    public void PassesCsrfCheck_UntrustedOrigin_ReturnsFalse()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("app.schoolkit.example");
        ctx.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        ctx.Request.Headers.Origin = "https://evil.attacker.example";

        var config = BuildConfig(new() { ["AllowedOrigins"] = "https://app.schoolkit.example" });
        Assert.False(RefreshTokenCookieHelper.PassesCsrfCheck(ctx.Request, config));
    }

    [Fact]
    public void PassesCsrfCheck_TrustedOriginAndHeader_ReturnsTrue()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("app.schoolkit.example");
        ctx.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        ctx.Request.Headers.Origin = "https://app.schoolkit.example";

        var config = BuildConfig(new() { ["AllowedOrigins"] = "https://app.schoolkit.example" });
        Assert.True(RefreshTokenCookieHelper.PassesCsrfCheck(ctx.Request, config));
    }

    [Fact]
    public void PassesCsrfCheck_BaseDomainSubdomainAndHeader_ReturnsTrue()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("api.schoolkit.example");
        ctx.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        ctx.Request.Headers.Origin = "https://stxavier.schoolkit.example";

        var config = BuildConfig(new() { ["Saas:BaseDomain"] = "schoolkit.example" });
        Assert.True(RefreshTokenCookieHelper.PassesCsrfCheck(ctx.Request, config));
    }
}
