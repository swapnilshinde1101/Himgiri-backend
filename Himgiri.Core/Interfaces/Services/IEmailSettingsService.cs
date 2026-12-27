using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IEmailSettingsService
{
    Task<JsonModel<EmailSettingsDto>> GetSettingsAsync(CancellationToken ct = default);
    Task<JsonModel<EmailSettingsDto>> UpdateSettingsAsync(UpdateEmailSettingsRequest request, CancellationToken ct = default);
    Task<JsonModel<object>> TestConnectionAsync(TestEmailRequest request, CancellationToken ct = default);
}
