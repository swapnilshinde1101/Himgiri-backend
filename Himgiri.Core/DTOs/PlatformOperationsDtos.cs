using Himgiri.Core.Enums;

namespace Himgiri.Core.DTOs;

public record PagedPlatformResult<T>(
    List<T> Items,
    int TotalCount,
    int Page,
    int PageSize
);

public record PlatformTenantIntegrationHealthDto(
    bool BrandingConfigured,
    bool PaymentEnabled,
    PaymentMode PaymentMode,
    bool EmailConfigured,
    bool WhatsAppEnabled,
    string? CustomDomain,
    bool IsCustomDomainVerified
);

public record PlatformTenantStaffDto(
    Guid UserId,
    string Name,
    string Email,
    AdminRole Role,
    bool IsPrimaryAdmin,
    bool IsMembershipActive,
    bool IsUserActive,
    bool IsPlatformSuperAdmin,
    bool IsLockedOut,
    DateTime? LockoutEnd,
    DateTime? LastLoginAt,
    int MembershipCount
);

public record PlatformResetPasswordRequest(
    string NewPassword,
    string? Reason = null
);

public record PlatformApiErrorLogDto(
    Guid Id,
    Guid? OrganizationId,
    string? OrganizationName,
    string RequestType,
    string Url,
    string? QueryParams,
    string? Payload,
    string? Response,
    int ResponseCode,
    string? UserEmail,
    string? ExceptionMessage,
    string? StackTrace,
    string? IpAddress,
    DateTime CreatedAt
);

public record PlatformAuditLogItemDto(
    Guid Id,
    Guid OrganizationId,
    string? OrganizationName,
    string? OrganizationSlug,
    Guid? ActorUserId,
    string? ActorEmail,
    string Action,
    string FieldName,
    string? OldValue,
    string? NewValue,
    string? Reason,
    DateTime CreatedAt
);

public record PlatformOperatorDto(
    Guid Id,
    string Name,
    string Email,
    bool IsActive,
    bool IsLockedOut,
    DateTime? LockoutEnd,
    DateTime? LastLoginAt,
    int OrganizationCount,
    DateTime CreatedAt
);

public record CreatePlatformOperatorRequest(
    string Name,
    string Email,
    string Password
);

public record UpdatePlatformOperatorStatusRequest(
    bool IsActive,
    string? Reason = null
);
