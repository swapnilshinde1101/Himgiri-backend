using Himgiri.Core.Constants;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Manages the singleton PlatformSettings row with short-lived in-memory caching
/// so Super Admin renames apply live across UI, emails, and onboarding with zero restarts.
/// </summary>
public sealed class PlatformSettingsService : IPlatformSettingsService
{
    public const string PublicBrandingCacheKey = "platform:public-branding";
    // Kept short (60s) so future multi-instance deployments self-heal quickly without Redis.
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private readonly HimgiriDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly ILogger<PlatformSettingsService>? _logger;

    public PlatformSettingsService(
        HimgiriDbContext db,
        IMemoryCache cache,
        ILogger<PlatformSettingsService>? logger = null)
    {
        _db = db;
        _cache = cache;
        _logger = logger;
    }

    public async Task<PublicPlatformBrandingDto> GetPublicBrandingAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(PublicBrandingCacheKey, out PublicPlatformBrandingDto? cached) && cached != null)
        {
            return cached;
        }

        var row = await _db.PlatformSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == TenantConstants.DefaultPlatformSettingsId && !p.IsDeleted, ct);

        var dto = MapToPublic(row);
        _cache.Set(PublicBrandingCacheKey, dto, CacheTtl);
        return dto;
    }

    public async Task<JsonModel<PlatformSettingsDto>> GetSettingsAsync(CancellationToken ct = default)
    {
        var row = await _db.PlatformSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == TenantConstants.DefaultPlatformSettingsId && !p.IsDeleted, ct);

        var dto = row == null
            ? new PlatformSettingsDto(
                TenantConstants.DefaultPlatformAppName,
                TenantConstants.DefaultPlatformTagline,
                null,
                null,
                null,
                TenantConstants.DefaultPlatformAppName,
                null,
                null)
            : MapToDetail(row);

        return JsonModel<PlatformSettingsDto>.Success(dto);
    }

    public async Task<JsonModel<PlatformSettingsDto>> UpdateSettingsAsync(
        UpdatePlatformSettingsRequest request,
        CancellationToken ct = default,
        Guid? actorUserId = null,
        string? actorEmail = null)
    {
        var appName = SanitizeSingleLine(request.AppName);
        if (string.IsNullOrWhiteSpace(appName))
        {
            return JsonModel<PlatformSettingsDto>.Error("Application name is required.", 400);
        }

        var row = await _db.PlatformSettings
            .FirstOrDefaultAsync(p => p.Id == TenantConstants.DefaultPlatformSettingsId, ct);

        var isNew = row == null;
        var oldAppName = row?.AppName;
        var oldPoweredBy = row?.PoweredByText;
        if (row == null)
        {
            row = new PlatformSettings
            {
                Id = TenantConstants.DefaultPlatformSettingsId,
                IsActive = true,
                IsDeleted = false,
                CreatedAt = DateTime.UtcNow
            };
            _db.PlatformSettings.Add(row);
        }

        row.AppName = appName;
        row.Tagline = SanitizeSingleLine(request.Tagline);
        row.LogoUrl = NullIfBlank(request.LogoUrl);
        row.FaviconUrl = NullIfBlank(request.FaviconUrl);
        row.SupportEmail = SanitizeSingleLine(request.SupportEmail);
        // Keep null when blank so future AppName renames automatically update footer attribution.
        row.PoweredByText = SanitizeSingleLine(request.PoweredByText);
        row.AlertEmail = SanitizeSingleLine(request.AlertEmail);
        row.IsDeleted = false;
        row.IsActive = true;
        if (!isNew)
        {
            row.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
        _cache.Remove(PublicBrandingCacheKey);

        _logger?.LogInformation(
            "PlatformSettings updated by {ActorEmail} ({ActorUserId}): AppName '{OldAppName}' -> '{NewAppName}', PoweredByText '{OldPoweredBy}' -> '{NewPoweredBy}'",
            actorEmail ?? "unknown",
            actorUserId?.ToString() ?? "unknown",
            oldAppName ?? "(none)",
            row.AppName,
            oldPoweredBy ?? "(auto)",
            row.PoweredByText ?? "(auto)");

        return JsonModel<PlatformSettingsDto>.Success(MapToDetail(row), "Platform settings updated successfully.");
    }

    private static PublicPlatformBrandingDto MapToPublic(PlatformSettings? row)
    {
        if (row == null)
        {
            return new PublicPlatformBrandingDto(
                TenantConstants.DefaultPlatformAppName,
                TenantConstants.DefaultPlatformTagline,
                null,
                null,
                null,
                TenantConstants.DefaultPlatformAppName);
        }

        var appName = string.IsNullOrWhiteSpace(row.AppName)
            ? TenantConstants.DefaultPlatformAppName
            : row.AppName;

        return new PublicPlatformBrandingDto(
            appName,
            row.Tagline,
            row.LogoUrl,
            row.FaviconUrl,
            row.SupportEmail,
            string.IsNullOrWhiteSpace(row.PoweredByText) ? appName : row.PoweredByText);
    }

    private static PlatformSettingsDto MapToDetail(PlatformSettings row) =>
        new(
            string.IsNullOrWhiteSpace(row.AppName) ? TenantConstants.DefaultPlatformAppName : row.AppName,
            row.Tagline,
            row.LogoUrl,
            row.FaviconUrl,
            row.SupportEmail,
            row.PoweredByText,
            row.AlertEmail,
            row.UpdatedAt ?? row.CreatedAt);

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? SanitizeSingleLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var cleaned = value.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }
}
