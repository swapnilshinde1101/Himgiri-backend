using Himgiri.Core.Entities;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Himgiri.Infrastructure.Services;

public class JodoGatewayService : IPaymentGateway
{
    private readonly HttpClient _http;
    private readonly IPaymentConfigResolver _configResolver;
    private readonly ITenantContext _tenantContext;

    public JodoGatewayService(
        HttpClient http,
        IPaymentConfigResolver configResolver,
        ITenantContext tenantContext)
    {
        _http = http;
        _configResolver = configResolver;
        _tenantContext = tenantContext;
    }

    public async Task<InitiatePaymentResponse> CreatePaymentAsync(
        Order order,
        string callbackUrl,
        CancellationToken ct = default)
    {
        var orgId = order.OrganizationId != Guid.Empty ? order.OrganizationId : _tenantContext.OrganizationId;
        var resolved = await _configResolver.ResolveAsync(orgId, ct);

        if (resolved == null || !resolved.IsEnabled ||
            string.IsNullOrWhiteSpace(resolved.ApiKey) ||
            string.IsNullOrWhiteSpace(resolved.BaseUrl))
        {
            throw new InvalidOperationException("Payment gateway is not configured or enabled for this organization.");
        }

        var token = resolved.ApiKey;
        var baseUrl = resolved.BaseUrl.TrimEnd('/');

        var body = new
        {
            name = order.CustomerName,
            phone = order.Mobile,
            email = order.Email,
            details = new[]
            {
                new
                {
                    component_type = "School Kit Payment",
                    amount = order.GrandTotal
                }
            },
            callback_url = callbackUrl,
            notes = new[]
            {
                new { key = "erp_reference_id", value = order.InvoiceNumber }
            }
        };

        var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/integrations/pay/orders")
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);

        var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        var result = await response.Content
            .ReadFromJsonAsync<JodoCreateOrderResponse>(
                cancellationToken: ct);

        return new InitiatePaymentResponse(
            result!.Data.OrderId,
            result.Data.RedirectUrl
        );
    }

    public async Task<bool> VerifyWebhookSignatureAsync(
        string rawBody,
        string receivedSignature,
        Guid? organizationId = null,
        CancellationToken ct = default)
    {
        var targetOrgId = organizationId ?? _tenantContext.OrganizationId;
        if (targetOrgId == Guid.Empty)
            return false;

        var resolved = await _configResolver.ResolveAsync(targetOrgId, ct);
        var secret = resolved?.WebhookSecret;

        if (string.IsNullOrEmpty(secret))
        {
            return false;
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var computedBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody));
        var expectedSignature = Convert.ToHexString(computedBytes).ToLower();

        // MUST use constant-time comparison — prevents timing attacks
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expectedSignature),
            Encoding.UTF8.GetBytes(receivedSignature ?? string.Empty)
        );
    }
}
