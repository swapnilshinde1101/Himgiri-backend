using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Himgiri.API.Middleware;
using Himgiri.Core.Constants;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Himgiri.Tests.TestHelpers;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Himgiri.Tests.Unit;

public class CrossTenantIsolationTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly IConfiguration _config;
    private readonly Guid _tenantAId = Guid.NewGuid();
    private readonly Guid _tenantBId = Guid.NewGuid();
    private readonly Guid _suspendedTenantId = Guid.NewGuid();

    public CrossTenantIsolationTests()
    {
        _connection = SqliteDbContextFactory.CreateOpenConnection();
        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "cross-tenant-test-secret-key-at-least-32-chars",
                ["Jwt:Issuer"] = "himgiri-test",
                ["Jwt:Audience"] = "himgiri-test",
                ["Saas:BaseDomain"] = "himgirisaas.test"
            })
            .Build();

        // Seed schema + two active tenants + one suspended tenant via platform scope
        var platformCtx = new TenantContext();
        using var db = SqliteDbContextFactory.CreateContext(_connection, platformCtx);
        db.Database.EnsureCreated();

        using (platformCtx.BeginPlatformScope())
        {
            db.Organizations.AddRange(
                new Organization { Id = _tenantAId, Name = "School A", Slug = "school-a", Status = OrganizationStatus.Active, IsActive = true },
                new Organization { Id = _tenantBId, Name = "School B", Slug = "school-b", Status = OrganizationStatus.Active, IsActive = true },
                new Organization { Id = _suspendedTenantId, Name = "School Suspended", Slug = "school-suspended", Status = OrganizationStatus.Suspended, IsActive = true }
            );
            db.SaveChanges();
        }
    }

    private HimgiriDbContext OpenScopedDb(TenantContext ctx)
        => SqliteDbContextFactory.CreateContext(_connection, ctx);

    private Order MakeOrder(Guid orgId, string invoiceNo, OrderStatus status = OrderStatus.Pending, DateTime? createdAt = null)
        => new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            InvoiceNumber = invoiceNo,
            CustomerName = "Parent",
            Email = "parent@example.com",
            Mobile = "9876543210",
            Pincode = "411001",
            SellerCompanyName = "Seller",
            SellerAddress = "Pune",
            SellerStateName = "Maharashtra",
            SellerGstStateCode = "27",
            CustomerStateName = "Maharashtra",
            CustomerGstStateCode = "27",
            PlaceOfSupply = "Maharashtra",
            PlaceOfSupplyCode = "27",
            Status = status,
            PaymentStatus = PaymentStatus.Pending,
            CreatedAt = createdAt ?? DateTime.UtcNow
        };

    [Fact]
    public async Task UnresolvedTenantContext_FailsClosedOnReadsAndWrites()
    {
        var unresolved = new TenantContext();
        using var db = OpenScopedDb(unresolved);

        // Even though Tenant #1 seeded rows exist, an unresolved context sees ZERO rows.
        Assert.Empty(await db.Grades.ToListAsync());
        Assert.Empty(await db.Items.ToListAsync());
        Assert.Empty(await db.VendorSettings.ToListAsync());

        // Attempting to write without an active tenant scope must throw.
        db.Grades.Add(new Grade { Name = "Orphan Grade", ShortName = "OG" });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task QueryFilters_IsolateStrictTenantEntitiesAndJoinTables()
    {
        Guid gradeAId, itemAId, orderAId, gradeBId, itemBId, orderBId;

        var ctxA = new TenantContext();
        using (ctxA.BeginScope(_tenantAId, "school-a"))
        using (var dbA = OpenScopedDb(ctxA))
        {
            var g = new Grade { Id = Guid.NewGuid(), Name = "Grade 1", ShortName = "G1" };
            var i = new Item { Id = Guid.NewGuid(), Name = "Book A", Price = 100, Mrp = 100 };
            var o = MakeOrder(_tenantAId, "INV-2026-0001");
            dbA.Grades.Add(g);
            dbA.Items.Add(i);
            dbA.ItemGrades.Add(new ItemGrade { ItemId = i.Id, GradeId = g.Id });
            dbA.Orders.Add(o);
            await dbA.SaveChangesAsync();
            (gradeAId, itemAId, orderAId) = (g.Id, i.Id, o.Id);
        }

        var ctxB = new TenantContext();
        using (ctxB.BeginScope(_tenantBId, "school-b"))
        using (var dbB = OpenScopedDb(ctxB))
        {
            var g = new Grade { Id = Guid.NewGuid(), Name = "Grade 1", ShortName = "G1" };
            var i = new Item { Id = Guid.NewGuid(), Name = "Book B", Price = 200, Mrp = 200 };
            // Same invoice number as Tenant A — must succeed under composite (OrganizationId, InvoiceNumber) unique index.
            var o = MakeOrder(_tenantBId, "INV-2026-0001");
            dbB.Grades.Add(g);
            dbB.Items.Add(i);
            dbB.ItemGrades.Add(new ItemGrade { ItemId = i.Id, GradeId = g.Id });
            dbB.Orders.Add(o);
            await dbB.SaveChangesAsync();
            (gradeBId, itemBId, orderBId) = (g.Id, i.Id, o.Id);

            // Tenant B must not see Tenant A's rows even by exact UUID lookup.
            Assert.Null(await dbB.Orders.FirstOrDefaultAsync(x => x.Id == orderAId));
            Assert.Null(await dbB.Items.FirstOrDefaultAsync(x => x.Id == itemAId));
            Assert.Null(await dbB.Grades.FirstOrDefaultAsync(x => x.Id == gradeAId));
            Assert.Empty(await dbB.ItemGrades.Where(ig => ig.ItemId == itemAId).ToListAsync());

            // Tenant B sees its own rows.
            Assert.NotNull(await dbB.Orders.FirstOrDefaultAsync(x => x.Id == orderBId));
            Assert.NotNull(await dbB.Items.FirstOrDefaultAsync(x => x.Id == itemBId));
            Assert.NotNull(await dbB.Grades.FirstOrDefaultAsync(x => x.Id == gradeBId));
            Assert.Single(await dbB.ItemGrades.Where(ig => ig.ItemId == itemBId).ToListAsync());
        }
    }

    [Fact]
    public async Task SaveChangesGuard_BlocksCrossTenantInsertAndReassignment()
    {
        var ctxA = new TenantContext();
        using var dbA = OpenScopedDb(ctxA);
        using (ctxA.BeginScope(_tenantAId, "school-a"))
        {
            // Direct insert tagged with Tenant B's OrganizationId must fail.
            dbA.Grades.Add(new Grade { OrganizationId = _tenantBId, Name = "Sneaky", ShortName = "SN" });
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => dbA.SaveChangesAsync());
            dbA.ChangeTracker.Clear();

            // Legitimate insert in Tenant A succeeds.
            var legit = new Grade { Name = "Legit Grade", ShortName = "LG" };
            dbA.Grades.Add(legit);
            await dbA.SaveChangesAsync();
            Assert.Equal(_tenantAId, legit.OrganizationId);

            // Attempt to reassign OrganizationId to Tenant B must fail.
            legit.OrganizationId = _tenantBId;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => dbA.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task HybridGstRates_SharedReadableButReadOnly_CustomIsolated()
    {
        var ctxA = new TenantContext();
        using (ctxA.BeginScope(_tenantAId, "school-a"))
        using (var dbA = OpenScopedDb(ctxA))
        {
            var sharedSlab = await dbA.GstRates.FirstAsync(r => r.OrganizationId == null);
            sharedSlab.Name = "Tampered Global Slab";
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => dbA.SaveChangesAsync());
            dbA.ChangeTracker.Clear();

            var customA = new GstRate { Name = "Tenant A Custom", HsnCode = "9999", Rate = 3m, Cgst = 1.5m, Sgst = 1.5m, Igst = 3m, EffectiveFrom = DateTime.UtcNow };
            dbA.GstRates.Add(customA);
            await dbA.SaveChangesAsync();

            var ctxB = new TenantContext();
            using (ctxB.BeginScope(_tenantBId, "school-b"))
            using (var dbB = OpenScopedDb(ctxB))
            {
                Assert.Contains(await dbB.GstRates.ToListAsync(), r => r.OrganizationId == null);
                Assert.Null(await dbB.GstRates.FirstOrDefaultAsync(r => r.Id == customA.Id));
            }
        }
    }

    [Fact]
    public async Task OrderAccessToken_BoundToTenant_RejectedUnderDifferentTenant()
    {
        var orderId = Guid.NewGuid();
        var ctxA = new TenantContext();
        string tokenA;
        using (ctxA.BeginScope(_tenantAId, "school-a"))
        using (var dbA = OpenScopedDb(ctxA))
        {
            var svcA = new OrderService(null!, null!, null!, null!, dbA, new TaxService(), null!, null!, _config);
            tokenA = svcA.GenerateOrderAccessToken(orderId);
            Assert.True(svcA.VerifyOrderAccessToken(orderId, tokenA));
        }

        var ctxB = new TenantContext();
        using (ctxB.BeginScope(_tenantBId, "school-b"))
        using (var dbB = OpenScopedDb(ctxB))
        {
            var svcB = new OrderService(null!, null!, null!, null!, dbB, new TaxService(), null!, null!, _config);
            Assert.False(svcB.VerifyOrderAccessToken(orderId, tokenA));
        }

        await Task.CompletedTask;
    }

    [Fact]
    public async Task MultiOrgAuth_SwitchAndRevokedMembership_EnforcedStrictly()
    {
        var userId = Guid.NewGuid();
        var platformCtx = new TenantContext();
        using (var db = OpenScopedDb(platformCtx))
        using (platformCtx.BeginPlatformScope())
        {
            db.AdminUsers.Add(new AdminUser
            {
                Id = userId,
                Name = "Multi Org Operator",
                Email = "multi@himgiritest.local",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass1!"),
                Role = AdminRole.SuperAdmin,
                IsActive = true
            });
            db.UserOrganizationRoles.AddRange(
                new UserOrganizationRole { UserId = userId, OrganizationId = _tenantAId, Role = AdminRole.SuperAdmin, IsPrimaryAdmin = true, IsActive = true },
                new UserOrganizationRole { UserId = userId, OrganizationId = _tenantBId, Role = AdminRole.OrderManager, IsPrimaryAdmin = false, IsActive = true }
            );
            await db.SaveChangesAsync();

            var auth = new AuthService(db, _config);

            var login = await auth.LoginAsync(new LoginRequest("multi@himgiritest.local", "StrongPass1!"));
            Assert.NotNull(login);
            Assert.Equal(_tenantAId, login!.ActiveOrganizationId);
            Assert.Equal(AdminRole.SuperAdmin, login.Role);
            Assert.Equal(2, login.Organizations!.Count);

            // Switch to Tenant B -> new JWT has org_id = Tenant B and role = OrderManager
            var switched = await auth.SwitchOrganizationAsync(userId, _tenantBId);
            Assert.NotNull(switched);
            Assert.Equal(_tenantBId, switched!.ActiveOrganizationId);
            Assert.Equal(AdminRole.OrderManager, switched.Role);
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(switched.Token);
            Assert.Equal(_tenantBId.ToString(), jwt.Claims.First(c => c.Type == "org_id").Value);

            // Unauthorized switch to a non-member org returns null
            Assert.Null(await auth.SwitchOrganizationAsync(userId, TenantConstants.DefaultOrganizationId));

            // Revoke Tenant B membership -> refresh fails
            var membershipB = await db.UserOrganizationRoles.FirstAsync(m => m.UserId == userId && m.OrganizationId == _tenantBId);
            membershipB.IsActive = false;
            await db.SaveChangesAsync();
            Assert.Null(await auth.RefreshAsync(switched.RefreshToken));
        }
    }

    [Fact]
    public async Task TenantResolutionMiddleware_BlocksSpoofedHeaderAndStalePermissionVersion()
    {
        var userId = Guid.NewGuid();
        var ctx = new TenantContext();
        using var db = OpenScopedDb(ctx);
        using (ctx.BeginPlatformScope())
        {
            db.AdminUsers.Add(new AdminUser { Id = userId, Name = "User A", Email = "ua@test.local", PasswordHash = "x", IsActive = true, PermissionVersion = 2 });
            db.UserOrganizationRoles.Add(new UserOrganizationRole { UserId = userId, OrganizationId = _tenantAId, Role = AdminRole.OrderManager, IsActive = true });
            await db.SaveChangesAsync();
        }

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var resolver = new TenantResolverService(db, cache, _config);
        var middleware = new TenantResolutionMiddleware(_ => Task.CompletedTask, NullLogger<TenantResolutionMiddleware>.Instance);

        // 1. Spoofed X-Organization-Id header -> 403
        var spoofCtx = new DefaultHttpContext();
        spoofCtx.Request.Path = "/api/orders";
        spoofCtx.Request.Headers["X-Organization-Id"] = _tenantBId.ToString();
        spoofCtx.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim("org_id", _tenantAId.ToString()),
            new Claim("pv", "2")
        }, "Bearer"));
        spoofCtx.Response.Body = new System.IO.MemoryStream();

        await middleware.InvokeAsync(spoofCtx, new TenantContext(), resolver, db);
        Assert.Equal(StatusCodes.Status403Forbidden, spoofCtx.Response.StatusCode);

        // 2. Stale PermissionVersion (pv=1 vs DB pv=2) -> 401
        var staleCtx = new DefaultHttpContext();
        staleCtx.Request.Path = "/api/orders";
        staleCtx.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim("org_id", _tenantAId.ToString()),
            new Claim("pv", "1")
        }, "Bearer"));
        staleCtx.Response.Body = new System.IO.MemoryStream();

        await middleware.InvokeAsync(staleCtx, new TenantContext(), resolver, db);
        Assert.Equal(StatusCodes.Status401Unauthorized, staleCtx.Response.StatusCode);
    }

    [Fact]
    public async Task HangfireStaleOrderCleanup_IteratesActiveTenantsOnly()
    {
        var oldTime = DateTime.UtcNow.AddDays(-5);
        Guid orderA, orderB, orderSuspended;
        var platformCtx = new TenantContext();
        using (var db = OpenScopedDb(platformCtx))
        using (platformCtx.BeginPlatformScope())
        {
            var a = MakeOrder(_tenantAId, "STALE-A-1", OrderStatus.Pending, oldTime);
            var b = MakeOrder(_tenantBId, "STALE-B-1", OrderStatus.Pending, oldTime);
            var s = MakeOrder(_suspendedTenantId, "STALE-S-1", OrderStatus.Pending, oldTime);
            db.Orders.AddRange(a, b, s);
            await db.SaveChangesAsync();
            (orderA, orderB, orderSuspended) = (a.Id, b.Id, s.Id);
        }

        // Run with an unresolved TenantContext (simulates Hangfire worker with no HTTP context).
        var jobCtx = new TenantContext();
        using (var jobDb = OpenScopedDb(jobCtx))
        {
            var svc = new OrderService(null!, null!, null!, null!, jobDb, new TaxService(), null!, null!, _config, null, null, jobCtx);
            await svc.CancelStalePendingOrdersAsync();
        }

        var verifyCtx = new TenantContext();
        using (var verifyDb = OpenScopedDb(verifyCtx))
        using (verifyCtx.BeginPlatformScope())
        {
            Assert.Equal(OrderStatus.Cancelled, (await verifyDb.Orders.FirstAsync(o => o.Id == orderA)).Status);
            Assert.Equal(OrderStatus.Cancelled, (await verifyDb.Orders.FirstAsync(o => o.Id == orderB)).Status);
            Assert.Equal(OrderStatus.Pending, (await verifyDb.Orders.FirstAsync(o => o.Id == orderSuspended)).Status);
        }
    }

    [Fact]
    public async Task StaffService_And_StaffReport_AreStrictlyScopedPerOrganization()
    {
        var adminAId = Guid.NewGuid();
        var adminBId = Guid.NewGuid();
        var platformCtx = new TenantContext();
        using (var db = OpenScopedDb(platformCtx))
        using (platformCtx.BeginPlatformScope())
        {
            db.AdminUsers.AddRange(
                new AdminUser { Id = adminAId, Name = "Admin A", Email = "a@schoola.test", PasswordHash = "x", Role = AdminRole.SuperAdmin, IsActive = true, PermissionVersion = 1 },
                new AdminUser { Id = adminBId, Name = "Admin B", Email = "b@schoolb.test", PasswordHash = "x", Role = AdminRole.SuperAdmin, IsActive = true, PermissionVersion = 1 }
            );
            db.UserOrganizationRoles.AddRange(
                new UserOrganizationRole { UserId = adminAId, OrganizationId = _tenantAId, Role = AdminRole.SuperAdmin, IsPrimaryAdmin = true, IsActive = true },
                new UserOrganizationRole { UserId = adminBId, OrganizationId = _tenantBId, Role = AdminRole.SuperAdmin, IsPrimaryAdmin = true, IsActive = true }
            );
            await db.SaveChangesAsync();
        }

        var ctxA = new TenantContext();
        using (ctxA.BeginScope(_tenantAId, "school-a"))
        using (var dbA = OpenScopedDb(ctxA))
        {
            var staffSvc = new StaffService(dbA);
            var list = await staffSvc.GetAllStaffAsync();
            Assert.Single(list.Data!);
            Assert.Equal(adminAId, list.Data![0].Id);

            // Cross-tenant mutations must all return 404
            Assert.Equal(404, (await staffSvc.GetStaffByIdAsync(adminBId)).StatusCode);
            Assert.Equal(404, (await staffSvc.UpdateStaffRoleAsync(adminBId, new UpdateStaffRoleRequest(AdminRole.OrderManager), adminAId)).StatusCode);
            Assert.Equal(404, (await staffSvc.UpdateStaffStatusAsync(adminBId, new UpdateStaffStatusRequest(false), adminAId)).StatusCode);
            Assert.Equal(404, (await staffSvc.ResetStaffPasswordAsync(adminBId, new ResetStaffPasswordRequest("NewPass123!"))).StatusCode);
            Assert.Equal(404, (await staffSvc.DeleteStaffAsync(adminBId, adminAId)).StatusCode);

            // Updating permissions bumps PermissionVersion (pv)
            await staffSvc.UpdateStaffPermissionsAsync(adminAId, new UpdateStaffPermissionsRequest(new List<string> { Himgiri.Core.Security.Permissions.StaffManage }), adminAId);
            Assert.Equal(2, (await dbA.AdminUsers.FirstAsync(u => u.Id == adminAId)).PermissionVersion);

            // Staff activity report must NOT leak Tenant B's admin
            var reportSvc = new ReportService(dbA);
            var report = await reportSvc.GetStaffActivityReportAsync();
            Assert.Single(report.Data!.StaffMembers);
            Assert.Equal("a@schoola.test", report.Data.StaffMembers[0].Email);
        }
    }

    [Fact]
    public async Task GstRateService_SharedStatutorySlab_Returns403OnUpdateAndDelete()
    {
        var ctxA = new TenantContext();
        using (ctxA.BeginScope(_tenantAId, "school-a"))
        using (var dbA = OpenScopedDb(ctxA))
        {
            var shared = await dbA.GstRates.FirstAsync(r => r.OrganizationId == null);
            var repo = new Himgiri.Infrastructure.Repositories.GstRateRepository(dbA);
            var uow = new Himgiri.Infrastructure.Data.Transactions.UnitOfWork(
                dbA,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Himgiri.Infrastructure.Data.Transactions.UnitOfWork>.Instance);
            var svc = new GstRateService(repo, uow);

            // Reading shared slab still succeeds (200)
            Assert.Equal(200, (await svc.GetByIdAsync(shared.Id)).StatusCode);

            var updateDto = new GstRateDto(shared.Id, "Tampered", "4901", "x", 18, 9, 9, 18, 0, DateTime.UtcNow, null, true);
            Assert.Equal(403, (await svc.UpdateAsync(shared.Id, updateDto)).StatusCode);
            Assert.Equal(403, (await svc.DeleteAsync(shared.Id)).StatusCode);
        }
    }

    [Fact]
    public async Task AuthService_PlatformSuperAdmin_CanLoginWhenOnlyOrgIsSuspended()
    {
        var platformCtx = new TenantContext();
        using (var db = OpenScopedDb(platformCtx))
        using (platformCtx.BeginPlatformScope())
        {
            var userId = Guid.NewGuid();
            db.AdminUsers.Add(new AdminUser
            {
                Id = userId,
                Name = "Platform Owner",
                Email = "platform@himgiritest.local",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("PlatformPass1!"),
                Role = AdminRole.SuperAdmin,
                IsPlatformSuperAdmin = true,
                IsActive = true
            });
            db.UserOrganizationRoles.Add(new UserOrganizationRole
            {
                UserId = userId,
                OrganizationId = _suspendedTenantId,
                Role = AdminRole.SuperAdmin,
                IsPrimaryAdmin = true,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var auth = new AuthService(db, _config);
            var login = await auth.LoginAsync(new LoginRequest("platform@himgiritest.local", "PlatformPass1!"));
            Assert.NotNull(login);
            Assert.True(login!.IsPlatformSuperAdmin);
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
    }
}
