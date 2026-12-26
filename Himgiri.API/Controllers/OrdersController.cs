using Himgiri.API.Attributes;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Core.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;

namespace Himgiri.API.Controllers;

[Authorize]
public class OrdersController : BaseController
{
    private readonly IOrderService _orderService;
    private readonly IConfiguration _config;

    public OrdersController(IOrderService orderService, IConfiguration config)
    {
        _orderService = orderService;
        _config = config;
    }

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("OrderCreationPolicy")]
    public async Task<IActionResult> CreateOrder([FromBody] CreateOrderRequest request, CancellationToken ct)
    {
        var result = await _orderService.CreateOrderAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersView)]
    public async Task<IActionResult> GetOrder(Guid id, CancellationToken ct)
    {
        var result = await _orderService.GetOrderByIdAsync(id, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersView)]
    public async Task<IActionResult> GetOrders([FromQuery] OrderQueryRequest request, CancellationToken ct)
    {
        var result = await _orderService.GetPagedOrdersAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPatch("{id:guid}/status")]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersFulfill)]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] OrderStatusDto request, CancellationToken ct)
    {
        var adminName = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? 
                         User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? 
                         User.Identity?.Name ?? "Admin";

        var result = await _orderService.UpdateOrderStatusAsync(id, request, adminName, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPatch("bulk-status")]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersFulfill)]
    public async Task<IActionResult> BulkUpdateStatus([FromBody] BulkOrderStatusRequest request, CancellationToken ct)
    {
        var adminName = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? 
                         User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? 
                         User.Identity?.Name ?? "Admin";

        var result = await _orderService.BulkUpdateOrderStatusAsync(request, adminName, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:guid}/notes")]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersNotes)]
    public async Task<IActionResult> AddNote(Guid id, [FromBody] AddOrderNoteRequest request, CancellationToken ct)
    {
        var adminName = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? 
                         User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? 
                         User.Identity?.Name ?? "Admin";

        var result = await _orderService.AddOrderNoteAsync(id, request, adminName, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPatch("{id:guid}/stockout")]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersFulfill)]
    public async Task<IActionResult> FlagStockOut(Guid id, CancellationToken ct)
    {
        var adminName = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? 
                         User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? 
                         User.Identity?.Name ?? "Admin";

        var result = await _orderService.FlagStockOutAsync(id, adminName, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPatch("{id:guid}/refund")]
    [Authorize(Policy = "AnyAdmin")]
    [RequirePermission(Permissions.OrdersRefund)]
    public async Task<IActionResult> ProcessRefund(Guid id, [FromBody] ProcessRefundRequest request, CancellationToken ct)
    {
        var adminName = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? 
                         User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? 
                         User.Identity?.Name ?? "Admin";

        var result = await _orderService.ProcessRefundAsync(id, request, adminName, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("export/csv")]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersExport)]
    public async Task<IActionResult> ExportCsv([FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate, CancellationToken ct)
    {
        var csvBytes = await _orderService.ExportOrdersToCsvAsync(startDate, endDate, ct);
        var filename = $"Orders_Export_{System.DateTime.UtcNow:yyyyMMdd_HHmmss}.csv";
        return File(csvBytes, "text/csv", filename);
    }

    [HttpGet("export/excel")]
    [Authorize(Policy = "OrderOrAdmin")]
    [RequirePermission(Permissions.OrdersExport)]
    public async Task<IActionResult> ExportExcel([FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate, CancellationToken ct)
    {
        var xlsxBytes = await _orderService.ExportOrdersToExcelAsync(startDate, endDate, ct);
        var filename = $"Orders_Export_{System.DateTime.UtcNow:yyyyMMdd_HHmmss}.xlsx";
        return File(xlsxBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", filename);
    }

    [HttpGet("{id:guid}/invoice")]
    [AllowAnonymous]
    [EnableRateLimiting("LookupPolicy")]
    public async Task<IActionResult> DownloadInvoice(
        Guid id, 
        [FromQuery] string? token,
        [FromQuery] string? mobile, 
        [FromQuery] string? pincode, 
        [FromServices] IInvoiceService invoiceService, 
        CancellationToken ct)
    {
        // Verify access: Admin or Owner (via token OR mobile & pincode validation)
        bool isAuthorized = User.Identity?.IsAuthenticated == true;
        
        if (!isAuthorized)
        {
            bool hasValidToken = !string.IsNullOrWhiteSpace(token) && _orderService.VerifyOrderAccessToken(id, token);
            bool hasValidCredentials = !string.IsNullOrWhiteSpace(mobile) && 
                                       !string.IsNullOrWhiteSpace(pincode) && 
                                       await _orderService.VerifyOrderAccessAsync(id, mobile, pincode, ct);

            if (!hasValidToken && !hasValidCredentials)
            {
                return Unauthorized(JsonModel<object>.Error("Unauthorized: A valid access token or matching mobile and pincode are required for anonymous downloads."));
            }
        }

        var result = await invoiceService.GenerateInvoiceAsync(id, ct);
        if (result.StatusCode != 200 || result.Data == null)
        {
            return StatusCode(result.StatusCode, result);
        }
        return File(result.Data.PdfContent, result.Data.ContentType, $"Invoice_{result.Data.InvoiceNumber}.pdf");
    }

    [HttpGet("{id:guid}/delivery-challan")]
    [AllowAnonymous]
    [EnableRateLimiting("LookupPolicy")]
    public async Task<IActionResult> DownloadDeliveryChallan(
        Guid id, 
        [FromQuery] string? token,
        [FromQuery] string? mobile, 
        [FromQuery] string? pincode, 
        [FromServices] IInvoiceService invoiceService, 
        CancellationToken ct)
    {
        // Verify access: Admin or Owner (via token OR mobile & pincode validation)
        bool isAuthorized = User.Identity?.IsAuthenticated == true;
        
        if (!isAuthorized)
        {
            bool hasValidToken = !string.IsNullOrWhiteSpace(token) && _orderService.VerifyOrderAccessToken(id, token);
            bool hasValidCredentials = !string.IsNullOrWhiteSpace(mobile) && 
                                       !string.IsNullOrWhiteSpace(pincode) && 
                                       await _orderService.VerifyOrderAccessAsync(id, mobile, pincode, ct);

            if (!hasValidToken && !hasValidCredentials)
            {
                return Unauthorized(JsonModel<object>.Error("Unauthorized: A valid access token or matching mobile and pincode are required for anonymous downloads."));
            }
        }

        var result = await invoiceService.GenerateDeliveryChallanAsync(id, enforceDispatchedStatus: !isAuthorized, ct: ct);
        if (result.StatusCode != 200 || result.Data == null)
        {
            return StatusCode(result.StatusCode, result);
        }
        return File(result.Data.PdfContent, result.Data.ContentType, $"Challan_{result.Data.ChallanNumber}.pdf");
    }

    [HttpPost("{id:guid}/notify")]
    [Authorize(Policy = "OrderOrAdmin")]
    public async Task<IActionResult> SendOrderNotification(
        Guid id,
        [FromQuery] string? type,
        [FromServices] IOrderNotificationService notificationService,
        [FromServices] ITenantContext tenantContext,
        CancellationToken ct)
    {
        if (tenantContext.OrganizationId == Guid.Empty)
        {
            return BadRequest(JsonModel<bool>.Error("Active organization context is required."));
        }

        if (type?.ToLowerInvariant() == "dispatch")
        {
            var res = await notificationService.SendOrderDispatchedAsync(id, tenantContext.OrganizationId, ct);
            return StatusCode(res.StatusCode, res);
        }
        else
        {
            var res = await notificationService.SendOrderConfirmationAsync(id, tenantContext.OrganizationId, ct);
            return StatusCode(res.StatusCode, res);
        }
    }

    [HttpGet("customers")]
    [Authorize(Policy = "OrderOrAdmin")]
    public async Task<IActionResult> GetCustomers(CancellationToken ct)
    {
        var result = await _orderService.GetCustomersAsync(ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("customers/{mobile}")]
    [Authorize(Policy = "OrderOrAdmin")]
    public async Task<IActionResult> GetCustomerOrders(string mobile, CancellationToken ct)
    {
        var result = await _orderService.GetOrdersByCustomerAsync(mobile, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:guid}/lookup")]
    [AllowAnonymous]
    [EnableRateLimiting("LookupPolicy")]
    public async Task<IActionResult> GetOrderLookup(
        Guid id, 
        [FromQuery] string? token, 
        [FromQuery] string? mobile, 
        [FromQuery] string? pincode, 
        CancellationToken ct)
    {
        bool isAuthorized = User.Identity?.IsAuthenticated == true;

        if (!isAuthorized)
        {
            bool hasValidToken = !string.IsNullOrWhiteSpace(token) && _orderService.VerifyOrderAccessToken(id, token);
            bool hasValidCredentials = !string.IsNullOrWhiteSpace(mobile) && 
                                       !string.IsNullOrWhiteSpace(pincode) && 
                                       await _orderService.VerifyOrderAccessAsync(id, mobile, pincode, ct);

            if (!hasValidToken && !hasValidCredentials)
            {
                return Unauthorized(JsonModel<object>.Error("Unauthorized: A valid access token or matching mobile and pincode are required to view order details.", 401));
            }
        }

        var result = await _orderService.GetOrderLookupAsync(id, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("lookup")]
    [AllowAnonymous]
    [EnableRateLimiting("LookupPolicy")]
    public async Task<IActionResult> LookupOrders([FromQuery] string mobile, [FromQuery] string pincode, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(mobile) || string.IsNullOrEmpty(pincode))
        {
            return BadRequest(JsonModel<object>.Error("Mobile number and pincode are required."));
        }
        var result = await _orderService.LookupOrdersAsync(mobile, pincode, ct);
        return StatusCode(result.StatusCode, result);
    }
}
