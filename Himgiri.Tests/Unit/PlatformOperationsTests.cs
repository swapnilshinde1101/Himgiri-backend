using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Himgiri.Tests.Unit;

public class PlatformOperationsTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly TenantContext _tenantContext;
    private readonly IDisposable _platformScope;
    private readonly PlatformOperationsService _ops;
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _platformAdminId = Guid.NewGuid();
    private readonly Guid _schoolAdminId = Guid.NewGuid();

    public PlatformOperationsTests()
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

        _db.Organizations.Add(new Organization
        {
            Id = _orgId,
            Name = "Ops Test School",
            Slug = "ops-school",
            CustomDomain = "ops.school.test",
            IsCustomDomainVerified = false,
            Status = OrganizationStatus.Active,
            PlanTier = "Standard",
            IsActive = true
        });

        _db.AdminUsers.AddRange(
            new AdminUser
            {
                Id = _platformAdminId,
                Name = "Root Operator",
                Email = "root@platform.test",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass1!", 4),
                Role = AdminRole.SuperAdmin,
                IsActive = true,
                IsPlatformSuperAdmin = true,
                PermissionVersion = 1
            },
            new AdminUser
            {
                Id = _schoolAdminId,
                Name = "School Principal",
                Email = "principal@ops.test",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass123!", 4),
                Role = AdminRole.SuperAdmin,
                IsActive = true,
                IsPlatformSuperAdmin = false,
                AccessFailedCount = 5,
                LockoutEnd = DateTime.UtcNow.AddMinutes(10),
                PermissionVersion = 1
            });

        _db.UserOrganizationRoles.Add(new UserOrganizationRole
        {
            Id = Guid.NewGuid(),
            UserId = _schoolAdminId,
            OrganizationId = _orgId,
            Role = AdminRole.SuperAdmin,
            IsPrimaryAdmin = true,
            IsActive = true
        });

        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = _schoolAdminId,
            ActiveOrganizationId = _orgId,
            TokenHash = "hash-school-rt",
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        });

        _db.ApiErrorLogs.AddRange(
            new ApiErrorLog
            {
                Id = Guid.NewGuid(),
                OrganizationId = _orgId,
                RequestType = "POST",
                Url = "/api/orders",
                ResponseCode = 500,
                ExceptionMessage = "Boom error",
                UserEmail = "parent@ops.test"
            },
            new ApiErrorLog
            {
                Id = Guid.NewGuid(),
                OrganizationId = null,
                RequestType = "GET",
                Url = "/api/public/tenants/resolve",
                ResponseCode = 404
            });

        _db.SaveChanges();
        _ops = new PlatformOperationsService(_db, _tenantContext, NullLogger<PlatformOperationsService>.Instance);
    }

    public void Dispose()
    {
        _platformScope.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task UnlockAndResetTenantStaffPassword_ClearsLockoutRevokesTokensAndLogsAudit()
    {
        var staffRes = await _ops.GetTenantStaffAsync(_orgId);
        Assert.Equal(200, staffRes.StatusCode);
        var principal = Assert.Single(staffRes.Data!);
        Assert.True(principal.IsLockedOut);

        var unlockRes = await _ops.UnlockTenantStaffAsync(_orgId, _schoolAdminId, _platformAdminId, "root@platform.test");
        Assert.Equal(200, unlockRes.StatusCode);

        var afterUnlock = await _db.AdminUsers.AsNoTracking().SingleAsync(u => u.Id == _schoolAdminId);
        Assert.Null(afterUnlock.LockoutEnd);
        Assert.Equal(0, afterUnlock.AccessFailedCount);

        var resetRes = await _ops.ResetTenantStaffPasswordAsync(
            _orgId,
            _schoolAdminId,
            new PlatformResetPasswordRequest("NewTempPass1!", "Ticket #42"),
            _platformAdminId,
            "root@platform.test");
        Assert.Equal(200, resetRes.StatusCode);

        var afterReset = await _db.AdminUsers.AsNoTracking().SingleAsync(u => u.Id == _schoolAdminId);
        Assert.Equal(2, afterReset.PermissionVersion);
        Assert.True(BCrypt.Net.BCrypt.Verify("NewTempPass1!", afterReset.PasswordHash));

        var rt = await _db.RefreshTokens.AsNoTracking().SingleAsync(t => t.TokenHash == "hash-school-rt");
        Assert.NotNull(rt.RevokedAt);

        var audit = await _ops.GetGlobalAuditLogsAsync(_orgId, null, null, 1, 25);
        Assert.Contains(audit.Data!.Items, l => l.Action == "StaffUnlocked");
        Assert.Contains(audit.Data.Items, l => l.Action == "StaffPasswordReset" && l.Reason == "Ticket #42");
    }

    [Fact]
    public async Task GetErrorLogsAsync_FiltersByOrgStatusBucketAndSearch()
    {
        var serverErrs = await _ops.GetErrorLogsAsync(_orgId, 5, "boom", 1, 25);
        Assert.Single(serverErrs.Data!.Items);
        Assert.Equal("Ops Test School", serverErrs.Data.Items[0].OrganizationName);

        var clientErrs = await _ops.GetErrorLogsAsync(null, 4, null, 1, 25);
        Assert.Contains(clientErrs.Data!.Items, e => e.ResponseCode == 404);
        Assert.DoesNotContain(clientErrs.Data.Items, e => e.ResponseCode >= 500);
    }

    [Fact]
    public async Task OperatorLifecycle_PreventsSelfDisableAndLastAdminDisable()
    {
        // Create second operator
        var created = await _ops.CreatePlatformOperatorAsync(
            new CreatePlatformOperatorRequest("Second Ops", "ops2@platform.test", "StrongPass2!"),
            _platformAdminId,
            "root@platform.test");
        Assert.Equal(201, created.StatusCode);

        // Cannot disable self
        var selfDisable = await _ops.UpdatePlatformOperatorStatusAsync(
            _platformAdminId,
            new UpdatePlatformOperatorStatusRequest(false),
            _platformAdminId,
            "root@platform.test");
        Assert.Equal(400, selfDisable.StatusCode);

        // Can disable second operator
        var disableRes = await _ops.UpdatePlatformOperatorStatusAsync(
            created.Data!.Id,
            new UpdatePlatformOperatorStatusRequest(false, "Left team"),
            _platformAdminId,
            "root@platform.test");
        Assert.Equal(200, disableRes.StatusCode);

        // Cannot disable last remaining active operator
        // Disable all seeded platform admins except _platformAdminId first so _platformAdminId is truly last
        var otherSeeded = await _db.AdminUsers
            .Where(u => u.IsPlatformSuperAdmin && u.IsActive && u.Id != _platformAdminId)
            .ToListAsync();
        foreach (var s in otherSeeded) s.IsActive = false;
        await _db.SaveChangesAsync();

        var lastAdminRes = await _ops.UpdatePlatformOperatorStatusAsync(
            _platformAdminId,
            new UpdatePlatformOperatorStatusRequest(false),
            created.Data.Id,
            "ops2@platform.test");
        Assert.Equal(400, lastAdminRes.StatusCode);
    }

    [Fact]
    public async Task GetTenantHealthAsync_ReturnsStatusFlagsWithoutSecrets()
    {
        var health = await _ops.GetTenantHealthAsync(_orgId);
        Assert.Equal(200, health.StatusCode);
        Assert.False(health.Data!.BrandingConfigured);
        Assert.False(health.Data.PaymentEnabled);
        Assert.False(health.Data.EmailConfigured);
        Assert.Equal("ops.school.test", health.Data.CustomDomain);
        Assert.False(health.Data.IsCustomDomainVerified);
    }
}
