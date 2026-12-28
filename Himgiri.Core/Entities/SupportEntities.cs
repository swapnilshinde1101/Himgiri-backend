using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces;

namespace Himgiri.Core.Entities;

public class AdminUser : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public AdminRole Role { get; set; } = AdminRole.OrderManager;
    public DateTime? LastLoginAt { get; set; }

    // Brute Force Protection
    public int AccessFailedCount { get; set; } = 0;
    public DateTime? LockoutEnd { get; set; }

    // Platform-level super admin flag (distinct from tenant-level SuperAdmin role)
    public bool IsPlatformSuperAdmin { get; set; } = false;

    // Monotonically incremented whenever role/permissions/memberships change so cached
    // permission lookups and stale JWTs are invalidated cleanly.
    public int PermissionVersion { get; set; } = 1;

    // Multi-tenant organization memberships
    public ICollection<UserOrganizationRole> OrganizationMemberships { get; set; } = new List<UserOrganizationRole>();

    // Custom Permission Overrides (comma-separated codes; null uses Role defaults)
    public string? CustomPermissions { get; set; }

    public IReadOnlyList<string> GetEffectivePermissions()
    {
        if (!string.IsNullOrWhiteSpace(CustomPermissions))
        {
            return CustomPermissions
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        return Himgiri.Core.Security.RolePermissionMapping.GetPermissionsForRole(Role);
    }
}

public class RefreshToken : BaseEntity
{
    public Guid UserId { get; set; }
    public AdminUser User { get; set; } = null!;

    // Optional tenant active when this refresh token was minted (validated against
    // UserOrganizationRoles on every refresh).
    public Guid? ActiveOrganizationId { get; set; }
    public Organization? ActiveOrganization { get; set; }

    // Preserved across refresh rotations so impersonated_by claim never drops after 15 minutes.
    public Guid? ImpersonatedByUserId { get; set; }

    // SHA-256 hash of the raw token — the raw value is only ever seen by the client,
    // never persisted, same principle as a password hash.
    public string TokenHash { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    // Set when this token is rotated out in favor of a newer one — lets a reused
    // (already-revoked) token be traced back through the rotation chain.
    public Guid? ReplacedByTokenId { get; set; }

    // Named distinctly from BaseEntity.IsActive (a soft-delete flag) to avoid shadowing it.
    public bool IsUsable => RevokedAt == null && ExpiresAt > DateTime.UtcNow;
}

public class StockLog : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Guid ItemId { get; set; }
    public Item Item { get; set; } = null!;
    public int OldQty { get; set; }
    public int NewQty { get; set; }
    public string ChangedBy { get; set; } = string.Empty; // Admin name
    public string Reason { get; set; } = string.Empty;    // "Manual update" / "Order placed" / "Purchase received"
    public string Note { get; set; } = string.Empty;
}

public class Supplier : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ContactNumber { get; set; } = string.Empty;
    public string GstNumber { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;

    public ICollection<PurchaseOrder> PurchaseOrders { get; set; } = new List<PurchaseOrder>();
}

public class PurchaseOrder : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Guid SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public string SupplierInvoiceNo { get; set; } = string.Empty;
    public DateTime PurchaseDate { get; set; }
    public decimal TotalCost { get; set; }
    public string Notes { get; set; } = string.Empty;
    public bool IsCancelled { get; set; } = false;

    public ICollection<PurchaseOrderItem> Items { get; set; } = new List<PurchaseOrderItem>();
}

public class PurchaseOrderItem : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public PurchaseOrder PurchaseOrder { get; set; } = null!;
    public Guid ItemId { get; set; }
    public Item Item { get; set; } = null!;
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; } // Quantity * UnitCost
}

public class VendorSettings : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public string CompanyName { get; set; } = "Himgiri Goods Pvt. Ltd";
    public string Gstin { get; set; } = string.Empty;       // Pending from client
    public string Address { get; set; } = string.Empty;
    public string ContactEmail { get; set; } = string.Empty;
    public string ContactPhone { get; set; } = string.Empty;
    public string InvoicePrefix { get; set; } = "HG";
    public int LastInvoiceNumber { get; set; } = 0;
    public int DefaultLowStockThreshold { get; set; } = 10;

    // Navigation
    public Guid? StateId { get; set; }
    public State? State { get; set; }
}

public class OrderStatusHistory : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Guid OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public OrderStatus FromStatus { get; set; }
    public OrderStatus ToStatus { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public string? Note { get; set; }
}

public class EmailConfiguration : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public string SmtpHost { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = 587;
    // Null/empty means "authenticate as SenderEmail" (the common case, e.g. Gmail).
    // Some providers (SendGrid, Amazon SES) require a distinct SMTP auth username.
    public string? SmtpUsername { get; set; }
    public string SenderEmail { get; set; } = "noreply@himgirigoods.com";
    public string SenderName { get; set; } = "Himgiri Goods & Uniforms";
    public string SmtpPassword { get; set; } = string.Empty;
    public bool EnableSsl { get; set; } = true;
    public bool IsConfigured { get; set; } = false;
}
