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

public class PlatformSecurityHardeningTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly TenantContext _tenantContext;
    private readonly IDisposable _platformScope;
    private readonly IConfiguration _config;
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _platformAdminId = Guid.NewGuid();
    private readonly Guid _tenantAdminId = Guid.NewGuid();

    public PlatformSecurityHardeningTests()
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
            Name = "Security Test School",
            Slug = "sec-school",
            CustomDomain = "store.secschool.test",
            Status = OrganizationStatus.Active,
            PlanTier = "Standard",
            IsActive = true
        });

        _db.AdminUsers.AddRange(
            new AdminUser
            {
                Id = _platformAdminId,
                Name = "Platform Owner",
                Email = "owner@platform.test",
                PasswordHash = "hash",
                Role = AdminRole.SuperAdmin,
                IsActive = true,
                IsPlatformSuperAdmin = true,
                PermissionVersion = 2
            },
            new AdminUser
            {
                Id = _tenantAdminId,
                Name = "School Admin",
                Email = "admin@secschool.test",
                PasswordHash = "hash",
                Role = AdminRole.SuperAdmin,
                IsActive = true,
                IsPlatformSuperAdmin = false,
                PermissionVersion = 1
            });

        _db.UserOrganizationRoles.AddRange(
            new UserOrganizationRole
            {
                Id = Guid.NewGuid(),
                UserId = _platformAdminId,
                OrganizationId = _orgId,
                Role = AdminRole.SuperAdmin,
                IsActive = true
            },
            new UserOrganizationRole
            {
                Id = Guid.NewGuid(),
                UserId = _tenantAdminId,
                OrganizationId = _orgId,
                Role = AdminRole.SuperAdmin,
                IsActive = true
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
    public async Task RefreshAsync_PreservesImpersonatedByClaimAcrossRotation()
    {
        var auth = new AuthService(_db, _config, NullLogger<AuthService>.Instance);
        var switched = await auth.SwitchOrganizationAsync(_platformAdminId, _orgId, impersonatedByUserId: _platformAdminId);
        Assert.NotNull(switched);
        Assert.True(switched!.IsImpersonated);

        var refreshed = await auth.RefreshAsync(switched.RefreshToken);
        Assert.NotNull(refreshed);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(refreshed!.Token);
        Assert.Equal(_platformAdminId.ToString(), jwt.Claims.FirstOrDefault(c => c.Type == "impersonated_by")?.Value);

        // Rotate a second time — claim must remain intact
        var refreshedAgain = await auth.RefreshAsync(refreshed.RefreshToken);
        Assert.NotNull(refreshedAgain);
        var jwt2 = new JwtSecurityTokenHandler().ReadJwtToken(refreshedAgain!.Token);
        Assert.Equal(_platformAdminId.ToString(), jwt2.Claims.FirstOrDefault(c => c.Type == "impersonated_by")?.Value);
    }

    [Fact]
    public async Task TenantResolutionMiddleware_RejectsDemotedOrDisabledPlatformAdminOnPlatformRoute()
    {
        var called = false;
        var middleware = new TenantResolutionMiddleware(_ =>
        {
            called = true;
            return Task.CompletedTask;
        }, NullLogger<TenantResolutionMiddleware>.Instance);

        var resolver = new TenantResolverService(_db, new MemoryCache(new MemoryCacheOptions()), _config);

        DefaultHttpContext BuildContext(int pv)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Path = "/api/platform/tenants";
            ctx.Response.Body = new MemoryStream();
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, _platformAdminId.ToString()),
                new Claim("is_platform_admin", "true"),
                new Claim("pv", pv.ToString())
            }, "Test");
            ctx.User = new ClaimsPrincipal(identity);
            return ctx;
        }

        // Valid platform admin passes
        var okCtx = BuildContext(pv: 2);
        await middleware.InvokeAsync(okCtx, _tenantContext, resolver, _db);
        Assert.True(called);

        // Stale PermissionVersion rejected with 401
        called = false;
        var staleCtx = BuildContext(pv: 1);
        await middleware.InvokeAsync(staleCtx, _tenantContext, resolver, _db);
        Assert.False(called);
        Assert.Equal(401, staleCtx.Response.StatusCode);

        // Demoted IsPlatformSuperAdmin rejected with 403
        var owner = await _db.AdminUsers.FindAsync(_platformAdminId);
        owner!.IsPlatformSuperAdmin = false;
        await _db.SaveChangesAsync();

        var demotedCtx = BuildContext(pv: 2);
        await middleware.InvokeAsync(demotedCtx, _tenantContext, resolver, _db);
        Assert.False(called);
        Assert.Equal(403, demotedCtx.Response.StatusCode);

        // Disabled account rejected with 401
        owner.IsPlatformSuperAdmin = true;
        owner.IsActive = false;
        await _db.SaveChangesAsync();

        var disabledCtx = BuildContext(pv: 2);
        await middleware.InvokeAsync(disabledCtx, _tenantContext, resolver, _db);
        Assert.False(called);
        Assert.Equal(401, disabledCtx.Response.StatusCode);
    }

    [Fact]
    public async Task StaffService_BlocksTenantAdminFromModifyingPlatformSuperAdmin()
    {
        var scopedContext = new TenantContext();
        using (scopedContext.BeginScope(_orgId))
        {
            var options = new DbContextOptionsBuilder<HimgiriDbContext>().UseSqlite(_connection).Options;
            await using var scopedDb = new HimgiriDbContext(options, scopedContext);
            var staff = new StaffService(scopedDb);

            var statusRes = await staff.UpdateStaffStatusAsync(_platformAdminId, new UpdateStaffStatusRequest(false), _tenantAdminId);
            Assert.Equal(403, statusRes.StatusCode);

            var roleRes = await staff.UpdateStaffRoleAsync(_platformAdminId, new UpdateStaffRoleRequest(AdminRole.OrderManager), _tenantAdminId);
            Assert.Equal(403, roleRes.StatusCode);

            var permRes = await staff.UpdateStaffPermissionsAsync(_platformAdminId, new UpdateStaffPermissionsRequest(new List<string>()), _tenantAdminId);
            Assert.Equal(403, permRes.StatusCode);

            var delRes = await staff.DeleteStaffAsync(_platformAdminId, _tenantAdminId);
            Assert.Equal(403, delRes.StatusCode);
        }
    }

    [Fact]
    public async Task PlatformTenantService_WritesAuditLogsForDomainVerificationAndImpersonation()
    {
        var resolver = new TenantResolverService(_db, new MemoryCache(new MemoryCacheOptions()), _config);
        var auth = new AuthService(_db, _config, NullLogger<AuthService>.Instance);
        var service = new PlatformTenantService(_db, _tenantContext, resolver, auth);

        var verifyRes = await service.VerifyTenantDomainAsync(
            _orgId,
            new VerifyTenantDomainRequest(true, "DNS TXT matched"),
            actorUserId: _platformAdminId,
            actorEmail: "owner@platform.test");
        Assert.Equal(200, verifyRes.StatusCode);

        var impRes = await service.ImpersonateTenantAsync(
            _platformAdminId,
            _orgId,
            actorEmail: "owner@platform.test");
        Assert.Equal(200, impRes.StatusCode);

        var logs = await service.GetTenantAuditLogsAsync(_orgId);
        Assert.Contains(logs.Data!, l => l.Action == "DomainVerificationChanged" && l.NewValue == "True" && l.Reason == "DNS TXT matched");
        Assert.Contains(logs.Data!, l => l.Action == "Impersonated" && l.ActorEmail == "owner@platform.test");
    }
}
