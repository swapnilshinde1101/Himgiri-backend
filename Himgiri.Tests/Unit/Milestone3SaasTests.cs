using System.Security.Cryptography;
using System.Text;
using Himgiri.API.Controllers;
using Himgiri.Core.Constants;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Models;
using Himgiri.Core.Security;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Himgiri.Tests.TestHelpers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Himgiri.Tests.Unit;

public class Milestone3SaasTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly IDataProtectionProvider _dp;
    private readonly IConfiguration _config;
    private readonly IMemoryCache _cache;

    public Milestone3SaasTests()
    {
        _connection = SqliteDbContextFactory.CreateOpenConnection();
        using var seedCtx = SqliteDbContextFactory.CreateContext(_connection);
        seedCtx.Database.EnsureCreated();

        _dp = new EphemeralDataProtectionProvider();
        _cache = new MemoryCache(new MemoryCacheOptions());
        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "Jodo:BaseUrl", "https://platform.jodo.test" },
                { "Jodo:ApiKey", "platform-api-key" },
                { "Jodo:WebhookSecret", "platform-webhook-secret" },
                { "Email:SmtpHost", "smtp.platform.test" },
                { "Email:SmtpPort", "587" },
                { "Email:SenderEmail", "platform@example.com" },
                { "Email:SenderName", "Platform Default" },
                { "Email:Password", "real-platform-secret-password" },
                { "Jwt:Key", "TestSecretKeyForMilestone3Tests1234567890!" },
                { "App:ApiBaseUrl", "https://api.saas.test" },
                { "App:FrontendUrl", "https://app.saas.test" },
                { "Saas:BaseDomain", "saas.test" }
            })
            .Build();
    }

    private HimgiriDbContext OpenDb(TenantContext tenantContext) =>
        SqliteDbContextFactory.CreateContext(_connection, tenantContext);

    private static string SignHmac(string rawBody, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();
    }

    [Fact]
    public async Task TenantOnboardingService_CreatesAllTenantArtifactsAtomically_AndEnforcesUniqueness()
    {
        var tenantCtx = new TenantContext();
        using var db = OpenDb(tenantCtx);
        var resolver = new TenantResolverService(db, _cache, _config);
        var onboarding = new TenantOnboardingService(db, tenantCtx, resolver, NullLogger<TenantOnboardingService>.Instance);

        var request = new CreateTenantRequest(
            Name: "St. Xavier School",
            Slug: "st-xavier",
            AdminName: "Principal Xavier",
            AdminEmail: "admin@stxavier.test",
            AdminPassword: "StrongPassword123!",
            InvoicePrefix: "SXV"
        );

        var created = await onboarding.CreateTenantAsync(request);
        Assert.Equal(201, created.StatusCode);
        var newOrgId = created.Data!.Id;

        using (tenantCtx.BeginPlatformScope())
        {
            Assert.True(await db.Organizations.AnyAsync(o => o.Id == newOrgId && o.Slug == "st-xavier"));
            Assert.True(await db.OrganizationBrandings.AnyAsync(b => b.OrganizationId == newOrgId));
            Assert.True(await db.VendorSettings.AnyAsync(v => v.OrganizationId == newOrgId && v.InvoicePrefix == "SXV"));
            Assert.True(await db.EmailConfigurations.AnyAsync(e => e.OrganizationId == newOrgId && !e.IsConfigured));
            Assert.True(await db.OrganizationPaymentConfigs.AnyAsync(p => p.OrganizationId == newOrgId));
            Assert.True(await db.OrganizationWhatsAppConfigs.AnyAsync(w => w.OrganizationId == newOrgId));

            var cats = await db.ItemCategories.Where(c => c.OrganizationId == newOrgId).ToListAsync();
            Assert.Equal(5, cats.Count);
            Assert.Single(cats, c => c.SystemCode == TenantConstants.DeliveryCategorySystemCode);

            var membership = await db.UserOrganizationRoles.Include(m => m.User)
                .FirstOrDefaultAsync(m => m.OrganizationId == newOrgId);
            Assert.NotNull(membership);
            Assert.Equal(AdminRole.SuperAdmin, membership!.Role);
            Assert.True(membership.IsPrimaryAdmin);
            Assert.True(BCrypt.Net.BCrypt.Verify("StrongPassword123!", membership.User.PasswordHash));
        }

        // Duplicate slug rejected
        var dupSlug = await onboarding.CreateTenantAsync(request with { AdminEmail = "other@stxavier.test" });
        Assert.Equal(409, dupSlug.StatusCode);

        // Reserved slug rejected
        var reserved = await onboarding.CreateTenantAsync(request with { Slug = "admin", AdminEmail = "other2@stxavier.test" });
        Assert.Equal(400, reserved.StatusCode);

        // Reusing existing email without explicit opt-in rejected
        var dupEmail = await onboarding.CreateTenantAsync(request with { Slug = "st-xavier-2" });
        Assert.Equal(409, dupEmail.StatusCode);
    }

    [Fact]
    public async Task PaymentConfigResolver_And_JodoGateway_IsolateTenantSecrets()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var apiProtector = _dp.CreateProtector(DataProtectionPurposes.PaymentApiKey);
        var secretProtector = _dp.CreateProtector(DataProtectionPurposes.PaymentWebhookSecret);

        var ctx = new TenantContext();
        using var db = OpenDb(ctx);
        using (ctx.BeginPlatformScope())
        {
            db.Organizations.AddRange(
                new Organization { Id = tenantA, Name = "School A", Slug = "school-a-pay", Status = OrganizationStatus.Active, IsActive = true },
                new Organization { Id = tenantB, Name = "School B", Slug = "school-b-pay", Status = OrganizationStatus.Active, IsActive = true }
            );
            db.OrganizationPaymentConfigs.AddRange(
                new OrganizationPaymentConfig
                {
                    OrganizationId = tenantA,
                    PaymentMode = PaymentMode.TenantOwnGateway,
                    Provider = "Jodo",
                    BaseUrl = "https://tenant-a.jodo.test",
                    ApiKeyEncrypted = apiProtector.Protect("secret-key-A"),
                    WebhookSecretEncrypted = secretProtector.Protect("webhook-secret-A"),
                    IsEnabled = true
                },
                new OrganizationPaymentConfig
                {
                    OrganizationId = tenantB,
                    PaymentMode = PaymentMode.PlatformManaged,
                    Provider = "Jodo",
                    IsEnabled = true
                }
            );
            await db.SaveChangesAsync();
        }

        var resolver = new PaymentConfigResolver(db, _config, _dp, NullLogger<PaymentConfigResolver>.Instance);
        var cfgA = await resolver.ResolveAsync(tenantA);
        var cfgB = await resolver.ResolveAsync(tenantB);

        Assert.Equal(PaymentMode.TenantOwnGateway, cfgA!.Mode);
        Assert.Equal("secret-key-A", cfgA.ApiKey);
        Assert.Equal("webhook-secret-A", cfgA.WebhookSecret);

        Assert.Equal(PaymentMode.PlatformManaged, cfgB!.Mode);
        Assert.Equal("platform-api-key", cfgB.ApiKey);
        Assert.Equal("platform-webhook-secret", cfgB.WebhookSecret);

        var gateway = new JodoGatewayService(new HttpClient(), resolver, ctx);
        const string body = "{\"event\":\"ping\"}";

        // Tenant A accepts only Tenant A's signature, NOT Tenant B's/platform's
        Assert.True(await gateway.VerifyWebhookSignatureAsync(body, SignHmac(body, "webhook-secret-A"), tenantA));
        Assert.False(await gateway.VerifyWebhookSignatureAsync(body, SignHmac(body, "platform-webhook-secret"), tenantA));
        Assert.True(await gateway.VerifyWebhookSignatureAsync(body, SignHmac(body, "platform-webhook-secret"), tenantB));
    }

    [Fact]
    public async Task PaymentSettings_And_WhatsAppSettings_EncryptSecrets_AndNeverReturnRawValues()
    {
        var orgId = Guid.NewGuid();
        var ctx = new TenantContext();
        using var db = OpenDb(ctx);
        using (ctx.BeginPlatformScope())
        {
            db.Organizations.Add(new Organization { Id = orgId, Name = "Secret Test School", Slug = "secret-school", Status = OrganizationStatus.Active, IsActive = true });
            await db.SaveChangesAsync();
        }

        using (ctx.BeginScope(orgId, "secret-school"))
        {
            var resolver = new TenantResolverService(db, _cache, _config);
            var settingsSvc = new TenantSettingsService(db, resolver, _dp);
            var payController = new PaymentSettingsController(settingsSvc, _config)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            payController.HttpContext.Request.Scheme = "https";
            payController.HttpContext.Request.Host = new HostString("api.saas.test");

            var paySave = await payController.UpdateSettings(new UpdatePaymentSettingsRequest(
                PaymentMode.TenantOwnGateway, "Jodo", "https://pay.test", "raw-api-key-999", "raw-wh-secret-888", "sub-1", true, true
            ), default);

            var payOk = Assert.IsType<ObjectResult>(paySave);
            Assert.Equal(200, payOk.StatusCode);
            var payDto = Assert.IsType<JsonModel<PaymentSettingsDto>>(payOk.Value).Data!;
            Assert.True(payDto.HasApiKey);
            Assert.True(payDto.HasWebhookSecret);
            Assert.EndsWith("/api/payments/webhook/secret-school", payDto.WebhookUrl);

            var storedPay = await db.OrganizationPaymentConfigs.FirstAsync();
            Assert.NotEqual("raw-api-key-999", storedPay.ApiKeyEncrypted);
            Assert.NotEqual("raw-wh-secret-888", storedPay.WebhookSecretEncrypted);
            Assert.Equal("raw-api-key-999", _dp.CreateProtector(DataProtectionPurposes.PaymentApiKey).Unprotect(storedPay.ApiKeyEncrypted!));

            var waController = new WhatsAppSettingsController(settingsSvc);
            var waSave = await waController.UpdateSettings(new UpdateWhatsAppSettingsRequest(
                "CloudApi", "https://wa.test/send", "wa-secret-777", "12345", "Secret School", true
            ), default);

            var waOk = Assert.IsType<ObjectResult>(waSave);
            Assert.Equal(200, waOk.StatusCode);
            var waDto = Assert.IsType<JsonModel<WhatsAppSettingsDto>>(waOk.Value).Data!;
            Assert.True(waDto.HasApiKey);

            var storedWa = await db.OrganizationWhatsAppConfigs.FirstAsync();
            Assert.NotEqual("wa-secret-777", storedWa.ApiKeyEncrypted);
            Assert.Equal("wa-secret-777", _dp.CreateProtector(DataProtectionPurposes.WhatsAppApiKey).Unprotect(storedWa.ApiKeyEncrypted!));
        }
    }

    [Fact]
    public async Task PublicTenantsController_ReturnsBrandingOnly_And404OnMissing()
    {
        var orgId = Guid.NewGuid();
        var ctx = new TenantContext();
        using var db = OpenDb(ctx);
        using (ctx.BeginPlatformScope())
        {
            db.Organizations.Add(new Organization { Id = orgId, Name = "Public Academy", Slug = "public-academy", Status = OrganizationStatus.Active, IsActive = true });
            db.OrganizationBrandings.Add(new OrganizationBranding
            {
                OrganizationId = orgId,
                StorefrontTitle = "Public Academy Store",
                PrimaryColor = "#112233",
                SecondaryColor = "#445566",
                AccentColor = "#778899"
            });
            await db.SaveChangesAsync();
        }

        var resolver = new TenantResolverService(db, _cache, _config);
        var platformSvc = new PlatformTenantService(db, ctx, resolver, new AuthService(db, _config));
        var controller = new PublicTenantsController(platformSvc)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var ok = Assert.IsType<ObjectResult>(await controller.Resolve(null, "public-academy", default));
        Assert.Equal(200, ok.StatusCode);
        var data = Assert.IsType<JsonModel<PublicTenantResolveDto>>(ok.Value).Data!;
        Assert.Equal("Public Academy Store", data.Branding.StorefrontTitle);
        Assert.Equal("#112233", data.Branding.PrimaryColor);

        var notFound = Assert.IsType<ObjectResult>(await controller.Resolve(null, "does-not-exist", default));
        Assert.Equal(404, notFound.StatusCode);
    }

    [Fact]
    public async Task EmailService_NonDefaultTenant_DoesNotUsePlatformSmtpCredentials()
    {
        var tenantB = Guid.NewGuid();
        var ctx = new TenantContext();
        using var db = OpenDb(ctx);
        using (ctx.BeginPlatformScope())
        {
            db.Organizations.Add(new Organization { Id = tenantB, Name = "Isolated School B", Slug = "isolated-b", Status = OrganizationStatus.Active, IsActive = true });
            await db.SaveChangesAsync();
        }

        using (ctx.BeginScope(tenantB, "isolated-b"))
        {
            var svc = new EmailService(db, _config, NullLogger<EmailService>.Instance, _dp);
            // Because Tenant B has no EmailConfiguration and is NOT Tenant #1, SendEmailAsync runs
            // in simulated mode (returns true) instead of attempting to connect to smtp.platform.test
            // with platform credentials. Test email explicitly reports missing host/password.
            var (success, message) = await svc.SendTestEmailAsync("parent@test.com");
            Assert.False(success);
            Assert.Contains("SMTP Host is missing", message);
        }
    }

    public void Dispose()
    {
        _cache.Dispose();
        _connection.Dispose();
    }
}
