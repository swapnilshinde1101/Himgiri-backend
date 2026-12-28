using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces;

namespace Himgiri.Core.Entities;

/// <summary>
/// Global tenant record representing a single school vendor / store on the SaaS platform.
/// </summary>
public class Organization : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? CustomDomain { get; set; }
    public bool IsCustomDomainVerified { get; set; } = false;
    public OrganizationStatus Status { get; set; } = OrganizationStatus.Active;
    public string PlanTier { get; set; } = "Standard";
    public DateTime? TrialEndsAt { get; set; }
    public int? MaxOrdersPerMonth { get; set; }
    public int? MaxStaffUsers { get; set; }

    // Quota soft-limit & trial grace controls (default soft warn avoids blocking seasonal rushes)
    public bool QuotaHardStopEnabled { get; set; } = false;
    public int QuotaGracePercent { get; set; } = 0;
    public int TrialGraceDays { get; set; } = 3;

    // Alert idempotency markers so daily Hangfire jobs never send duplicate emails
    public string? LastOrderQuotaAlertMonth { get; set; }
    public int? LastOrderQuotaAlertLevel { get; set; }
    public string? LastTrialAlertStage { get; set; }

    public OrganizationBranding? Branding { get; set; }
    public OrganizationPaymentConfig? PaymentConfig { get; set; }
    public OrganizationWhatsAppConfig? WhatsAppConfig { get; set; }
    public ICollection<UserOrganizationRole> UserMemberships { get; set; } = new List<UserOrganizationRole>();
}

/// <summary>
/// White-label storefront and invoice/email branding configuration (1:1 per Organization).
/// </summary>
public class OrganizationBranding : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public string StorefrontTitle { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
    public string? FaviconUrl { get; set; }
    public string PrimaryColor { get; set; } = "#0F172A";
    public string SecondaryColor { get; set; } = "#4F46E5";
    public string AccentColor { get; set; } = "#10B981";
    public string? SupportEmail { get; set; }
    public string? SupportPhone { get; set; }
    public string? FooterText { get; set; }
    public string? InvoiceFooterNote { get; set; }
}

/// <summary>
/// Many-to-many membership mapping a global AdminUser identity to an Organization
/// with a tenant-scoped role and optional permission overrides.
/// </summary>
public class UserOrganizationRole : BaseEntity
{
    public Guid UserId { get; set; }
    public AdminUser User { get; set; } = null!;

    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public AdminRole Role { get; set; } = AdminRole.OrderManager;
    public string? CustomPermissions { get; set; }
    public bool IsPrimaryAdmin { get; set; } = false;

    public IReadOnlyList<string> GetEffectivePermissions()
    {
        if (!string.IsNullOrWhiteSpace(CustomPermissions))
        {
            return CustomPermissions
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        return Security.RolePermissionMapping.GetPermissionsForRole(Role);
    }
}

/// <summary>
/// Per-tenant payment gateway settings (1:1 per Organization). Secrets are stored
/// encrypted via ASP.NET Core Data Protection (persisted in Postgres).
/// </summary>
public class OrganizationPaymentConfig : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public PaymentMode PaymentMode { get; set; } = PaymentMode.PlatformManaged;
    public string Provider { get; set; } = "Jodo";
    public string? BaseUrl { get; set; }
    public string? ApiKeyEncrypted { get; set; }
    public string? WebhookSecretEncrypted { get; set; }
    public string? SubMerchantId { get; set; }
    public bool IsEnabled { get; set; } = false;
    public bool IsLiveMode { get; set; } = false;
}

/// <summary>
/// Per-tenant WhatsApp notification provider settings (1:1 per Organization).
/// </summary>
public class OrganizationWhatsAppConfig : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public string Provider { get; set; } = "Simulated";
    public string? ApiUrl { get; set; }
    public string? ApiKeyEncrypted { get; set; }
    public string? PhoneNumberId { get; set; }
    public string? SenderName { get; set; }
    public bool IsEnabled { get; set; } = false;
}

/// <summary>
/// Platform-level audit trail for tenant subscription, status, trial, and quota changes.
/// </summary>
public class TenantSubscriptionAuditLog : BaseEntity
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public Guid? ActorUserId { get; set; }
    public string? ActorEmail { get; set; }
    public string Action { get; set; } = string.Empty;
    public string FieldName { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Reason { get; set; }
}

/// <summary>
/// Singleton global SaaS platform branding and operations settings managed by PlatformSuperAdmin.
/// Intentionally does not implement ITenantEntity.
/// </summary>
public class PlatformSettings : BaseEntity
{
    public string AppName { get; set; } = Constants.TenantConstants.DefaultPlatformAppName;
    public string? Tagline { get; set; }
    public string? LogoUrl { get; set; }
    public string? FaviconUrl { get; set; }
    public string? SupportEmail { get; set; }
    public string? PoweredByText { get; set; }
    public string? AlertEmail { get; set; }
}
