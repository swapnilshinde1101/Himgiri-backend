using Himgiri.Core.Enums;

namespace Himgiri.Core.DTOs;

// ── Auth ──
public record LoginRequest(string Email, string Password);

public record OrganizationSummaryDto(
    Guid Id,
    string Name,
    string Slug,
    AdminRole Role,
    bool IsPrimaryAdmin,
    OrganizationStatus Status
);

public record SwitchOrganizationRequest(Guid OrganizationId);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public record LoginResponse(
    string Token,
    string RefreshToken,
    string Name,
    string Email,
    AdminRole Role,
    DateTime ExpiresAt,
    System.Collections.Generic.IReadOnlyList<string>? Permissions = null,
    Guid? ActiveOrganizationId = null,
    string? ActiveOrganizationSlug = null,
    string? ActiveOrganizationName = null,
    bool IsPlatformSuperAdmin = false,
    System.Collections.Generic.IReadOnlyList<OrganizationSummaryDto>? Organizations = null,
    bool IsImpersonated = false
);

public record RefreshTokenRequest(string? RefreshToken = null);

public record RefreshTokenResponse(
    string Token,
    string RefreshToken,
    DateTime ExpiresAt,
    Guid? ActiveOrganizationId = null
);

// ── Items ──
public record ItemDto(
    Guid Id,
    string Name,
    string? Description,
    string? ImageUrl,
    decimal Price,
    decimal? PurchasePrice,
    decimal Mrp,
    StorageStatus StorageStatus,
    int StockQty,
    int TargetQty,
    string Unit,
    bool IsStockInitialized,
    string CategoryName,
    Guid CategoryId,
    System.Collections.Generic.List<Guid> GradeIds,
    string GradeNames,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? CompletedAt,
    Guid? GstRateId = null,
    int? LowStockThreshold = null
);

public record CreateItemRequest(
    string Name,
    string? Description,
    string? ImageUrl,
    decimal Price,
    decimal? PurchasePrice,
    decimal Mrp,
    StorageStatus StorageStatus,
    int StockQty,
    int TargetQty,
    string Unit,
    bool IsStockInitialized,
    Guid CategoryId,
    System.Collections.Generic.List<Guid> GradeIds,
    bool IsActive,
    Guid? GstRateId,
    int? LowStockThreshold
);

public record CatalogItemDto(
    Guid Id,
    string Name,
    string? Description,
    string? ImageUrl,
    decimal Price,
    decimal Mrp,
    StorageStatus StorageStatus,
    int StockQty,
    int TargetQty,
    string Unit,
    bool IsStockInitialized,
    string CategoryName,
    Guid CategoryId,
    System.Collections.Generic.List<Guid> GradeIds,
    string GradeNames,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? CompletedAt,
    int? LowStockThreshold
);

public record PriceAuditLogDto(
    Guid Id,
    Guid ItemId,
    string ItemName,
    decimal OldPrice,
    decimal NewPrice,
    decimal OldMrp,
    decimal NewMrp,
    string ChangedBy,
    string Reason,
    DateTime CreatedAt
);

public record CompletedStatsDto(
    int TotalCompletedCount,
    decimal TotalPurchaseValue,
    decimal TotalRetailValue,
    string MostCompletedCategory
);

public record DashboardStatsDto(
    int TotalItems,
    int LowStockCount,
    int OutOfStockCount,
    int TotalOrders,
    decimal RevenueToday,
    int PendingOrders
);

public record UpdateStockRequest(int AdjustmentQty, string Reason, int? LastSeenStockQty = null);

public record StockLogDto(
    Guid Id,
    Guid ItemId,
    string ItemName,
    int OldQty,
    int NewQty,
    string ChangedBy,
    string Reason,
    string Note,
    DateTime CreatedAt
);

// ── Support Entities DTOs ──
public record GstRateDto(
    Guid Id,
    string Name,
    string HsnCode,
    string? Description,
    decimal Rate,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal Cess,
    DateTime EffectiveFrom,
    DateTime? EffectiveTo,
    bool IsActive
);

public record GradeDto(
    Guid Id, 
    string Name, 
    string ShortName, 
    string Description,
    bool IsActive,
    int DisplayOrder
);
public record CategoryDto(
    Guid Id, 
    string Name, 
    string? Description,
    int DisplayOrder,
    string? HsnCode, 
    decimal? GstPercent, 
    decimal? CgstPercent, 
    decimal? SgstPercent,
    bool? IsTaxable,
    bool IsActive,
    Guid? DefaultGstRateId = null
);

// ── Orders ──
public record CreateOrderRequest(
    string CustomerName,
    string Email,
    string Mobile,
    string AddressLine1,
    string AddressLine2,
    string City,
    string Pincode,
    Guid CustomerStateId,
    string? CustomerGstin,
    Guid? GradeId,
    List<OrderItemRequest> Items,
    bool IsHomeDelivery
);

public record OrderItemRequest(Guid ItemId, int Quantity, bool IsKitItem);

public record OrderSummaryDto(
    Guid Id,
    string InvoiceNumber,
    string CustomerName,
    string Mobile,
    string Email,
    string? GradeName,
    bool IsHomeDelivery,
    decimal GrandTotal,
    OrderStatus Status,
    PaymentStatus PaymentStatus,
    DateTime CreatedAt
);

public record OrderDetailDto(
    Guid Id,
    string InvoiceNumber,
    string CustomerName,
    string Email,
    string Mobile,
    string AddressLine1,
    string AddressLine2,
    string City,
    string Pincode,
    string GradeName,
    decimal SubTotal,
    decimal TotalGst,
    decimal DeliveryFee,
    decimal DeliveryGst,
    decimal GrandTotal,
    OrderStatus Status,
    PaymentStatus PaymentStatus,
    string? JodoPaymentId,
    string? AdminNotes,
    DateTime CreatedAt,
    List<OrderItemDto> Items,
    List<OrderStatusHistoryDto> StatusHistories,
    string? CustomerGstin = null,
    string? SellerGstin = null,
    string? SupplyType = null,
    string? PlaceOfSupply = null,
    string? PlaceOfSupplyCode = null
);

public record OrderStatusHistoryDto(
    string? FromStatus,
    string ToStatus,
    string ChangedBy,
    string? Note,
    DateTime CreatedAt
);

public record OrderItemDto(
    string ItemName,
    string HsnCode,
    int Quantity,
    decimal UnitPrice,
    decimal GstPercent,
    decimal GstAmount,
    decimal Cgst,
    decimal Sgst,
    decimal LineTotal,
    bool IsKitItem
);

public record BulkInwardRequest(
    System.Collections.Generic.List<BulkInwardItemDto> Items,
    string Reason
);

public record BulkInwardItemDto(
    System.Guid ItemId,
    int QuantityToAdd
);

public record BulkStatusRequest(
    System.Collections.Generic.List<System.Guid> ItemIds,
    bool IsActive
);

public record BulkCategoryRequest(
    System.Collections.Generic.List<System.Guid> ItemIds,
    System.Guid CategoryId
);

public record CustomerSummaryDto(
    string CustomerName,
    string Mobile,
    string Email,
    string GradeName,
    int TotalOrders,
    decimal TotalSpent,
    System.DateTime LastOrderDate
);

// ── School Kits DTOs ──
public record SchoolKitDto(
    System.Guid Id,
    string Name,
    string? Description,
    System.Guid GradeId,
    string GradeName,
    bool IsActive,
    System.Collections.Generic.List<SchoolKitItemDto> Items,
    System.DateTime CreatedAt
);

public record SchoolKitItemDto(
    System.Guid ItemId,
    string ItemName,
    decimal Price,
    decimal Mrp,
    int Quantity,
    string CategoryName,
    string Unit,
    string? ImageUrl,
    StorageStatus StorageStatus
);

public record CreateSchoolKitRequest(
    string Name,
    string? Description,
    System.Guid GradeId,
    bool IsActive,
    System.Collections.Generic.List<CreateSchoolKitItemRequest> Items
);

public record CreateSchoolKitItemRequest(
    System.Guid ItemId,
    int Quantity
);

public record StateDto(
    Guid Id,
    string StateCode,
    string StateName,
    string GstStateCode,
    bool IsUnionTerritory,
    bool IsActive
);

public record VendorSettingsDto(
    Guid Id,
    string CompanyName,
    string Gstin,
    string Address,
    string ContactEmail,
    string ContactPhone,
    string InvoicePrefix,
    int LastInvoiceNumber,
    Guid? StateId,
    string? StateName,
    int DefaultLowStockThreshold
);

public record UpdateVendorSettingsRequest(
    string CompanyName,
    string Gstin,
    string Address,
    string ContactEmail,
    string ContactPhone,
    string InvoicePrefix,
    Guid? StateId,
    int DefaultLowStockThreshold
);

// Jodo webhook payload DTOs
public record JodoWebhookPayload(
    [property: System.Text.Json.Serialization.JsonPropertyName("event_id")] string EventId,
    [property: System.Text.Json.Serialization.JsonPropertyName("event")] string Event,
    [property: System.Text.Json.Serialization.JsonPropertyName("version")] string Version,
    [property: System.Text.Json.Serialization.JsonPropertyName("timestamp")] long Timestamp,
    [property: System.Text.Json.Serialization.JsonPropertyName("payload")] JodoPayloadData Payload
);

public record JodoPayloadData(
    [property: System.Text.Json.Serialization.JsonPropertyName("order_id")] string OrderId,
    [property: System.Text.Json.Serialization.JsonPropertyName("order")] JodoOrderData Order
);

public record JodoOrderData(
    [property: System.Text.Json.Serialization.JsonPropertyName("name")] string Name,
    [property: System.Text.Json.Serialization.JsonPropertyName("phone")] string Phone,
    [property: System.Text.Json.Serialization.JsonPropertyName("email")] string Email,
    [property: System.Text.Json.Serialization.JsonPropertyName("identifier")] string? Identifier,
    [property: System.Text.Json.Serialization.JsonPropertyName("paid_at")] string PaidAt,
    [property: System.Text.Json.Serialization.JsonPropertyName("status")] string Status,
    [property: System.Text.Json.Serialization.JsonPropertyName("details")] System.Collections.Generic.List<JodoPaymentDetail> Details,
    [property: System.Text.Json.Serialization.JsonPropertyName("notes")] System.Collections.Generic.List<JodoNote>? Notes
);

public record JodoPaymentDetail(
    [property: System.Text.Json.Serialization.JsonPropertyName("component_type")] string ComponentType,
    [property: System.Text.Json.Serialization.JsonPropertyName("amount")] decimal Amount
);

public record JodoNote(
    [property: System.Text.Json.Serialization.JsonPropertyName("key")] string Key,
    [property: System.Text.Json.Serialization.JsonPropertyName("value")] string Value
);

// Payment initiation request/response
public record InitiatePaymentRequest(Guid OrderId);

public record InitiatePaymentResponse(
    string JodoOrderId,
    string RedirectUrl,
    string? AccessToken = null
);

// Jodo create order response
public record JodoCreateOrderResponse(
    string Status,
    [property: System.Text.Json.Serialization.JsonPropertyName("data")] JodoOrderResponseData Data
);

public record JodoOrderResponseData(
    [property: System.Text.Json.Serialization.JsonPropertyName("order_id")] string OrderId,
    [property: System.Text.Json.Serialization.JsonPropertyName("redirect_url")] string RedirectUrl
);


public record OrderLookupItemDto(
    Guid ItemId,
    string ItemName,
    int Quantity,
    decimal LineTotal,
    bool IsKitItem
);

// Email Configuration DTOs
public record EmailSettingsDto(
    Guid Id,
    string SmtpHost,
    int SmtpPort,
    string? SmtpUsername,
    string SenderEmail,
    string SenderName,
    bool EnableSsl,
    bool IsConfigured,
    bool HasPassword
);

public record UpdateEmailSettingsRequest(
    string SmtpHost,
    int SmtpPort,
    string SenderEmail,
    string SenderName,
    string? SmtpPassword,
    bool EnableSsl,
    bool IsConfigured,
    string? SmtpUsername = null
);

public record TestEmailRequest(
    string ToEmail,
    string? SmtpHost = null,
    int? SmtpPort = null,
    string? SenderEmail = null,
    string? SenderName = null,
    string? SmtpPassword = null,
    bool? EnableSsl = null,
    string? SmtpUsername = null
);
