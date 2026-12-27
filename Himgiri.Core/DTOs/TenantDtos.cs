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
    bool IsTrialExpired = false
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
    bool IsTrialExpired = false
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
    int? MaxStaffUsers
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
    bool ReuseExistingAdminUser = false
);

public record UpdateTenantRequest(
    string Name,
    string? CustomDomain,
    string PlanTier,
    DateTime? TrialEndsAt,
    int? MaxOrdersPerMonth,
    int? MaxStaffUsers
);

public record UpdateTenantStatusRequest(
    OrganizationStatus Status,
    bool IsActive = true
);

public record VerifyTenantDomainRequest(
    bool IsVerified
);
