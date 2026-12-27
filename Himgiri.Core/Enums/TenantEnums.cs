namespace Himgiri.Core.Enums;

public enum OrganizationStatus
{
    Trial = 0,
    Active = 1,
    Suspended = 2
}

/// <summary>
/// Controls whether online payments use platform-managed gateway credentials
/// or the tenant's own merchant keys. Keeps checkout decoupled while the
/// commercial/settlement model is finalized.
/// </summary>
public enum PaymentMode
{
    PlatformManaged = 0,
    TenantOwnGateway = 1
}
