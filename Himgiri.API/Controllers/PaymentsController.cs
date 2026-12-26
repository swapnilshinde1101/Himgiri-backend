using Himgiri.Core.DTOs;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Himgiri.API.Controllers;

[ApiController]
[Route("api/payments")]
public class PaymentsController : BaseController
{
    private readonly IOrderService _orderService;
    private readonly IPaymentGateway _paymentGateway;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolverService _tenantResolver;
    private readonly HimgiriDbContext _db;
    private readonly IConfiguration _config;

    public PaymentsController(
        IOrderService orderService,
        IPaymentGateway paymentGateway,
        ITenantContext tenantContext,
        ITenantResolverService tenantResolver,
        HimgiriDbContext db,
        IConfiguration config)
    {
        _orderService = orderService;
        _paymentGateway = paymentGateway;
        _tenantContext = tenantContext;
        _tenantResolver = tenantResolver;
        _db = db;
        _config = config;
    }

    [HttpPost("initiate")]
    [AllowAnonymous]
    [EnableRateLimiting("PaymentInitiatePolicy")]
    public async Task<IActionResult> InitiatePayment(
        [FromBody] InitiatePaymentRequest request,
        CancellationToken ct)
    {
        var order = await _orderService.GetOrderForPaymentAsync(
            request.OrderId, ct);

        if (order == null)
            return NotFound(JsonModel<object>.Error("Order not found.", 404));

        if (order.PaymentStatus == PaymentStatus.Success)
            return BadRequest(JsonModel<object>.Error("Order is already paid.", 400));

        var token = _orderService.GenerateOrderAccessToken(order.Id);
        var tenant = await _tenantResolver.ResolveByIdAsync(order.OrganizationId, ct);
        var callbackUrl = BuildCallbackUrl(tenant, order.Id, token);

        InitiatePaymentResponse result;
        try
        {
            result = await _paymentGateway.CreatePaymentAsync(order, callbackUrl, ct);
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(503, JsonModel<object>.Error(ex.Message, 503));
        }

        await _orderService.SaveJodoOrderIdAsync(
            order.Id, result.JodoOrderId, ct);

        var responseWithToken = new InitiatePaymentResponse(
            result.JodoOrderId,
            result.RedirectUrl,
            token
        );

        return Ok(JsonModel<InitiatePaymentResponse>.Success(responseWithToken));
    }

    /// <summary>
    /// Preferred tenant-scoped webhook route: verifies the HMAC signature against the
    /// specified organization's resolved payment secret and confirms payment within its scope.
    /// </summary>
    [HttpPost("webhook/{orgSlug}")]
    [AllowAnonymous]
    public async Task<IActionResult> HandleTenantWebhook(string orgSlug, CancellationToken ct)
    {
        var tenant = await _tenantResolver.ResolveBySlugAsync(orgSlug, ct);
        if (tenant == null || !tenant.IsActive)
        {
            return NotFound(JsonModel<bool>.Error("Organization not found.", 404));
        }

        var (rawBody, receivedSignature) = await ReadWebhookRequestAsync();
        using (_tenantContext.BeginScope(tenant.Id, tenant.Slug))
        {
            return await ProcessVerifiedWebhookAsync(tenant.Id, rawBody, receivedSignature, ct);
        }
    }

    /// <summary>
    /// Legacy webhook route: locates the owning organization strictly by JodoOrderId
    /// (controlled cross-tenant lookup), enters that tenant's scope, and verifies the
    /// webhook signature against that tenant's secret before confirming payment.
    /// </summary>
    [HttpPost("webhook")]
    [AllowAnonymous]
    public async Task<IActionResult> HandleWebhook(CancellationToken ct)
    {
        var (rawBody, receivedSignature) = await ReadWebhookRequestAsync();

        var payload = DeserializeWebhookPayload(rawBody);
        if (payload == null)
            return BadRequest(JsonModel<bool>.Error("Invalid payload format.", 400));

        if (string.IsNullOrWhiteSpace(payload.Payload?.OrderId))
            return Unauthorized(JsonModel<bool>.Error("Invalid webhook signature.", 401));

        var ownerOrgId = await _db.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => o.JodoPaymentId == payload.Payload.OrderId && !o.IsDeleted)
            .Select(o => (Guid?)o.OrganizationId)
            .FirstOrDefaultAsync(ct);

        if (!ownerOrgId.HasValue || ownerOrgId.Value == Guid.Empty)
            return Unauthorized(JsonModel<bool>.Error("Invalid webhook signature.", 401));

        var tenant = await _tenantResolver.ResolveByIdAsync(ownerOrgId.Value, ct);
        if (tenant == null || !tenant.IsActive)
            return Unauthorized(JsonModel<bool>.Error("Invalid webhook signature.", 401));

        using (_tenantContext.BeginScope(tenant.Id, tenant.Slug))
        {
            return await ProcessVerifiedWebhookAsync(tenant.Id, rawBody, receivedSignature, ct);
        }
    }

    private async Task<IActionResult> ProcessVerifiedWebhookAsync(
        Guid orgId,
        string rawBody,
        string receivedSignature,
        CancellationToken ct)
    {
        var isValid = await _paymentGateway.VerifyWebhookSignatureAsync(
            rawBody, receivedSignature, orgId, ct);

        if (!isValid)
        {
            return Unauthorized(JsonModel<bool>.Error("Invalid webhook signature.", 401));
        }

        var payload = DeserializeWebhookPayload(rawBody);
        if (payload == null)
            return BadRequest(JsonModel<bool>.Error("Invalid payload format.", 400));

        if (payload.Event != "order.payment.debited")
            return Ok(JsonModel<bool>.Success(true, "Event ignored."));

        var invoiceNumber = payload.Payload?.Order?.Notes
            ?.FirstOrDefault(n => n.Key == "erp_reference_id")?.Value;

        if (string.IsNullOrWhiteSpace(invoiceNumber))
            return BadRequest(JsonModel<bool>.Error("Missing erp_reference_id in notes.", 400));

        var jodoOrderId = payload.Payload!.OrderId;
        var paidAmount = payload.Payload.Order?.Details?.Sum(d => d.Amount) ?? 0m;

        var result = await _orderService.ConfirmPaymentByInvoiceAsync(
            invoiceNumber, jodoOrderId, paidAmount, ct);

        return StatusCode(result.StatusCode, result);
    }

    private async Task<(string RawBody, string Signature)> ReadWebhookRequestAsync()
    {
        Request.EnableBuffering();
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
        var rawBody = await reader.ReadToEndAsync();
        Request.Body.Position = 0;
        var signature = Request.Headers["X-Jodo-Signature"].ToString();
        return (rawBody, signature);
    }

    private static JodoWebhookPayload? DeserializeWebhookPayload(string rawBody)
    {
        try
        {
            return JsonSerializer.Deserialize<JodoWebhookPayload>(
                rawBody,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            return null;
        }
    }

    private string BuildCallbackUrl(ResolvedTenantInfo? tenant, Guid orderId, string token)
    {
        var frontendBase = (_config["App:FrontendUrl"] ?? _config["AllowedOrigins"]?.Split(',').FirstOrDefault()?.Trim() ?? "http://localhost:5173").TrimEnd('/');
        if (tenant == null)
            return $"{frontendBase}/confirmation/{orderId}?token={token}";

        if (!string.IsNullOrWhiteSpace(tenant.CustomDomain) && tenant.IsCustomDomainVerified)
            return $"https://{tenant.CustomDomain.TrimEnd('/')}/confirmation/{orderId}?token={token}";

        var baseDomain = _config["Saas:BaseDomain"]?.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(baseDomain))
            return $"https://{tenant.Slug}.{baseDomain}/confirmation/{orderId}?token={token}";

        return $"{frontendBase}/s/{tenant.Slug}/confirmation/{orderId}?token={token}";
    }
}
