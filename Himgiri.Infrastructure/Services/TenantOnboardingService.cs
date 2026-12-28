using System.Text.RegularExpressions;
using Himgiri.Core.Constants;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Atomically provisions a new SaaS tenant with branding, vendor settings, email/payment/WhatsApp
/// configs, default categories (including SystemCode = "DELIVERY"), and initial SuperAdmin membership.
/// </summary>
public sealed class TenantOnboardingService : ITenantOnboardingService
{
    private static readonly Regex SlugRegex = new(@"^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.Compiled);
    private static readonly HashSet<string> ReservedSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        "www", "app", "admin", "api", "platform", "static", "cdn", "assets", "mail", "docs", "status"
    };

    private readonly HimgiriDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolverService _resolver;
    private readonly ILogger<TenantOnboardingService> _logger;
    private readonly IPlatformSettingsService? _platformSettings;

    public TenantOnboardingService(
        HimgiriDbContext db,
        ITenantContext tenantContext,
        ITenantResolverService resolver,
        ILogger<TenantOnboardingService> logger,
        IPlatformSettingsService? platformSettings = null)
    {
        _db = db;
        _tenantContext = tenantContext;
        _resolver = resolver;
        _logger = logger;
        _platformSettings = platformSettings;
    }

    public async Task<JsonModel<PlatformTenantDetailDto>> CreateTenantAsync(
        CreateTenantRequest request,
        CancellationToken ct = default,
        Guid? actorUserId = null,
        string? actorEmail = null)
    {
        if (request == null)
            return JsonModel<PlatformTenantDetailDto>.Error("Invalid request body.", 400);

        if (string.IsNullOrWhiteSpace(request.Name))
            return JsonModel<PlatformTenantDetailDto>.Error("Organization name is required.", 400);

        var slug = (request.Slug ?? string.Empty).Trim().ToLowerInvariant();
        if (!SlugRegex.IsMatch(slug) || ReservedSlugs.Contains(slug))
            return JsonModel<PlatformTenantDetailDto>.Error("Slug must be 1-63 lowercase alphanumeric/hyphen characters and cannot be a reserved name.", 400);

        var adminEmail = (request.AdminEmail ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(adminEmail) || !adminEmail.Contains('@') || !adminEmail.Contains('.'))
            return JsonModel<PlatformTenantDetailDto>.Error("A valid initial admin email is required.", 400);

        if (string.IsNullOrWhiteSpace(request.AdminName))
            return JsonModel<PlatformTenantDetailDto>.Error("Initial admin name is required.", 400);

        string? normalizedDomain = string.IsNullOrWhiteSpace(request.CustomDomain)
            ? null
            : request.CustomDomain.Trim().ToLowerInvariant();

        using (_tenantContext.BeginPlatformScope())
        {
            var slugExists = await _db.Organizations
                .AnyAsync(o => o.Slug.ToLower() == slug && !o.IsDeleted, ct);
            if (slugExists)
                return JsonModel<PlatformTenantDetailDto>.Error($"An organization with slug '{slug}' already exists.", 409);

            if (normalizedDomain != null)
            {
                var domainExists = await _db.Organizations
                    .AnyAsync(o => o.CustomDomain != null && o.CustomDomain.ToLower() == normalizedDomain && !o.IsDeleted, ct);
                if (domainExists)
                    return JsonModel<PlatformTenantDetailDto>.Error($"Custom domain '{normalizedDomain}' is already assigned to another organization.", 409);
            }

            var existingUser = await _db.AdminUsers
                .FirstOrDefaultAsync(u => u.Email.ToLower() == adminEmail && !u.IsDeleted, ct);

            if (existingUser != null && !request.ReuseExistingAdminUser)
                return JsonModel<PlatformTenantDetailDto>.Error("An admin account with this email already exists. Set reuseExistingAdminUser=true to attach it.", 409);

            if (existingUser == null && (string.IsNullOrWhiteSpace(request.AdminPassword) || request.AdminPassword.Trim().Length < 8))
                return JsonModel<PlatformTenantDetailDto>.Error("Initial admin password must be at least 8 characters.", 400);

            Guid? resolvedStateId = request.StateId;
            if (resolvedStateId.HasValue && resolvedStateId.Value != Guid.Empty)
            {
                var stateExists = await _db.States.AnyAsync(s => s.Id == resolvedStateId.Value && s.IsActive, ct);
                if (!stateExists)
                    return JsonModel<PlatformTenantDetailDto>.Error("Selected state does not exist or is inactive.", 400);
            }
            else
            {
                // Default to Maharashtra (GST code 27) if available, else first active state
                resolvedStateId = await _db.States
                    .Where(s => s.IsActive)
                    .OrderByDescending(s => s.GstStateCode == "27")
                    .ThenBy(s => s.StateName)
                    .Select(s => (Guid?)s.Id)
                    .FirstOrDefaultAsync(ct);
            }

            // Load shared statutory GST rates for default category creation (sort in-memory for SQLite compatibility)
            var statutoryRates = (await _db.GstRates
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(g => g.OrganizationId == null && g.IsActive && !g.IsDeleted)
                .ToListAsync(ct))
                .OrderBy(g => g.Rate)
                .ToList();

            if (!statutoryRates.Any())
                return JsonModel<PlatformTenantDetailDto>.Error("No active statutory GST rates found. Seed GST rates before onboarding tenants.", 500);

            var rate0 = statutoryRates.FirstOrDefault(r => r.Rate == 0m) ?? statutoryRates.First();
            var rate12 = statutoryRates.FirstOrDefault(r => r.Rate == 12m) ?? statutoryRates.First();
            var rate18 = statutoryRates.FirstOrDefault(r => r.Rate == 18m) ?? statutoryRates.Last();

            var invoicePrefix = !string.IsNullOrWhiteSpace(request.InvoicePrefix)
                ? request.InvoicePrefix.Trim().ToUpperInvariant()
                : BuildInvoicePrefix(slug);

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                var planTier = string.IsNullOrWhiteSpace(request.PlanTier) ? "Standard" : request.PlanTier.Trim();
                var isTrial = string.Equals(planTier, "Trial", StringComparison.OrdinalIgnoreCase);

                var org = new Organization
                {
                    Id = Guid.NewGuid(),
                    Name = request.Name.Trim(),
                    Slug = slug,
                    CustomDomain = normalizedDomain,
                    IsCustomDomainVerified = false,
                    Status = isTrial ? OrganizationStatus.Trial : OrganizationStatus.Active,
                    PlanTier = planTier,
                    TrialEndsAt = isTrial
                        ? (request.TrialEndsAt?.ToUniversalTime() ?? IstDateHelper.DefaultTrialEndUtc(14))
                        : request.TrialEndsAt?.ToUniversalTime(),
                    MaxOrdersPerMonth = request.MaxOrdersPerMonth,
                    MaxStaffUsers = request.MaxStaffUsers,
                    QuotaHardStopEnabled = request.QuotaHardStopEnabled,
                    QuotaGracePercent = Math.Clamp(request.QuotaGracePercent, 0, 100),
                    TrialGraceDays = Math.Clamp(request.TrialGraceDays, 0, 30),
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                var platformTagline = TenantConstants.DefaultPlatformTagline;
                if (_platformSettings != null)
                {
                    var pb = await _platformSettings.GetPublicBrandingAsync(ct);
                    platformTagline = !string.IsNullOrWhiteSpace(pb.Tagline)
                        ? pb.Tagline
                        : $"Powered by {pb.AppName}";
                }

                var branding = new OrganizationBranding
                {
                    Id = Guid.NewGuid(),
                    OrganizationId = org.Id,
                    StorefrontTitle = org.Name,
                    PrimaryColor = string.IsNullOrWhiteSpace(request.PrimaryColor) ? "#0F172A" : request.PrimaryColor.Trim(),
                    SecondaryColor = string.IsNullOrWhiteSpace(request.SecondaryColor) ? "#4F46E5" : request.SecondaryColor.Trim(),
                    AccentColor = string.IsNullOrWhiteSpace(request.AccentColor) ? "#10B981" : request.AccentColor.Trim(),
                    SupportEmail = string.IsNullOrWhiteSpace(request.SupportEmail) ? adminEmail : request.SupportEmail.Trim(),
                    SupportPhone = request.SupportPhone?.Trim(),
                    FooterText = $"{org.Name} — {platformTagline}",
                    InvoiceFooterNote = $"{org.Name} — Dispatch & Logistics Manifest",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                var vendorSettings = new VendorSettings
                {
                    Id = Guid.NewGuid(),
                    OrganizationId = org.Id,
                    CompanyName = org.Name,
                    Gstin = "GSTIN_PENDING",
                    Address = string.Empty,
                    ContactEmail = branding.SupportEmail ?? adminEmail,
                    ContactPhone = branding.SupportPhone ?? string.Empty,
                    InvoicePrefix = invoicePrefix,
                    LastInvoiceNumber = 0,
                    DefaultLowStockThreshold = 10,
                    StateId = resolvedStateId,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                var emailConfig = new EmailConfiguration
                {
                    Id = Guid.NewGuid(),
                    OrganizationId = org.Id,
                    SmtpHost = "smtp.gmail.com",
                    SmtpPort = 587,
                    SenderEmail = branding.SupportEmail ?? adminEmail,
                    SenderName = org.Name,
                    SmtpPassword = string.Empty,
                    EnableSsl = true,
                    IsConfigured = false,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                var paymentConfig = new OrganizationPaymentConfig
                {
                    Id = Guid.NewGuid(),
                    OrganizationId = org.Id,
                    PaymentMode = request.PaymentMode,
                    Provider = "Jodo",
                    IsEnabled = false,
                    IsLiveMode = false,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                var whatsAppConfig = new OrganizationWhatsAppConfig
                {
                    Id = Guid.NewGuid(),
                    OrganizationId = org.Id,
                    Provider = "Simulated",
                    SenderName = org.Name,
                    IsEnabled = true,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                var defaultCategories = new[]
                {
                    new ItemCategory { Id = Guid.NewGuid(), OrganizationId = org.Id, Name = "Textbook", Description = "School Textbooks", DisplayOrder = 1, DefaultGstRateId = rate0.Id, IsActive = true, CreatedAt = DateTime.UtcNow },
                    new ItemCategory { Id = Guid.NewGuid(), OrganizationId = org.Id, Name = "Stationery", Description = "School Stationery", DisplayOrder = 2, DefaultGstRateId = rate12.Id, IsActive = true, CreatedAt = DateTime.UtcNow },
                    new ItemCategory { Id = Guid.NewGuid(), OrganizationId = org.Id, Name = "Journal", Description = "School Journals", DisplayOrder = 3, DefaultGstRateId = rate12.Id, IsActive = true, CreatedAt = DateTime.UtcNow },
                    new ItemCategory { Id = Guid.NewGuid(), OrganizationId = org.Id, Name = "Bag", Description = "School Bags", DisplayOrder = 4, DefaultGstRateId = rate18.Id, IsActive = true, CreatedAt = DateTime.UtcNow },
                    new ItemCategory { Id = Guid.NewGuid(), OrganizationId = org.Id, Name = "Delivery Fee", Description = "Delivery Charges", SystemCode = TenantConstants.DeliveryCategorySystemCode, DisplayOrder = 5, DefaultGstRateId = rate18.Id, IsActive = true, CreatedAt = DateTime.UtcNow }
                };

                var adminUser = existingUser ?? new AdminUser
                {
                    Id = Guid.NewGuid(),
                    Name = request.AdminName.Trim(),
                    Email = adminEmail,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.AdminPassword!.Trim(), 11),
                    Role = AdminRole.SuperAdmin,
                    IsActive = true,
                    IsPlatformSuperAdmin = false,
                    PermissionVersion = 1,
                    CreatedAt = DateTime.UtcNow
                };

                var membership = new UserOrganizationRole
                {
                    Id = Guid.NewGuid(),
                    UserId = adminUser.Id,
                    OrganizationId = org.Id,
                    Role = AdminRole.SuperAdmin,
                    IsPrimaryAdmin = true,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                _db.Organizations.Add(org);
                _db.OrganizationBrandings.Add(branding);
                _db.VendorSettings.Add(vendorSettings);
                _db.EmailConfigurations.Add(emailConfig);
                _db.OrganizationPaymentConfigs.Add(paymentConfig);
                _db.OrganizationWhatsAppConfigs.Add(whatsAppConfig);
                _db.ItemCategories.AddRange(defaultCategories);

                if (existingUser == null)
                {
                    _db.AdminUsers.Add(adminUser);
                }

                _db.UserOrganizationRoles.Add(membership);
                _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
                {
                    OrganizationId = org.Id,
                    ActorUserId = actorUserId,
                    ActorEmail = actorEmail,
                    Action = "TenantCreated",
                    FieldName = "PlanTier",
                    OldValue = null,
                    NewValue = $"{org.Status} / {org.PlanTier} (orders={org.MaxOrdersPerMonth?.ToString() ?? "unlimited"}, staff={org.MaxStaffUsers?.ToString() ?? "unlimited"}, hardStop={org.QuotaHardStopEnabled}, gracePct={org.QuotaGracePercent}%, trialGraceDays={org.TrialGraceDays})",
                    Reason = "Initial onboarding"
                });

                await _db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                _resolver.Invalidate(org.Id, org.Slug, org.CustomDomain);
                _logger.LogInformation("Onboarded new tenant {OrgId} ({Slug}) with primary admin {AdminEmail}", org.Id, org.Slug, adminEmail);

                var detail = new PlatformTenantDetailDto(
                    org.Id,
                    org.Name,
                    org.Slug,
                    org.CustomDomain,
                    org.IsCustomDomainVerified,
                    org.Status,
                    org.PlanTier,
                    org.TrialEndsAt,
                    org.MaxOrdersPerMonth,
                    org.MaxStaffUsers,
                    org.IsActive,
                    new BrandingSettingsDto(
                        branding.StorefrontTitle,
                        branding.LogoUrl,
                        branding.FaviconUrl,
                        branding.PrimaryColor,
                        branding.SecondaryColor,
                        branding.AccentColor,
                        branding.SupportEmail,
                        branding.SupportPhone,
                        branding.FooterText,
                        branding.InvoiceFooterNote),
                    paymentConfig.PaymentMode,
                    paymentConfig.IsEnabled,
                    StaffCount: 1,
                    OrderCount: 0,
                    org.CreatedAt,
                    OrdersThisMonth: 0,
                    IsTrialExpired: false,
                    org.QuotaHardStopEnabled,
                    org.QuotaGracePercent,
                    org.TrialGraceDays
                );

                return new JsonModel<PlatformTenantDetailDto>(detail, "Organization onboarded successfully.", 201);
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogError(ex, "Failed to onboard tenant {Slug}", slug);
                return JsonModel<PlatformTenantDetailDto>.Error("Failed to onboard organization due to an internal error.", 500);
            }
        }
    }

    private static string BuildInvoicePrefix(string slug)
    {
        var chars = slug.Replace("-", string.Empty).ToUpperInvariant();
        if (chars.Length >= 3) return chars[..3];
        return chars.Length > 0 ? chars : "INV";
    }
}
