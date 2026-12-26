using Himgiri.Core.Interfaces;

namespace Himgiri.Core.Entities;

public class ItemCategory : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public string Name { get; set; } = string.Empty;          // "Textbook", "Stationery"
    public string Description { get; set; } = string.Empty;   // Optional — shown in admin panel
    public int DisplayOrder { get; set; } = 0;                 // controls dropdown sort order

    // Stable system identifier for built-in categories (e.g., "DELIVERY")
    // so business logic does not rely on hardcoded seed GUIDs across tenants.
    public string? SystemCode { get; set; }
    
    // Navigation
    public Guid DefaultGstRateId { get; set; }
    public GstRate DefaultGstRate { get; set; } = null!;

    public ICollection<Item> Items { get; set; } = new List<Item>();
}
