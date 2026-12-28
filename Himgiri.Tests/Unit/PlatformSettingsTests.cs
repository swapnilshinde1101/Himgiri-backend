using Himgiri.Core.Constants;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Validation;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Himgiri.Tests.Unit;

public class PlatformSettingsTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly TenantContext _tenantContext;
    private readonly IDisposable _platformScope;
    private readonly IMemoryCache _cache;
    private readonly PlatformSettingsService _service;

    public PlatformSettingsTests()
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

        _cache = new MemoryCache(new MemoryCacheOptions());
        _service = new PlatformSettingsService(_db, _cache);
    }

    public void Dispose()
    {
        _platformScope.Dispose();
        _cache.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task GetPublicBrandingAsync_ReturnsSeededKitFlow_AndUpdateInvalidatesCacheImmediately()
    {
        var initial = await _service.GetPublicBrandingAsync();
        Assert.Equal("KitFlow", initial.AppName);
        Assert.Equal("KitFlow", initial.PoweredByText);

        var updated = await _service.UpdateSettingsAsync(new UpdatePlatformSettingsRequest(
            AppName: "ClassCart",
            Tagline: "Campus Store OS",
            LogoUrl: "https://cdn.example.com/logo.png",
            FaviconUrl: "https://cdn.example.com/fav.ico",
            SupportEmail: "help@classcart.in",
            PoweredByText: "ClassCart India",
            AlertEmail: "ops@classcart.in"));

        Assert.Equal(200, updated.StatusCode);
        Assert.Equal("ops@classcart.in", updated.Data!.AlertEmail);

        // Cache must reflect the rename immediately with zero restart
        var refreshed = await _service.GetPublicBrandingAsync();
        Assert.Equal("ClassCart", refreshed.AppName);
        Assert.Equal("Campus Store OS", refreshed.Tagline);
        Assert.Equal("ClassCart India", refreshed.PoweredByText);
        Assert.Equal("help@classcart.in", refreshed.SupportEmail);

        // Blank PoweredByText stays null in DB so renaming AppName updates footer attribution automatically
        var renamed = await _service.UpdateSettingsAsync(new UpdatePlatformSettingsRequest(
            AppName: "KitDesk\r\n",
            PoweredByText: ""));
        Assert.Equal(200, renamed.StatusCode);
        Assert.Null(renamed.Data!.PoweredByText);
        Assert.Equal("KitDesk", renamed.Data.AppName);

        var afterRename = await _service.GetPublicBrandingAsync();
        Assert.Equal("KitDesk", afterRename.AppName);
        Assert.Equal("KitDesk", afterRename.PoweredByText);
    }

    [Fact]
    public void UpdatePlatformSettingsRequestValidator_RejectsUnsafeUrlsAndInvalidFields()
    {
        var validator = new UpdatePlatformSettingsRequestValidator();

        var bad = validator.Validate(new UpdatePlatformSettingsRequest(
            AppName: "",
            LogoUrl: "javascript:alert(1)",
            FaviconUrl: "data:text/html,<script>",
            SupportEmail: "not-an-email",
            AlertEmail: "also-bad"));

        Assert.False(bad.IsValid);
        Assert.Contains(bad.Errors, e => e.PropertyName == "AppName");
        Assert.Contains(bad.Errors, e => e.PropertyName == "LogoUrl");
        Assert.Contains(bad.Errors, e => e.PropertyName == "FaviconUrl");
        Assert.Contains(bad.Errors, e => e.PropertyName == "SupportEmail");
        Assert.Contains(bad.Errors, e => e.PropertyName == "AlertEmail");

        var good = validator.Validate(new UpdatePlatformSettingsRequest(
            AppName: "KitFlow",
            LogoUrl: "https://cdn.example.com/logo.png",
            SupportEmail: "support@kitflow.in",
            AlertEmail: "ops@kitflow.in"));

        Assert.True(good.IsValid);
    }

    private sealed class CapturingEmailService : IEmailService
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = new();
        public Task<bool> SendEmailAsync(string toEmail, string subject, string htmlBody, byte[]? attachmentBytes = null, string? attachmentFileName = null, CancellationToken ct = default)
        {
            Sent.Add((toEmail, subject, htmlBody));
            return Task.FromResult(true);
        }
        public Task<(bool Success, string Message)> SendTestEmailAsync(string toEmail, string? smtpHost = null, int? smtpPort = null, string? senderEmail = null, string? senderName = null, string? smtpPassword = null, bool? enableSsl = null, string? smtpUsername = null, CancellationToken ct = default) =>
            Task.FromResult((true, "ok"));
    }

    [Fact]
    public async Task TenantQuotaAlertJob_UsesDynamicAppNameAndAlertEmailFromPlatformSettings()
    {
        await _service.UpdateSettingsAsync(new UpdatePlatformSettingsRequest(
            AppName: "CampusKit",
            AlertEmail: "billing@campuskit.in"));

        var orgId = Guid.NewGuid();
        var stateId = Guid.NewGuid();
        _db.States.Add(new State { Id = stateId, StateCode = "MH", StateName = "Maharashtra", GstStateCode = "27", IsActive = true });
        _db.Organizations.Add(new Organization
        {
            Id = orgId,
            Name = "Dynamic Test School",
            Slug = "dynamic-test",
            Status = OrganizationStatus.Trial,
            PlanTier = "Trial",
            TrialEndsAt = DateTime.UtcNow.AddDays(3),
            TrialGraceDays = 3,
            IsActive = true
        });
        await _db.SaveChangesAsync();

        var email = new CapturingEmailService();
        var job = new TenantQuotaAlertJob(
            _db,
            _tenantContext,
            new TenantQuotaService(_db),
            email,
            new ConfigurationBuilder().Build(),
            NullLogger<TenantQuotaAlertJob>.Instance,
            _service);

        await job.RunDailyAlertsAsync();

        Assert.Contains(email.Sent, m =>
            m.To == "billing@campuskit.in" &&
            m.Subject.StartsWith("[CampusKit]") &&
            m.Body.Contains("Sent by CampusKit"));
    }
}
