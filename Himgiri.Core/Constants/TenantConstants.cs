namespace Himgiri.Core.Constants;

public static class TenantConstants
{
    /// <summary>
    /// Deterministic UUID for the original single-client deployment (Tenant #1: Himgiri Goods).
    /// Existing rows are backfilled to this OrganizationId during migration M3.
    /// </summary>
    public static readonly Guid DefaultOrganizationId = Guid.Parse("00000000-0000-0000-0010-000000000001");
    public const string DefaultOrganizationSlug = "himgiri";

    public static readonly Guid DefaultBrandingId = Guid.Parse("00000000-0000-0000-0011-000000000001");
    public static readonly Guid DefaultPaymentConfigId = Guid.Parse("00000000-0000-0000-0013-000000000001");
    public static readonly Guid DefaultWhatsAppConfigId = Guid.Parse("00000000-0000-0000-0014-000000000001");
    public static readonly Guid DefaultPlatformSettingsId = Guid.Parse("00000000-0000-0000-0015-000000000001");
    public const string DefaultPlatformAppName = "KitFlow";
    public const string DefaultPlatformTagline = "School Kit Distribution Platform";

    /// <summary>
    /// Fixed UTC timestamp for new HasData seed rows so EF Core does not emit
    /// spurious UpdateData diffs on every subsequent migration.
    /// </summary>
    public static readonly DateTime SeedTimestampUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Stable system code for the delivery fee category (replaces hardcoded seed GUID lookups).
    /// </summary>
    public const string DeliveryCategorySystemCode = "DELIVERY";
}
