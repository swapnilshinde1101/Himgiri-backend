using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace Himgiri.Infrastructure.Services;

public record ResolvedTenantInfo(
    Guid Id,
    string Name,
    string Slug,
    OrganizationStatus Status,
    bool IsActive,
    string? CustomDomain,
    bool IsCustomDomainVerified
);

public interface ITenantResolverService
{
    Task<ResolvedTenantInfo?> ResolveByIdAsync(Guid organizationId, CancellationToken ct = default);
    Task<ResolvedTenantInfo?> ResolveBySlugAsync(string slug, CancellationToken ct = default);
    Task<ResolvedTenantInfo?> ResolveByHostAsync(string host, CancellationToken ct = default);
    Task<bool> IsVerifiedCustomDomainAsync(string host, CancellationToken ct = default);
    void Invalidate(Guid organizationId, string? slug = null, string? customDomain = null);
}

/// <summary>
/// Resolves tenants by verified custom domain, subdomain, slug, or ID with short-lived
/// caching. Supports both path-slug (/s/:slug) and subdomain ({slug}.domain.com) storefronts.
/// </summary>
public sealed class TenantResolverService : ITenantResolverService
{
    private readonly HimgiriDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly IConfiguration _config;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(2);

    public TenantResolverService(HimgiriDbContext db, IMemoryCache cache, IConfiguration config)
    {
        _db = db;
        _cache = cache;
        _config = config;
    }

    public async Task<ResolvedTenantInfo?> ResolveByIdAsync(Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) return null;

        var cacheKey = $"tenant:id:{organizationId}";
        if (_cache.TryGetValue(cacheKey, out ResolvedTenantInfo? cached))
            return cached;

        var org = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == organizationId && !o.IsDeleted)
            .Select(o => new ResolvedTenantInfo(o.Id, o.Name, o.Slug, o.Status, o.IsActive, o.CustomDomain, o.IsCustomDomainVerified))
            .FirstOrDefaultAsync(ct);

        if (org != null)
            _cache.Set(cacheKey, org, CacheTtl);

        return org;
    }

    public async Task<ResolvedTenantInfo?> ResolveBySlugAsync(string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        var normalized = slug.Trim().ToLowerInvariant();

        var cacheKey = $"tenant:slug:{normalized}";
        if (_cache.TryGetValue(cacheKey, out ResolvedTenantInfo? cached))
            return cached;

        var org = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Slug.ToLower() == normalized && !o.IsDeleted)
            .Select(o => new ResolvedTenantInfo(o.Id, o.Name, o.Slug, o.Status, o.IsActive, o.CustomDomain, o.IsCustomDomainVerified))
            .FirstOrDefaultAsync(ct);

        if (org != null)
            _cache.Set(cacheKey, org, CacheTtl);

        return org;
    }

    public async Task<ResolvedTenantInfo?> ResolveByHostAsync(string host, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host)) return null;
        var normalizedHost = StripPort(host).ToLowerInvariant();

        // 1. Precedence #1: Verified custom domain
        var domainCacheKey = $"tenant:domain:{normalizedHost}";
        if (_cache.TryGetValue(domainCacheKey, out ResolvedTenantInfo? cachedDomain))
            return cachedDomain;

        var byDomain = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.CustomDomain != null && o.CustomDomain.ToLower() == normalizedHost && o.IsCustomDomainVerified && !o.IsDeleted)
            .Select(o => new ResolvedTenantInfo(o.Id, o.Name, o.Slug, o.Status, o.IsActive, o.CustomDomain, o.IsCustomDomainVerified))
            .FirstOrDefaultAsync(ct);

        if (byDomain != null)
        {
            _cache.Set(domainCacheKey, byDomain, CacheTtl);
            return byDomain;
        }

        // 2. Precedence #2: Subdomain under configured base domain (e.g., school-a.yourdomain.com)
        var baseDomain = _config["Saas:BaseDomain"]?.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(baseDomain) && normalizedHost.EndsWith($".{baseDomain}", StringComparison.Ordinal))
        {
            var subdomain = normalizedHost[..^(baseDomain.Length + 1)];
            var reserved = new[] { "www", "app", "admin", "api", "platform" };
            if (!string.IsNullOrWhiteSpace(subdomain) && !subdomain.Contains('.') && !reserved.Contains(subdomain))
            {
                return await ResolveBySlugAsync(subdomain, ct);
            }
        }

        return null;
    }

    public async Task<bool> IsVerifiedCustomDomainAsync(string host, CancellationToken ct = default)
    {
        var org = await ResolveByHostAsync(host, ct);
        return org != null && org.IsActive && org.Status != OrganizationStatus.Suspended;
    }

    public void Invalidate(Guid organizationId, string? slug = null, string? customDomain = null)
    {
        _cache.Remove($"tenant:id:{organizationId}");
        if (!string.IsNullOrWhiteSpace(slug))
            _cache.Remove($"tenant:slug:{slug.Trim().ToLowerInvariant()}");
        if (!string.IsNullOrWhiteSpace(customDomain))
            _cache.Remove($"tenant:domain:{StripPort(customDomain).ToLowerInvariant()}");
    }

    private static string StripPort(string host)
    {
        var idx = host.IndexOf(':');
        return idx > 0 ? host[..idx] : host;
    }
}
