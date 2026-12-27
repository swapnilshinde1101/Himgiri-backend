using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IPaymentService
{
    Task<JsonModel<InitiatePaymentResponse>> InitiatePaymentAsync(InitiatePaymentRequest request, CancellationToken ct = default);
    Task<JsonModel<bool>> HandleTenantWebhookAsync(string orgSlug, string rawBody, string receivedSignature, CancellationToken ct = default);
    Task<JsonModel<bool>> HandleLegacyWebhookAsync(string rawBody, string receivedSignature, CancellationToken ct = default);
}
