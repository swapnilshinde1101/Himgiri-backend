using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface ITenantSettingsService
{
    Task<JsonModel<BrandingSettingsDto>> GetBrandingSettingsAsync(CancellationToken ct = default);
    Task<JsonModel<BrandingSettingsDto>> UpdateBrandingSettingsAsync(UpdateBrandingSettingsRequest request, CancellationToken ct = default);

    Task<JsonModel<PaymentSettingsDto>> GetPaymentSettingsAsync(string apiBaseUrl, CancellationToken ct = default);
    Task<JsonModel<PaymentSettingsDto>> UpdatePaymentSettingsAsync(UpdatePaymentSettingsRequest request, string apiBaseUrl, CancellationToken ct = default);

    Task<JsonModel<WhatsAppSettingsDto>> GetWhatsAppSettingsAsync(CancellationToken ct = default);
    Task<JsonModel<WhatsAppSettingsDto>> UpdateWhatsAppSettingsAsync(UpdateWhatsAppSettingsRequest request, CancellationToken ct = default);
}
