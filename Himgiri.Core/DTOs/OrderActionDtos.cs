using Himgiri.Core.Enums;

namespace Himgiri.Core.DTOs;

public record OrderStatusDto(OrderStatus ToStatus, string? Note);
public record BulkOrderStatusRequest(List<Guid> OrderIds, OrderStatus ToStatus, string? Note);
public record BulkOrderStatusResultDto(int UpdatedCount, int SkippedCount, List<string> UpdatedInvoices, List<string> SkippedReasons);
public record AddOrderNoteRequest(string Note);
public record ProcessRefundRequest(string Reason);
