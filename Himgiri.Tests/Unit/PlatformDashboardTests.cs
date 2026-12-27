using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace Himgiri.Tests.Unit;

public class PlatformDashboardTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly PlatformTenantService _service;
    private readonly Guid _stateId = Guid.NewGuid();

    public PlatformDashboardTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<HimgiriDbContext>()
            .UseSqlite(_connection)
            .Options;

        var tenantContext = new TenantContext();
        _db = new HimgiriDbContext(options, tenantContext);
        _db.Database.EnsureCreated();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "unit-test-secret-key-at-least-32-chars-long!",
                ["Jwt:Issuer"] = "test",
                ["Jwt:Audience"] = "test"
            })
            .Build();

        var resolver = new TenantResolverService(_db, new MemoryCache(new MemoryCacheOptions()), config);
        var auth = new AuthService(_db, config);
        _service = new PlatformTenantService(_db, tenantContext, resolver, auth);

        using (tenantContext.BeginPlatformScope())
        {
            _db.States.Add(new State
            {
                Id = _stateId,
                StateCode = "TS",
                StateName = "Test State",
                GstStateCode = "99",
                IsActive = true
            });
            _db.SaveChanges();
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private Order MakeOrder(Guid orgId, decimal grandTotal, DateTime createdAtUtc, OrderStatus status = OrderStatus.Confirmed) =>
        new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            InvoiceNumber = $"PD-{Guid.NewGuid():N}"[..12],
            CustomerName = "Parent",
            Email = "p@test.local",
            Mobile = "9876543210",
            AddressLine1 = "Addr",
            City = "Pune",
            Pincode = "411057",
            SellerStateId = _stateId,
            CustomerStateId = _stateId,
            GrandTotal = grandTotal,
            Status = status,
            PaymentStatus = PaymentStatus.Success,
            CreatedAt = createdAtUtc
        };

    [Fact]
    public async Task GetDashboardAsync_AggregatesCountsGmvExpiringTrialsAndQuotaAlerts()
    {
        var baseline = (await _service.GetDashboardAsync()).Data!;

        var (currStart, _) = IstDateHelper.GetCurrentMonthBoundariesUtc();
        var (prevStart, _) = IstDateHelper.GetPreviousMonthBoundariesUtc();

        var orgActive = new Organization { Id = Guid.NewGuid(), Name = "Alpha School", Slug = "alpha", Status = OrganizationStatus.Active, PlanTier = "Pro", MaxOrdersPerMonth = 2, IsActive = true, CreatedAt = DateTime.UtcNow.AddDays(-20) };
        var orgExpired = new Organization { Id = Guid.NewGuid(), Name = "Beta Trial", Slug = "beta", Status = OrganizationStatus.Trial, PlanTier = "Trial", TrialEndsAt = DateTime.UtcNow.AddDays(-1), IsActive = true, CreatedAt = DateTime.UtcNow.AddDays(-10) };
        var orgExpiringSoon = new Organization { Id = Guid.NewGuid(), Name = "Gamma Trial", Slug = "gamma", Status = OrganizationStatus.Trial, TrialEndsAt = DateTime.UtcNow.AddDays(5), IsActive = true, CreatedAt = DateTime.UtcNow.AddDays(-3) };
        var orgSuspended = new Organization { Id = Guid.NewGuid(), Name = "Delta Suspended", Slug = "delta", Status = OrganizationStatus.Suspended, PlanTier = "Standard", IsActive = true, CreatedAt = DateTime.UtcNow.AddDays(-1) };

        var tempCtx = new TenantContext();
        using (tempCtx.BeginPlatformScope())
        {
            var opts = new DbContextOptionsBuilder<HimgiriDbContext>().UseSqlite(_connection).Options;
            await using var seedDb = new HimgiriDbContext(opts, tempCtx);
            seedDb.Organizations.AddRange(orgActive, orgExpired, orgExpiringSoon, orgSuspended);

            seedDb.Orders.Add(MakeOrder(orgActive.Id, 1500m, currStart.AddHours(1)));
            seedDb.Orders.Add(MakeOrder(orgActive.Id, 500m, currStart.AddHours(2))); // hits 2/2 = 100% quota
            var unpaid = MakeOrder(orgActive.Id, 5000m, DateTime.UtcNow.AddMinutes(-5), OrderStatus.Pending);
            unpaid.PaymentStatus = PaymentStatus.Pending;
            seedDb.Orders.Add(unpaid); // fresh (<30m): counts in billable OrdersThisMonth, NOT paid GMV
            seedDb.Orders.Add(MakeOrder(orgActive.Id, 999m, currStart.AddHours(3), OrderStatus.Cancelled)); // excluded
            seedDb.Orders.Add(MakeOrder(orgActive.Id, 800m, prevStart.AddHours(1))); // last month

            // Suspended org with full quota should NOT appear in NearQuotaTenants
            orgSuspended.MaxOrdersPerMonth = 1;
            seedDb.Orders.Add(MakeOrder(orgSuspended.Id, 100m, currStart.AddHours(1), OrderStatus.Cancelled));

            var u = new AdminUser { Id = Guid.NewGuid(), Name = "S1", Email = "s1@alpha.test", PasswordHash = "h", Role = AdminRole.SuperAdmin, IsActive = true };
            seedDb.AdminUsers.Add(u);
            seedDb.UserOrganizationRoles.Add(new UserOrganizationRole { UserId = u.Id, OrganizationId = orgActive.Id, Role = AdminRole.SuperAdmin, IsActive = true });
            await seedDb.SaveChangesAsync();
        }

        var res = await _service.GetDashboardAsync();
        Assert.Equal(200, res.StatusCode);
        var d = res.Data!;

        Assert.Equal(baseline.TotalOrganizations + 4, d.TotalOrganizations);
        Assert.Equal(baseline.ActiveOrganizations + 1, d.ActiveOrganizations);
        Assert.Equal(baseline.TrialOrganizations + 2, d.TrialOrganizations);
        Assert.Equal(baseline.SuspendedOrganizations + 1, d.SuspendedOrganizations);
        Assert.Equal(baseline.ExpiredTrialOrganizations + 1, d.ExpiredTrialOrganizations);
        Assert.Equal(baseline.TotalActiveStaff + 1, d.TotalActiveStaff);
        Assert.Equal(baseline.OrdersThisMonth + 3, d.OrdersThisMonth);
        Assert.Equal(baseline.OrdersLastMonth + 1, d.OrdersLastMonth);
        Assert.Equal(baseline.GmvThisMonth + 2000m, d.GmvThisMonth); // unpaid 5000m excluded
        Assert.Equal(baseline.GmvLastMonth + 800m, d.GmvLastMonth);

        Assert.Equal(2, d.ExpiringTrials.Count);
        Assert.Equal("Beta Trial", d.ExpiringTrials[0].Name);
        Assert.True(d.ExpiringTrials[0].IsExpired);

        Assert.Single(d.NearQuotaTenants);
        Assert.Equal("Alpha School", d.NearQuotaTenants[0].Name);
        Assert.Equal(150, d.NearQuotaTenants[0].OrderUsagePercent);

        Assert.Equal("Alpha School", d.TopTenantsThisMonth[0].Name);
        Assert.Equal(2000m, d.TopTenantsThisMonth[0].GmvThisMonth);
        Assert.Contains(d.RecentOrganizations, r => r.Name == "Delta Suspended");
    }
}
