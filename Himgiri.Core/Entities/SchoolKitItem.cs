using System;
using Himgiri.Core.Interfaces;

namespace Himgiri.Core.Entities;

public class SchoolKitItem : ITenantEntity
{
    public Guid OrganizationId { get; set; }

    public Guid SchoolKitId { get; set; }
    public SchoolKit SchoolKit { get; set; } = null!;

    public Guid ItemId { get; set; }
    public Item Item { get; set; } = null!;

    // Defines how many of this item are included in the bundle kit
    public int Quantity { get; set; }
}
