using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IPlatformSettingsService
{
    /// <summary>
    /// Cached public-safe platform branding (never exposes AlertEmail).
    /// </summary>
    Task<PublicPlatformBrandingDto> GetPublicBrandingAsync(CancellationToken ct = default);

    /// <summary>
    /// Full singleton platform settings for PlatformSuperAdmin editing.
    /// </summary>
    Task<JsonModel<PlatformSettingsDto>> GetSettingsAsync(CancellationToken ct = default);

    /// <summary>
    /// Updates the singleton platform settings row and invalidates the branding cache immediately.
    /// </summary>
    Task<JsonModel<PlatformSettingsDto>> UpdateSettingsAsync(
        UpdatePlatformSettingsRequest request,
        CancellationToken ct = default,
        Guid? actorUserId = null,
        string? actorEmail = null);
}
