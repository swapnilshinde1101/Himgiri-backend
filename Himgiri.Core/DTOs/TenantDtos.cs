using Himgiri.Core.Enums;

namespace Himgiri.Core.DTOs;

public record PublicTenantBrandingDto(
    string StorefrontTitle,
    string? LogoUrl,
    string? FaviconUrl,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string? SupportEmail,
    string? SupportPhone,
    string? FooterText
);

public record PublicTenantResolveDto(
    Guid Id,
    string Name,
    string Slug,
    OrganizationStatus Status,
    PublicTenantBrandingDto Branding
);

public record BrandingSettingsDto(
    string StorefrontTitle,
    string? LogoUrl,
    string? FaviconUrl,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string? SupportEmail,
    string? SupportPhone,
    string? FooterText,
    string? InvoiceFooterNote
);

public record UpdateBrandingSettingsRequest(
    string StorefrontTitle,
    string? LogoUrl,
    string? FaviconUrl,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string? SupportEmail,
    string? SupportPhone,
    string? FooterText,
    string? InvoiceFooterNote
);

public record PaymentSettingsDto(
    PaymentMode PaymentMode,
    string Provider,
    string? BaseUrl,
    string? SubMerchantId,
    bool IsEnabled,
    bool IsLiveMode,
    bool HasApiKey,
    bool HasWebhookSecret,
    string WebhookUrl
);

public record UpdatePaymentSettingsRequest(
    PaymentMode PaymentMode,
    string Provider,
    string? BaseUrl,
    string? ApiKey,
    string? WebhookSecret,
    string? SubMerchantId,
    bool IsEnabled,
    bool IsLiveMode
);

public record WhatsAppSettingsDto(
    string Provider,
    string? ApiUrl,
    string? PhoneNumberId,
    string? SenderName,
    bool IsEnabled,
    bool HasApiKey
);

public record UpdateWhatsAppSettingsRequest(
    string Provider,
    string? ApiUrl,
    string? ApiKey,
    string? PhoneNumberId,
    string? SenderName,
    bool IsEnabled
);

public record PlatformTenantSummaryDto(
    Guid Id,
    string Name,
    string Slug,
    string? CustomDomain,
    bool IsCustomDomainVerified,
    OrganizationStatus Status,
    string PlanTier,
    DateTime? TrialEndsAt,
    int? MaxOrdersPerMonth,
    int? MaxStaffUsers,
    bool IsActive,
    int StaffCount,
    int OrderCount,
    DateTime CreatedAt,
    int OrdersThisMonth = 0,
    bool IsTrialExpired = false,
    bool QuotaHardStopEnabled = false,
    int QuotaGracePercent = 0,
    int TrialGraceDays = 3,
    bool IsInTrialGracePeriod = false,
    bool IsInOrderGracePeriod = false,
    bool IsOrderQuotaExceeded = false
);

public record PlatformTenantDetailDto(
    Guid Id,
    string Name,
    string Slug,
    string? CustomDomain,
    bool IsCustomDomainVerified,
    OrganizationStatus Status,
    string PlanTier,
    DateTime? TrialEndsAt,
    int? MaxOrdersPerMonth,
    int? MaxStaffUsers,
    bool IsActive,
    BrandingSettingsDto? Branding,
    PaymentMode PaymentMode,
    bool PaymentEnabled,
    int StaffCount,
    int OrderCount,
    DateTime CreatedAt,
    int OrdersThisMonth = 0,
    bool IsTrialExpired = false,
    bool QuotaHardStopEnabled = false,
    int QuotaGracePercent = 0,
    int TrialGraceDays = 3,
    bool IsInTrialGracePeriod = false,
    bool IsInOrderGracePeriod = false,
    bool IsOrderQuotaExceeded = false
);

public record TenantUsageDto(
    string PlanTier,
    OrganizationStatus Status,
    DateTime? TrialEndsAt,
    bool IsTrialExpired,
    int? TrialDaysRemaining,
    int OrdersThisMonth,
    int? MaxOrdersPerMonth,
    int ActiveStaffCount,
    int? MaxStaffUsers,
    bool QuotaHardStopEnabled = false,
    int QuotaGracePercent = 0,
    int TrialGraceDays = 3,
    DateTime? TrialGraceEndsAt = null,
    bool IsInTrialGracePeriod = false,
    bool IsTrialHardBlocked = false,
    int? EffectiveOrderLimit = null,
    bool IsInOrderGracePeriod = false,
    bool IsOrderQuotaExceeded = false,
    bool IsOrderHardBlocked = false
);

public record TenantSubscriptionAuditLogDto(
    Guid Id,
    Guid OrganizationId,
    Guid? ActorUserId,
    string? ActorEmail,
    string Action,
    string FieldName,
    string? OldValue,
    string? NewValue,
    string? Reason,
    DateTime CreatedAt
);

public record PlatformTrialAlertDto(
    Guid Id,
    string Name,
    string Slug,
    string PlanTier,
    DateTime TrialEndsAt,
    int DaysRemaining,
    bool IsExpired
);

public record PlatformQuotaAlertDto(
    Guid Id,
    string Name,
    string Slug,
    string PlanTier,
    int OrdersThisMonth,
    int? MaxOrdersPerMonth,
    int? OrderUsagePercent,
    int ActiveStaffCount,
    int? MaxStaffUsers,
    int? StaffUsagePercent
);

public record PlatformTopTenantDto(
    Guid Id,
    string Name,
    string Slug,
    OrganizationStatus Status,
    string PlanTier,
    int OrdersThisMonth,
    decimal GmvThisMonth,
    int ActiveStaffCount
);

public record PlatformRecentTenantDto(
    Guid Id,
    string Name,
    string Slug,
    OrganizationStatus Status,
    string PlanTier,
    DateTime CreatedAt
);

public record PlatformDashboardDto(
    int TotalOrganizations,
    int ActiveOrganizations,
    int TrialOrganizations,
    int SuspendedOrganizations,
    int ExpiredTrialOrganizations,
    int TotalActiveStaff,
    int OrdersThisMonth,
    int OrdersLastMonth,
    decimal GmvThisMonth,
    decimal GmvLastMonth,
    List<PlatformTrialAlertDto> ExpiringTrials,
    List<PlatformQuotaAlertDto> NearQuotaTenants,
    List<PlatformTopTenantDto> TopTenantsThisMonth,
    List<PlatformRecentTenantDto> RecentOrganizations
);

public record CreateTenantRequest(
    string Name,
    string Slug,
    string AdminName,
    string AdminEmail,
    string? AdminPassword,
    string? InvoicePrefix = null,
    string? PlanTier = "Standard",
    string? CustomDomain = null,
    string? SupportEmail = null,
    string? SupportPhone = null,
    string? PrimaryColor = "#0F172A",
    string? SecondaryColor = "#4F46E5",
    string? AccentColor = "#10B981",
    Guid? StateId = null,
    PaymentMode PaymentMode = PaymentMode.PlatformManaged,
    int? MaxOrdersPerMonth = null,
    int? MaxStaffUsers = null,
    bool ReuseExistingAdminUser = false,
    DateTime? TrialEndsAt = null,
    bool QuotaHardStopEnabled = false,
    int QuotaGracePercent = 0,
    int TrialGraceDays = 3
);

public record UpdateTenantRequest(
    string Name,
    string? CustomDomain,
    string PlanTier,
    DateTime? TrialEndsAt,
    int? MaxOrdersPerMonth,
    int? MaxStaffUsers,
    bool? QuotaHardStopEnabled = null,
    int? QuotaGracePercent = null,
    int? TrialGraceDays = null,
    string? Reason = null
);

public record UpdateTenantStatusRequest(
    OrganizationStatus Status,
    bool IsActive = true,
    string? Reason = null
);

public record VerifyTenantDomainRequest(
    bool IsVerified,
    string? Reason = null
);

public record PublicPlatformBrandingDto(
    string AppName,
    string? Tagline,
    string? LogoUrl,
    string? FaviconUrl,
    string? SupportEmail,
    string? PoweredByText
);

public record PlatformSettingsDto(
    string AppName,
    string? Tagline,
    string? LogoUrl,
    string? FaviconUrl,
    string? SupportEmail,
    string? PoweredByText,
    string? AlertEmail,
    DateTime? UpdatedAt
);

public record UpdatePlatformSettingsRequest(
    string AppName,
    string? Tagline = null,
    string? LogoUrl = null,
    string? FaviconUrl = null,
    string? SupportEmail = null,
    string? PoweredByText = null,
    string? AlertEmail = null
);
