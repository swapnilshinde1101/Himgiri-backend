namespace Himgiri.Core.Interfaces.Services;

/// <summary>
/// Holds the resolved tenant for the current request or background job scope.
/// When IsResolved is false and IsPlatformBypass is false, OrganizationId is
/// Guid.Empty so tenant query filters fail closed (return zero rows).
/// </summary>
public interface ITenantContext
{
    Guid OrganizationId { get; }
    string? OrganizationSlug { get; }
    bool IsResolved { get; }
    bool IsPlatformBypass { get; }

    IDisposable BeginScope(Guid organizationId, string? organizationSlug = null);
    IDisposable BeginPlatformScope();
}
