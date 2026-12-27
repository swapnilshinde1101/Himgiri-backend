using System.IO;
using System.Text;
using Himgiri.Core.DTOs;
using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Himgiri.API.Controllers;

[Route("api/payments")]
public class PaymentsController : BaseController
{
    private readonly IPaymentService _paymentService;

    public PaymentsController(IPaymentService paymentService)
    {
        _paymentService = paymentService;
    }

    [HttpPost("initiate")]
    [AllowAnonymous]
    [EnableRateLimiting("PaymentInitiatePolicy")]
    public async Task<IActionResult> InitiatePayment([FromBody] InitiatePaymentRequest request, CancellationToken ct)
    {
        var result = await _paymentService.InitiatePaymentAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("webhook/{orgSlug}")]
    [AllowAnonymous]
    public async Task<IActionResult> HandleTenantWebhook(string orgSlug, CancellationToken ct)
    {
        var (rawBody, receivedSignature) = await ReadWebhookRequestAsync();
        var result = await _paymentService.HandleTenantWebhookAsync(orgSlug, rawBody, receivedSignature, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("webhook")]
    [AllowAnonymous]
    public async Task<IActionResult> HandleWebhook(CancellationToken ct)
    {
        var (rawBody, receivedSignature) = await ReadWebhookRequestAsync();
        var result = await _paymentService.HandleLegacyWebhookAsync(rawBody, receivedSignature, ct);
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
}
