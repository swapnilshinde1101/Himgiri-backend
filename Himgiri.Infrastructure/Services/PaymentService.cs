using System.Text.Json;
using Himgiri.Core.DTOs;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Microsoft.Extensions.Configuration;

namespace Himgiri.Infrastructure.Services;

public sealed class PaymentService : IPaymentService
{
    private readonly IOrderService _orderService;
    private readonly IPaymentGateway _paymentGateway;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolverService _tenantResolver;
    private readonly IConfiguration _config;

    public PaymentService(
        IOrderService orderService,
        IPaymentGateway paymentGateway,
        ITenantContext tenantContext,
        ITenantResolverService tenantResolver,
        IConfiguration config)
    {
        _orderService = orderService;
        _paymentGateway = paymentGateway;
        _tenantContext = tenantContext;
        _tenantResolver = tenantResolver;
        _config = config;
    }

    public async Task<JsonModel<InitiatePaymentResponse>> InitiatePaymentAsync(InitiatePaymentRequest request, CancellationToken ct = default)
    {
        var order = await _orderService.GetOrderForPaymentAsync(request.OrderId, ct);
        if (order == null)
            return JsonModel<InitiatePaymentResponse>.Error("Order not found.", 404);

        if (order.PaymentStatus == PaymentStatus.Success)
            return JsonModel<InitiatePaymentResponse>.Error("Order is already paid.", 400);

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
            return JsonModel<InitiatePaymentResponse>.Error(ex.Message, 503);
        }

        await _orderService.SaveJodoOrderIdAsync(order.Id, result.JodoOrderId, ct);

        return JsonModel<InitiatePaymentResponse>.Success(new InitiatePaymentResponse(
            result.JodoOrderId,
            result.RedirectUrl,
            token
        ));
    }

    public async Task<JsonModel<bool>> HandleTenantWebhookAsync(string orgSlug, string rawBody, string receivedSignature, CancellationToken ct = default)
    {
        var tenant = await _tenantResolver.ResolveBySlugAsync(orgSlug, ct);
        if (tenant == null || !tenant.IsActive)
            return JsonModel<bool>.Error("Organization not found.", 404);

        using (_tenantContext.BeginScope(tenant.Id, tenant.Slug))
        {
            return await ProcessVerifiedWebhookAsync(tenant.Id, rawBody, receivedSignature, ct);
        }
    }

    public async Task<JsonModel<bool>> HandleLegacyWebhookAsync(string rawBody, string receivedSignature, CancellationToken ct = default)
    {
        var payload = DeserializeWebhookPayload(rawBody);
        if (payload == null)
            return JsonModel<bool>.Error("Invalid payload format.", 400);

        if (string.IsNullOrWhiteSpace(payload.Payload?.OrderId))
            return JsonModel<bool>.Error("Invalid webhook signature.", 401);

        var ownerOrgId = await _orderService.ResolveWebhookOwnerOrgIdAsync(payload.Payload.OrderId, ct);
        if (!ownerOrgId.HasValue || ownerOrgId.Value == Guid.Empty)
            return JsonModel<bool>.Error("Invalid webhook signature.", 401);

        var tenant = await _tenantResolver.ResolveByIdAsync(ownerOrgId.Value, ct);
        if (tenant == null || !tenant.IsActive)
            return JsonModel<bool>.Error("Invalid webhook signature.", 401);

        using (_tenantContext.BeginScope(tenant.Id, tenant.Slug))
        {
            return await ProcessVerifiedWebhookAsync(tenant.Id, rawBody, receivedSignature, ct);
        }
    }

    private async Task<JsonModel<bool>> ProcessVerifiedWebhookAsync(
        Guid orgId,
        string rawBody,
        string receivedSignature,
        CancellationToken ct)
    {
        var isValid = await _paymentGateway.VerifyWebhookSignatureAsync(rawBody, receivedSignature, orgId, ct);
        if (!isValid)
            return JsonModel<bool>.Error("Invalid webhook signature.", 401);

        var payload = DeserializeWebhookPayload(rawBody);
        if (payload == null)
            return JsonModel<bool>.Error("Invalid payload format.", 400);

        if (payload.Event != "order.payment.debited")
            return JsonModel<bool>.Success(true, "Event ignored.");

        var invoiceNumber = payload.Payload?.Order?.Notes
            ?.FirstOrDefault(n => n.Key == "erp_reference_id")?.Value;

        if (string.IsNullOrWhiteSpace(invoiceNumber))
            return JsonModel<bool>.Error("Missing erp_reference_id in notes.", 400);

        var jodoOrderId = payload.Payload!.OrderId;
        var paidAmount = payload.Payload.Order?.Details?.Sum(d => d.Amount) ?? 0m;

        return await _orderService.ConfirmPaymentByInvoiceAsync(invoiceNumber, jodoOrderId, paidAmount, ct);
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
