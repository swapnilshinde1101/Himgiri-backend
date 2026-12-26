using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IOrderService
{
    Task<JsonModel<OrderSummaryDto>> CreateOrderAsync(CreateOrderRequest request, CancellationToken ct = default);
    Task<JsonModel<OrderDetailDto>> GetOrderByIdAsync(Guid id, CancellationToken ct = default);
    Task<JsonModel<List<OrderSummaryDto>>> GetPagedOrdersAsync(OrderQueryRequest request, CancellationToken ct = default);
    Task<JsonModel<bool>> UpdateOrderStatusAsync(Guid id, OrderStatusDto request, string changedBy, CancellationToken ct = default);
    Task<JsonModel<bool>> AddOrderNoteAsync(Guid id, AddOrderNoteRequest request, string changedBy, CancellationToken ct = default);
    Task<JsonModel<bool>> FlagStockOutAsync(Guid id, string changedBy, CancellationToken ct = default);
    Task<JsonModel<bool>> ProcessRefundAsync(Guid id, ProcessRefundRequest request, string changedBy, CancellationToken ct = default);
    Task<byte[]> ExportOrdersToCsvAsync(DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default);
    Task<byte[]> ExportOrdersToExcelAsync(DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default);
    Task CancelStalePendingOrdersAsync(CancellationToken ct = default);
    Task<JsonModel<List<CustomerSummaryDto>>> GetCustomersAsync(CancellationToken ct = default);
    Task<JsonModel<List<OrderSummaryDto>>> GetOrdersByCustomerAsync(string mobile, CancellationToken ct = default);
    Task<JsonModel<bool>> ConfirmPaymentAsync(Guid orderId, string transactionId, CancellationToken ct = default);
    Task<JsonModel<List<OrderLookupDto>>> LookupOrdersAsync(string mobile, string pincode, CancellationToken ct);
    Task<bool> VerifyOrderAccessAsync(Guid id, string mobile, string pincode, CancellationToken ct = default);
    Task<Himgiri.Core.Entities.Order?> GetOrderForPaymentAsync(Guid orderId, CancellationToken ct = default);
    Task SaveJodoOrderIdAsync(Guid orderId, string jodoOrderId, CancellationToken ct = default);
    Task<Guid?> ResolveWebhookOwnerOrgIdAsync(string jodoOrderId, CancellationToken ct = default);
    Task<JsonModel<bool>> ConfirmPaymentByInvoiceAsync(string invoiceNumber, string jodoOrderId, decimal paidAmount, CancellationToken ct = default);
    Task<JsonModel<OrderLookupDto>> GetOrderLookupAsync(Guid orderId, CancellationToken ct = default);
    Task<JsonModel<BulkOrderStatusResultDto>> BulkUpdateOrderStatusAsync(BulkOrderStatusRequest request, string changedBy, CancellationToken ct = default);
    string GenerateOrderAccessToken(Guid orderId);
    bool VerifyOrderAccessToken(Guid orderId, string token);
}

// Support DTO records needed for requests:
public record OrderStatusDto(Himgiri.Core.Enums.OrderStatus ToStatus, string? Note);
public record BulkOrderStatusRequest(List<Guid> OrderIds, Himgiri.Core.Enums.OrderStatus ToStatus, string? Note);
public record BulkOrderStatusResultDto(int UpdatedCount, int SkippedCount, List<string> UpdatedInvoices, List<string> SkippedReasons);
public record AddOrderNoteRequest(string Note);
public record ProcessRefundRequest(string Reason);
