using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Himgiri.Tests.Unit;

public class TenantQuotaAlertJobTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly TenantContext _tenantContext;
    private readonly IDisposable _platformScope;
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _stateId = Guid.NewGuid();

    public TenantQuotaAlertJobTests()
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

        _db.States.Add(new State
        {
            Id = _stateId,
            StateCode = "KA",
            StateName = "Karnataka",
            GstStateCode = "29",
            IsActive = true
        });

        _db.Organizations.Add(new Organization
        {
            Id = _orgId,
            Name = "Alert Test School",
            Slug = "alert-test",
            Status = OrganizationStatus.Trial,
            PlanTier = "Trial",
            TrialEndsAt = DateTime.UtcNow.AddDays(5),
            TrialGraceDays = 3,
            MaxOrdersPerMonth = 5,
            QuotaHardStopEnabled = false,
            IsActive = true
        });

        var admin = new AdminUser
        {
            Id = Guid.NewGuid(),
            Name = "School Admin",
            Email = "admin@alertschool.test",
            PasswordHash = "hash",
            Role = AdminRole.SuperAdmin,
            IsActive = true
        };
        _db.AdminUsers.Add(admin);
        _db.UserOrganizationRoles.Add(new UserOrganizationRole
        {
            Id = Guid.NewGuid(),
            UserId = admin.Id,
            OrganizationId = _orgId,
            Role = AdminRole.SuperAdmin,
            IsPrimaryAdmin = true,
            IsActive = true
        });

        var (startUtc, _) = IstDateHelper.GetCurrentMonthBoundariesUtc();
        for (var i = 0; i < 4; i++)
        {
            _db.Orders.Add(new Order
            {
                Id = Guid.NewGuid(),
                OrganizationId = _orgId,
                InvoiceNumber = $"AL-{i}",
                CustomerName = "Parent",
                Email = "p@test.local",
                Mobile = "9876543210",
                AddressLine1 = "Addr",
                City = "Bengaluru",
                Pincode = "560001",
                SellerStateId = _stateId,
                CustomerStateId = _stateId,
                Status = OrderStatus.Confirmed,
                PaymentStatus = PaymentStatus.Success,
                CreatedAt = startUtc.AddMinutes(10 + i)
            });
        }

        _db.SaveChanges();
    }

    public void Dispose()
    {
        _platformScope.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    private sealed class RecordingEmailService : IEmailService
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = new();
        public bool ReturnSuccess { get; set; } = true;

        public Task<bool> SendEmailAsync(
            string toEmail,
            string subject,
            string htmlBody,
            byte[]? attachmentBytes = null,
            string? attachmentFileName = null,
            CancellationToken ct = default)
        {
            Sent.Add((toEmail, subject, htmlBody));
            return Task.FromResult(ReturnSuccess);
        }

        public Task<(bool Success, string Message)> SendTestEmailAsync(
            string toEmail, string? smtpHost = null, int? smtpPort = null, string? senderEmail = null,
            string? senderName = null, string? smtpPassword = null, bool? enableSsl = null,
            string? smtpUsername = null, CancellationToken ct = default) =>
            Task.FromResult((true, "ok"));
    }

    [Fact]
    public async Task RunDailyAlertsAsync_SendsOncePerThresholdAndStage_AndResetsOnQuotaExpansion()
    {
        var email = new RecordingEmailService();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Platform:AlertEmail"] = "ops@platform.test" })
            .Build();
        var job = new TenantQuotaAlertJob(
            _db,
            _tenantContext,
            new TenantQuotaService(_db),
            email,
            config,
            NullLogger<TenantQuotaAlertJob>.Instance);

        await job.RunDailyAlertsAsync();

        // Expect 80% quota alert + 7d trial alert sent to school admin + platform superadmin + ops email
        Assert.Contains(email.Sent, m => m.Subject.Contains("80%") && m.To == "admin@alertschool.test");
        Assert.Contains(email.Sent, m => m.Subject.Contains("expires on") && m.To == "ops@platform.test");
        var firstRunCount = email.Sent.Count;

        // Re-running the same day must NOT resend duplicates
        await job.RunDailyAlertsAsync();
        Assert.Equal(firstRunCount, email.Sent.Count);

        // Raising MaxOrdersPerMonth & changing TrialEndsAt via PlatformTenantService writes audit logs and resets markers
        var resolver = new TenantResolverService(_db, new MemoryCache(new MemoryCacheOptions()), config);
        var platformService = new PlatformTenantService(_db, _tenantContext, resolver, null!);
        var actorId = Guid.NewGuid();
        var updateRes = await platformService.UpdateTenantAsync(
            _orgId,
            new UpdateTenantRequest(
                "Alert Test School",
                null,
                "Trial",
                DateTime.UtcNow.AddDays(6),
                10,
                5,
                QuotaHardStopEnabled: true,
                QuotaGracePercent: 15,
                TrialGraceDays: 5,
                Reason: "Peak season boost"),
            actorUserId: actorId,
            actorEmail: "ops@platform.test");
        Assert.Equal(200, updateRes.StatusCode);

        var reloaded = await _db.Organizations.AsNoTracking().SingleAsync(o => o.Id == _orgId);
        Assert.Null(reloaded.LastOrderQuotaAlertMonth);
        Assert.Null(reloaded.LastOrderQuotaAlertLevel);
        Assert.Null(reloaded.LastTrialAlertStage);
        Assert.True(reloaded.QuotaHardStopEnabled);
        Assert.Equal(15, reloaded.QuotaGracePercent);
        Assert.Equal(5, reloaded.TrialGraceDays);

        var logs = await platformService.GetTenantAuditLogsAsync(_orgId);
        Assert.Equal(200, logs.StatusCode);
        Assert.Contains(logs.Data!, l => l.FieldName == "MaxOrdersPerMonth" && l.OldValue == "5" && l.NewValue == "10" && l.ActorEmail == "ops@platform.test" && l.Reason == "Peak season boost");
        Assert.Contains(logs.Data!, l => l.FieldName == "QuotaHardStopEnabled" && l.OldValue == "False" && l.NewValue == "True");
    }

    [Fact]
    public async Task RunDailyAlertsAsync_DoesNotStampIdempotencyWhenEmailFails()
    {
        var email = new RecordingEmailService { ReturnSuccess = false };
        var config = new ConfigurationBuilder().Build();
        var job = new TenantQuotaAlertJob(
            _db,
            _tenantContext,
            new TenantQuotaService(_db),
            email,
            config,
            NullLogger<TenantQuotaAlertJob>.Instance);

        await job.RunDailyAlertsAsync();

        var reloaded = await _db.Organizations.AsNoTracking().SingleAsync(o => o.Id == _orgId);
        Assert.Null(reloaded.LastOrderQuotaAlertLevel);
        Assert.Null(reloaded.LastTrialAlertStage);
    }
}
