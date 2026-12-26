using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IVendorSettingsService
{
    Task<JsonModel<VendorSettingsDto>> GetSettingsAsync(CancellationToken ct = default);
    Task<JsonModel<bool>> UpdateSettingsAsync(UpdateVendorSettingsRequest request, CancellationToken ct = default);
}
