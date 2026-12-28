using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Himgiri.API.Middleware;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Himgiri.Tests.Unit;

public class PlatformOrglessJwtTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly TenantContext _tenantContext;
    private readonly IDisposable _platformScope;
    private readonly IConfiguration _config;
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _platformAdminId = Guid.NewGuid();
    private readonly Guid _regularUserId = Guid.NewGuid();

    public PlatformOrglessJwtTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<HimgiriDbContext>()
            .UseSqlite(_connection)
            .Options;

        _tenantContext = new TenantContext();
        _platformScope = _tenantContext.BeginPlatformScope();

        _db = new HimgiriDbContext(options, _tenantContext);
        _db.Database.EnsureCreated();

        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "SuperSecretUnitTestKey_AtLeast32CharsLong!",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience"
            })
            .Build();

        _db.Organizations.Add(new Organization
        {
            Id = _orgId,
            Name = "School One",
            Slug = "school-one",
            Status = OrganizationStatus.Active,
            PlanTier = "Standard",
            IsActive = true
        });

        // PlatformSuperAdmin with ZERO UserOrganizationRole rows
        _db.AdminUsers.AddRange(
            new AdminUser
            {
                Id = _platformAdminId,
                Name = "Orgless Platform Owner",
                Email = "owner@kitflow.test",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass1!", 4),
                Role = AdminRole.SuperAdmin,
                IsActive = true,
                IsPlatformSuperAdmin = true,
                PermissionVersion = 1
            },
            new AdminUser
            {
                Id = _regularUserId,
                Name = "Orphan Tenant User",
                Email = "orphan@school.test",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass1!", 4),
                Role = AdminRole.OrderManager,
                IsActive = true,
                IsPlatformSuperAdmin = false,
                PermissionVersion = 1
            });

        _db.SaveChanges();
    }

    public void Dispose()
    {
        _platformScope.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task OrglessPlatformAdmin_CanLoginRefreshImpersonateAndExitCleanly()
    {
        var auth = new AuthService(_db, _config, NullLogger<AuthService>.Instance);

        // 1. Login without any UserOrganizationRole row
        var login = await auth.LoginAsync(new LoginRequest("owner@kitflow.test", "StrongPass1!"));
        Assert.NotNull(login);
        Assert.True(login!.IsPlatformSuperAdmin);
        Assert.Null(login.ActiveOrganizationId);
        Assert.Null(login.ActiveOrganizationSlug);
        Assert.Null(login.ActiveOrganizationName);
        Assert.False(login.IsImpersonated);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(login.Token);
        Assert.Null(jwt.Claims.FirstOrDefault(c => c.Type == "org_id"));
        Assert.Equal("true", jwt.Claims.FirstOrDefault(c => c.Type == "is_platform_admin")?.Value);

        // 2. Refresh preserves org-less platform JWT
        var refreshed = await auth.RefreshAsync(login.RefreshToken);
        Assert.NotNull(refreshed);
        Assert.Null(refreshed!.ActiveOrganizationId);
        var jwtRefreshed = new JwtSecurityTokenHandler().ReadJwtToken(refreshed.Token);
        Assert.Null(jwtRefreshed.Claims.FirstOrDefault(c => c.Type == "org_id"));

        // 3. Regular user without any org membership still cannot log in
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            auth.LoginAsync(new LoginRequest("orphan@school.test", "StrongPass1!")));

        // 4. Impersonate School One -> ExitImpersonation returns to org-less session + logs audit
        var resolver = new TenantResolverService(_db, new MemoryCache(new MemoryCacheOptions()), _config);
        var platformService = new PlatformTenantService(_db, _tenantContext, resolver, auth);

        var imp = await platformService.ImpersonateTenantAsync(_platformAdminId, _orgId, actorEmail: "owner@kitflow.test");
        Assert.Equal(200, imp.StatusCode);
        Assert.Equal(_orgId, imp.Data!.ActiveOrganizationId);
        Assert.True(imp.Data.IsImpersonated);

        var exit = await platformService.ExitImpersonationAsync(_platformAdminId, _orgId, actorEmail: "owner@kitflow.test");
        Assert.Equal(200, exit.StatusCode);
        Assert.Null(exit.Data!.ActiveOrganizationId);
        Assert.False(exit.Data.IsImpersonated);

        var exitJwt = new JwtSecurityTokenHandler().ReadJwtToken(exit.Data.Token);
        Assert.Null(exitJwt.Claims.FirstOrDefault(c => c.Type == "org_id"));

        var logs = await platformService.GetTenantAuditLogsAsync(_orgId);
        Assert.Contains(logs.Data!, l => l.Action == "ExitedImpersonation");
    }

    [Fact]
    public async Task TenantResolutionMiddleware_AllowsOrglessPlatformAdminOnAuthValidate_BlocksNonPlatform()
    {
        var called = false;
        var middleware = new TenantResolutionMiddleware(_ =>
        {
            called = true;
            return Task.CompletedTask;
        }, NullLogger<TenantResolutionMiddleware>.Instance);

        var resolver = new TenantResolverService(_db, new MemoryCache(new MemoryCacheOptions()), _config);

        DefaultHttpContext BuildCtx(Guid userId, bool isPlatform, string path)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Path = path;
            ctx.Response.Body = new MemoryStream();
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, userId.ToString()),
                new("pv", "1")
            };
            if (isPlatform) claims.Add(new("is_platform_admin", "true"));
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
            return ctx;
        }

        // Org-less PlatformSuperAdmin allowed on /api/auth/validate
        var okCtx = BuildCtx(_platformAdminId, true, "/api/auth/validate");
        await middleware.InvokeAsync(okCtx, _tenantContext, resolver, _db);
        Assert.True(called);

        // Non-platform user without org_id still rejected on /api/auth/validate
        called = false;
        var badCtx = BuildCtx(_regularUserId, false, "/api/auth/validate");
        await middleware.InvokeAsync(badCtx, _tenantContext, resolver, _db);
        Assert.False(called);
        Assert.Equal(401, badCtx.Response.StatusCode);
    }

    [Fact]
    public async Task CreatePlatformOperatorAsync_CreatesZeroMemberships()
    {
        var ops = new PlatformOperationsService(_db, _tenantContext, NullLogger<PlatformOperationsService>.Instance);
        var created = await ops.CreatePlatformOperatorAsync(
            new CreatePlatformOperatorRequest("Pure Platform Op", "pureop@kitflow.test", "StrongPass2!"),
            _platformAdminId,
            "owner@kitflow.test");

        Assert.Equal(201, created.StatusCode);
        Assert.Equal(0, created.Data!.OrganizationCount);

        var membershipCount = await _db.UserOrganizationRoles.CountAsync(m => m.UserId == created.Data.Id);
        Assert.Equal(0, membershipCount);
    }
}
