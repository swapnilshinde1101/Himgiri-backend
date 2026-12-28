using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.Tests.Unit;

public class TenantQuotaTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly IDisposable _platformScope;
    private readonly TenantQuotaService _quota;
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _stateId = Guid.NewGuid();

    public TenantQuotaTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<HimgiriDbContext>()
            .UseSqlite(_connection)
            .Options;

        var tenantContext = new TenantContext();
        _platformScope = tenantContext.BeginPlatformScope();

        _db = new HimgiriDbContext(options, tenantContext);
        _db.Database.EnsureCreated();

        _db.States.Add(new State
        {
            Id = _stateId,
            StateCode = "TS",
            StateName = "Test State",
            GstStateCode = "99",
            IsActive = true
        });

        _db.Organizations.Add(new Organization
        {
            Id = _orgId,
            Name = "Quota Test School",
            Slug = "quota-test",
            Status = OrganizationStatus.Active,
            PlanTier = "Standard",
            MaxOrdersPerMonth = 2,
            MaxStaffUsers = 2,
            QuotaHardStopEnabled = true,
            QuotaGracePercent = 0,
            TrialGraceDays = 0,
            IsActive = true
        });

        _db.SaveChanges();
        _quota = new TenantQuotaService(_db);
    }

    public void Dispose()
    {
        _platformScope.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    private Order MakeOrder(DateTime createdAtUtc, OrderStatus status = OrderStatus.Confirmed, PaymentStatus paymentStatus = PaymentStatus.Success) =>
        new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = _orgId,
            InvoiceNumber = $"QT-{Guid.NewGuid():N}"[..12],
            CustomerName = "Parent",
            Email = "p@test.local",
            Mobile = "9876543210",
            AddressLine1 = "Addr",
            City = "Pune",
            Pincode = "411057",
            SellerStateId = _stateId,
            CustomerStateId = _stateId,
            Status = status,
            PaymentStatus = paymentStatus,
            CreatedAt = createdAtUtc
        };

    private void AddStaffMember(string email, bool isActive = true)
    {
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            Name = email,
            Email = email,
            PasswordHash = "hash",
            Role = AdminRole.OrderManager,
            IsActive = true
        };
        _db.AdminUsers.Add(user);
        _db.UserOrganizationRoles.Add(new UserOrganizationRole
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            OrganizationId = _orgId,
            Role = AdminRole.OrderManager,
            IsActive = isActive
        });
    }

    [Fact]
    public async Task EnsureCanCreateOrderAsync_BlocksWhenMonthlyQuotaReached_ExcludesRefundedFailedAndLastMonth()
    {
        var (startUtc, _) = IstDateHelper.GetCurrentMonthBoundariesUtc();
        _db.Orders.Add(MakeOrder(startUtc.AddHours(1))); // counts (#1)
        _db.Orders.Add(MakeOrder(startUtc.AddDays(-2))); // previous month — ignored
        _db.Orders.Add(MakeOrder(startUtc.AddHours(2), OrderStatus.Refunded)); // refunded — ignored
        _db.Orders.Add(MakeOrder(startUtc.AddHours(2.5), OrderStatus.Cancelled, PaymentStatus.Pending)); // auto-cancelled — ignored
        _db.Orders.Add(MakeOrder(startUtc.AddHours(3), OrderStatus.Pending, PaymentStatus.Failed)); // failed — ignored
        _db.Orders.Add(MakeOrder(DateTime.UtcNow.AddMinutes(-45), OrderStatus.Pending, PaymentStatus.Pending)); // abandoned >30m — ignored
        await _db.SaveChangesAsync();

        var allowed = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(200, allowed.StatusCode);

        _db.Orders.Add(MakeOrder(DateTime.UtcNow.AddMinutes(-5), OrderStatus.Pending, PaymentStatus.Pending)); // fresh <30m — holds temporary slot (#2)
        await _db.SaveChangesAsync();

        var blocked = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(403, blocked.StatusCode);
        Assert.DoesNotContain("2/", blocked.Message); // Never leak quota numbers to anonymous parents
    }

    [Fact]
    public async Task EnsureCanCreateOrderAsync_SuspendedOrg_BlocksWith403()
    {
        var org = await _db.Organizations.FindAsync(_orgId);
        org!.Status = OrganizationStatus.Suspended;
        await _db.SaveChangesAsync();

        var res = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(403, res.StatusCode);
    }

    [Fact]
    public async Task EnsureCanCreateOrderAsync_ExpiredTrial_BlocksWith403()
    {
        var org = await _db.Organizations.FindAsync(_orgId);
        org!.Status = OrganizationStatus.Trial;
        org.TrialEndsAt = DateTime.UtcNow.AddMinutes(-5);
        await _db.SaveChangesAsync();

        var res = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(403, res.StatusCode);

        var usage = await _quota.GetTenantUsageAsync(_orgId);
        Assert.True(usage!.IsTrialExpired);
        Assert.Equal(0, usage.TrialDaysRemaining);
    }

    [Fact]
    public async Task EnsureCanAddStaffAsync_CountsOnlyActiveMembersAndUsers_AndStaffServiceBlocksReactivationBypass()
    {
        AddStaffMember("s1@test.local", isActive: true);
        AddStaffMember("s2@test.local", isActive: true);
        AddStaffMember("s3@test.local", isActive: false); // inactive membership does not consume seat

        var disabledUser = new AdminUser
        {
            Id = Guid.NewGuid(),
            Name = "Globally Disabled",
            Email = "disabled@test.local",
            PasswordHash = "hash",
            Role = AdminRole.OrderManager,
            IsActive = false
        };
        _db.AdminUsers.Add(disabledUser);
        _db.UserOrganizationRoles.Add(new UserOrganizationRole
        {
            Id = Guid.NewGuid(),
            UserId = disabledUser.Id,
            OrganizationId = _orgId,
            Role = AdminRole.OrderManager,
            IsActive = true
        });
        await _db.SaveChangesAsync();

        var blocked = await _quota.EnsureCanAddStaffAsync(_orgId);
        Assert.Equal(403, blocked.StatusCode);
        Assert.Contains("2/2", blocked.Message);

        // Verify StaffService blocks reactivating inactive s3 when at MaxStaffUsers=2
        var inactiveUser = await _db.AdminUsers.SingleAsync(u => u.Email == "s3@test.local");
        var tenantContext = new TenantContext();
        using (tenantContext.BeginScope(_orgId))
        {
            var options = new DbContextOptionsBuilder<HimgiriDbContext>().UseSqlite(_connection).Options;
            await using var scopedDb = new HimgiriDbContext(options, tenantContext);
            var staffService = new StaffService(scopedDb, null, new TenantQuotaService(scopedDb));
            var reactivateRes = await staffService.UpdateStaffStatusAsync(
                inactiveUser.Id,
                new UpdateStaffStatusRequest(true),
                Guid.NewGuid());
            Assert.Equal(403, reactivateRes.StatusCode);
        }
    }

    [Fact]
    public void DefaultTrialEndUtc_SetsIstEndOfDay()
    {
        var endUtc = IstDateHelper.ToIstDayEndUtc(new DateTime(2026, 12, 31));
        Assert.Equal(new DateTime(2026, 12, 31, 18, 29, 59, DateTimeKind.Utc), endUtc);
    }

    [Fact]
    public async Task SoftLimitMode_AllowsOrdersPastQuota_AndFlagsUsage()
    {
        var org = await _db.Organizations.FindAsync(_orgId);
        org!.QuotaHardStopEnabled = false;
        org.QuotaGracePercent = 0;

        var (startUtc, _) = IstDateHelper.GetCurrentMonthBoundariesUtc();
        _db.Orders.Add(MakeOrder(startUtc.AddHours(1)));
        _db.Orders.Add(MakeOrder(startUtc.AddHours(2))); // hits MaxOrdersPerMonth = 2
        await _db.SaveChangesAsync();

        var allowed = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(200, allowed.StatusCode);

        var usage = await _quota.GetTenantUsageAsync(_orgId);
        Assert.True(usage!.IsOrderQuotaExceeded);
        Assert.False(usage.IsOrderHardBlocked);
    }

    [Fact]
    public async Task HardStopWithGracePercent_UsesDecimalFloorMath_AndBlocksAtEffectiveLimit()
    {
        Assert.Equal(110, TenantQuotaService.ComputeEffectiveOrderLimit(100, 10));
        Assert.Equal(2, TenantQuotaService.ComputeEffectiveOrderLimit(2, 20)); // floor(2.4) = 2
        Assert.Equal(3, TenantQuotaService.ComputeEffectiveOrderLimit(2, 50)); // floor(3.0) = 3

        var org = await _db.Organizations.FindAsync(_orgId);
        org!.QuotaHardStopEnabled = true;
        org.QuotaGracePercent = 50; // effective limit = 3 for MaxOrdersPerMonth = 2

        var (startUtc, _) = IstDateHelper.GetCurrentMonthBoundariesUtc();
        _db.Orders.Add(MakeOrder(startUtc.AddHours(1)));
        _db.Orders.Add(MakeOrder(startUtc.AddHours(2)));
        await _db.SaveChangesAsync();

        var inGrace = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(200, inGrace.StatusCode);

        var usage = await _quota.GetTenantUsageAsync(_orgId);
        Assert.True(usage!.IsInOrderGracePeriod);
        Assert.False(usage.IsOrderHardBlocked);
        Assert.Equal(3, usage.EffectiveOrderLimit);

        _db.Orders.Add(MakeOrder(startUtc.AddHours(3))); // hits effective limit = 3
        await _db.SaveChangesAsync();

        var blocked = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(403, blocked.StatusCode);
    }

    [Fact]
    public async Task ExpiredTrialWithinGraceDays_AllowsOrdersAndFlagsGrace_ThenBlocksAfterGrace()
    {
        var org = await _db.Organizations.FindAsync(_orgId);
        org!.Status = OrganizationStatus.Trial;
        org.TrialEndsAt = DateTime.UtcNow.AddDays(-1);
        org.TrialGraceDays = 3;
        await _db.SaveChangesAsync();

        var allowed = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(200, allowed.StatusCode);

        var usage = await _quota.GetTenantUsageAsync(_orgId);
        Assert.True(usage!.IsTrialExpired);
        Assert.True(usage.IsInTrialGracePeriod);
        Assert.False(usage.IsTrialHardBlocked);

        org.TrialEndsAt = DateTime.UtcNow.AddDays(-4);
        await _db.SaveChangesAsync();

        var blocked = await _quota.EnsureCanCreateOrderAsync(_orgId);
        Assert.Equal(403, blocked.StatusCode);
    }

    [Fact]
    public async Task OrderService_CreateOrderAsync_QuotaExceeded_Returns403AndPersistsNothing()
    {
        var (startUtc, _) = IstDateHelper.GetCurrentMonthBoundariesUtc();
        _db.VendorSettings.Add(new VendorSettings
        {
            Id = Guid.NewGuid(),
            OrganizationId = _orgId,
            CompanyName = "Quota School",
            InvoicePrefix = "QT",
            StateId = _stateId,
            IsActive = true
        });
        _db.Orders.Add(MakeOrder(startUtc.AddHours(1)));
        _db.Orders.Add(MakeOrder(startUtc.AddHours(2))); // hits MaxOrdersPerMonth = 2
        await _db.SaveChangesAsync();

        var tenantContext = new TenantContext();
        using (tenantContext.BeginScope(_orgId))
        {
            var options = new DbContextOptionsBuilder<HimgiriDbContext>().UseSqlite(_connection).Options;
            await using var scopedDb = new HimgiriDbContext(options, tenantContext);
            var orderService = new OrderService(
                new Himgiri.Infrastructure.Repositories.OrderRepository(scopedDb),
                new Himgiri.Infrastructure.Repositories.ItemRepository(scopedDb),
                new Himgiri.Infrastructure.Repositories.GradeRepository(scopedDb),
                new Himgiri.Infrastructure.Data.Transactions.UnitOfWork(
                    scopedDb,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<Himgiri.Infrastructure.Data.Transactions.UnitOfWork>.Instance),
                scopedDb,
                new TaxService(),
                new ExcelService(),
                new CsvService(),
                null,
                null,
                null,
                tenantContext,
                new TenantQuotaService(scopedDb));

            var res = await orderService.CreateOrderAsync(new CreateOrderRequest(
                "Parent Name",
                "parent@test.local",
                "9876543210",
                "Line 1",
                "",
                "Pune",
                "411057",
                _stateId,
                null,
                null,
                new List<OrderItemRequest> { new(Guid.NewGuid(), 1, false) },
                true));

            Assert.Equal(403, res.StatusCode);
            Assert.DoesNotContain("2/", res.Message);
        }
    }
}
