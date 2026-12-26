using Himgiri.Core.Interfaces;

namespace Himgiri.Core.Entities;

public class ItemGrade : ITenantEntity
{
    public Guid OrganizationId { get; set; }

    public Guid ItemId { get; set; }
    public Item Item { get; set; } = null!;
    
    public Guid GradeId { get; set; }
    public Grade Grade { get; set; } = null!;
}
