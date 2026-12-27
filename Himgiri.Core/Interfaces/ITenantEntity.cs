namespace Himgiri.Core.Interfaces;

/// <summary>
/// Marker interface for entities strictly isolated by OrganizationId.
/// HimgiriDbContext automatically attaches global query filters and SaveChanges
/// cross-tenant write guards for every implementation.
/// </summary>
public interface ITenantEntity
{
    Guid OrganizationId { get; set; }
}
