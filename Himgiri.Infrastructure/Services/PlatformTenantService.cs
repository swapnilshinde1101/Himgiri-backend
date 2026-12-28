using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Platform-level tenant management and public storefront discovery service.
/// Keeps EF Core queries and platform scope handling out of API controllers.
/// </summary>
public sealed class PlatformTenantService : IPlatformTenantService
{
    private readonly HimgiriDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolverService _resolver;
    private readonly IAuthService _authService;

    public PlatformTenantService(
        HimgiriDbContext db,
        ITenantContext tenantContext,
        ITenantResolverService resolver,
        IAuthService authService)
    {
        _db = db;
        _tenantContext = tenantContext;
        _resolver = resolver;
        _authService = authService;
    }

    public async Task<JsonModel<PlatformDashboardDto>> GetDashboardAsync(CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var (currStartUtc, currEndUtc) = IstDateHelper.GetCurrentMonthBoundariesUtc();
            var (prevStartUtc, prevEndUtc) = IstDateHelper.GetPreviousMonthBoundariesUtc();
            var nowUtc = DateTime.UtcNow;

            var orgs = await _db.Organizations
                .AsNoTracking()
                .Where(o => !o.IsDeleted)
                .Select(o => new
                {
                    o.Id,
                    o.Name,
                    o.Slug,
                    o.Status,
                    o.PlanTier,
                    o.TrialEndsAt,
                    o.MaxOrdersPerMonth,
                    o.MaxStaffUsers,
                    o.CreatedAt
                })
                .ToListAsync(ct);

            var activeStaffByOrg = await _db.UserOrganizationRoles
                .AsNoTracking()
                .Where(m => !m.IsDeleted && m.IsActive && !m.User.IsDeleted && m.User.IsActive)
                .GroupBy(m => m.OrganizationId)
                .Select(g => new { OrgId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.OrgId, x => x.Count, ct);

            // Fetch only non-refunded/non-cancelled/non-failed orders across the 2-month IST window
            // and aggregate in memory so decimal sums behave identically on PostgreSQL and SQLite.
            var pendingCutoffUtc = nowUtc.Subtract(TenantQuotaService.PendingReservationWindow);
            var twoMonthOrders = await _db.Orders
                .AsNoTracking()
                .Where(o =>
                    !o.IsDeleted &&
                    o.CreatedAt >= prevStartUtc &&
                    o.CreatedAt < currEndUtc &&
                    o.Status != OrderStatus.Refunded &&
                    o.Status != OrderStatus.Cancelled &&
                    o.PaymentStatus != PaymentStatus.Failed &&
                    (o.Status != OrderStatus.Pending || o.CreatedAt >= pendingCutoffUtc))
                .Select(o => new { o.OrganizationId, o.GrandTotal, o.PaymentStatus, o.CreatedAt })
                .ToListAsync(ct);

            var currOrders = twoMonthOrders.Where(o => o.CreatedAt >= currStartUtc).ToList();
            var prevOrders = twoMonthOrders.Where(o => o.CreatedAt >= prevStartUtc && o.CreatedAt < prevEndUtc).ToList();

            var currByOrg = currOrders
                .GroupBy(o => o.OrganizationId)
                .ToDictionary(
                    g => g.Key,
                    g => (
                        Count: g.Count(),
                        // GMV strictly counts confirmed paid orders — never unpaid Pending checkouts.
                        PaidGmv: g.Where(x => x.PaymentStatus == PaymentStatus.Success).Sum(x => x.GrandTotal)
                    ));

            var expiringTrials = orgs
                .Where(o => o.Status == OrganizationStatus.Trial && o.TrialEndsAt.HasValue)
                .Select(o =>
                {
                    var delta = (o.TrialEndsAt!.Value - nowUtc).TotalDays;
                    var isExpired = delta <= 0;
                    var daysRemaining = isExpired ? 0 : (int)Math.Ceiling(delta);
                    return new PlatformTrialAlertDto(o.Id, o.Name, o.Slug, o.PlanTier, o.TrialEndsAt.Value, daysRemaining, isExpired);
                })
                .Where(t => t.IsExpired || t.DaysRemaining <= 14)
                .OrderBy(t => t.IsExpired ? 0 : 1)
                .ThenBy(t => t.TrialEndsAt)
                .ToList();

            var nearQuotaTenants = orgs
                .Where(o => o.Status != OrganizationStatus.Suspended)
                .Select(o =>
                {
                    var orderCount = currByOrg.TryGetValue(o.Id, out var c) ? c.Count : 0;
                    var staffCount = activeStaffByOrg.TryGetValue(o.Id, out var s) ? s : 0;
                    int? orderPct = o.MaxOrdersPerMonth is > 0 ? (int)Math.Round(orderCount * 100.0 / o.MaxOrdersPerMonth.Value) : null;
                    int? staffPct = o.MaxStaffUsers is > 0 ? (int)Math.Round(staffCount * 100.0 / o.MaxStaffUsers.Value) : null;
                    return new PlatformQuotaAlertDto(
                        o.Id, o.Name, o.Slug, o.PlanTier,
                        orderCount, o.MaxOrdersPerMonth, orderPct,
                        staffCount, o.MaxStaffUsers, staffPct);
                })
                .Where(q => (q.OrderUsagePercent ?? 0) >= 80 || (q.StaffUsagePercent ?? 0) >= 80)
                .OrderByDescending(q => Math.Max(q.OrderUsagePercent ?? 0, q.StaffUsagePercent ?? 0))
                .ToList();

            var topTenants = orgs
                .Select(o =>
                {
                    var stats = currByOrg.TryGetValue(o.Id, out var c) ? c : (Count: 0, PaidGmv: 0m);
                    var staffCount = activeStaffByOrg.TryGetValue(o.Id, out var s) ? s : 0;
                    return new PlatformTopTenantDto(o.Id, o.Name, o.Slug, o.Status, o.PlanTier, stats.Count, stats.PaidGmv, staffCount);
                })
                .OrderByDescending(t => t.GmvThisMonth)
                .ThenByDescending(t => t.OrdersThisMonth)
                .ThenBy(t => t.Name)
                .Take(5)
                .ToList();

            var recentOrgs = orgs
                .OrderByDescending(o => o.CreatedAt)
                .Take(5)
                .Select(o => new PlatformRecentTenantDto(o.Id, o.Name, o.Slug, o.Status, o.PlanTier, o.CreatedAt))
                .ToList();

            var dto = new PlatformDashboardDto(
                TotalOrganizations: orgs.Count,
                ActiveOrganizations: orgs.Count(o => o.Status == OrganizationStatus.Active),
                TrialOrganizations: orgs.Count(o => o.Status == OrganizationStatus.Trial),
                SuspendedOrganizations: orgs.Count(o => o.Status == OrganizationStatus.Suspended),
                ExpiredTrialOrganizations: orgs.Count(o => TenantQuotaService.IsTrialExpired(o.Status, o.TrialEndsAt)),
                TotalActiveStaff: activeStaffByOrg.Values.Sum(),
                OrdersThisMonth: currOrders.Count,
                OrdersLastMonth: prevOrders.Count,
                GmvThisMonth: currOrders.Where(o => o.PaymentStatus == PaymentStatus.Success).Sum(o => o.GrandTotal),
                GmvLastMonth: prevOrders.Where(o => o.PaymentStatus == PaymentStatus.Success).Sum(o => o.GrandTotal),
                ExpiringTrials: expiringTrials,
                NearQuotaTenants: nearQuotaTenants,
                TopTenantsThisMonth: topTenants,
                RecentOrganizations: recentOrgs);

            return JsonModel<PlatformDashboardDto>.Success(dto);
        }
    }

    public async Task<JsonModel<List<PlatformTenantSummaryDto>>> GetAllTenantsAsync(CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var (monthStartUtc, monthEndUtc) = IstDateHelper.GetCurrentMonthBoundariesUtc();
            var nowUtc = DateTime.UtcNow;
            var pendingCutoffUtc = nowUtc.Subtract(TenantQuotaService.PendingReservationWindow);

            var orgs = await _db.Organizations
                .AsNoTracking()
                .Where(o => !o.IsDeleted)
                .OrderBy(o => o.Name)
                .Select(o => new
                {
                    o.Id,
                    o.Name,
                    o.Slug,
                    o.CustomDomain,
                    o.IsCustomDomainVerified,
                    o.Status,
                    o.PlanTier,
                    o.TrialEndsAt,
                    o.MaxOrdersPerMonth,
                    o.MaxStaffUsers,
                    o.QuotaHardStopEnabled,
                    o.QuotaGracePercent,
                    o.TrialGraceDays,
                    o.IsActive,
                    StaffCount = _db.UserOrganizationRoles.Count(m => m.OrganizationId == o.Id && !m.IsDeleted && m.IsActive && !m.User.IsDeleted && m.User.IsActive),
                    OrderCount = _db.Orders.Count(ord => ord.OrganizationId == o.Id && !ord.IsDeleted),
                    o.CreatedAt,
                    OrdersThisMonth = _db.Orders.Count(ord =>
                        ord.OrganizationId == o.Id &&
                        !ord.IsDeleted &&
                        ord.CreatedAt >= monthStartUtc &&
                        ord.CreatedAt < monthEndUtc &&
                        ord.Status != OrderStatus.Refunded &&
                        ord.Status != OrderStatus.Cancelled &&
                        ord.PaymentStatus != PaymentStatus.Failed &&
                        (ord.Status != OrderStatus.Pending || ord.CreatedAt >= pendingCutoffUtc))
                })
                .ToListAsync(ct);

            var result = orgs.Select(o =>
            {
                var isExpired = TenantQuotaService.IsTrialExpired(o.Status, o.TrialEndsAt, nowUtc);
                var isInTrialGrace = TenantQuotaService.IsInTrialGracePeriod(o.Status, o.TrialEndsAt, o.TrialGraceDays, nowUtc);
                var effectiveLimit = TenantQuotaService.ComputeEffectiveOrderLimit(o.MaxOrdersPerMonth, o.QuotaGracePercent);
                var isOrderExceeded = o.MaxOrdersPerMonth.HasValue && o.OrdersThisMonth >= o.MaxOrdersPerMonth.Value;
                var isOrderHardBlocked = o.QuotaHardStopEnabled && effectiveLimit.HasValue && o.OrdersThisMonth >= effectiveLimit.Value;
                var isInOrderGrace = isOrderExceeded && !isOrderHardBlocked && effectiveLimit.HasValue && o.OrdersThisMonth < effectiveLimit.Value;

                return new PlatformTenantSummaryDto(
                    o.Id, o.Name, o.Slug, o.CustomDomain, o.IsCustomDomainVerified,
                    o.Status, o.PlanTier, o.TrialEndsAt, o.MaxOrdersPerMonth, o.MaxStaffUsers,
                    o.IsActive, o.StaffCount, o.OrderCount, o.CreatedAt,
                    o.OrdersThisMonth, isExpired,
                    o.QuotaHardStopEnabled, o.QuotaGracePercent, o.TrialGraceDays,
                    isInTrialGrace, isInOrderGrace, isOrderExceeded);
            }).ToList();

            return JsonModel<List<PlatformTenantSummaryDto>>.Success(result);
        }
    }

    public async Task<JsonModel<PlatformTenantDetailDto>> GetTenantByIdAsync(Guid id, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations
                .Include(o => o.Branding)
                .Include(o => o.PaymentConfig)
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);

            if (org == null)
                return JsonModel<PlatformTenantDetailDto>.Error("Organization not found.", 404);

            var (monthStartUtc, monthEndUtc) = IstDateHelper.GetCurrentMonthBoundariesUtc();
            var pendingCutoffUtc = DateTime.UtcNow.Subtract(TenantQuotaService.PendingReservationWindow);
            var staffCount = await _db.UserOrganizationRoles.CountAsync(m => m.OrganizationId == id && !m.IsDeleted && m.IsActive && !m.User.IsDeleted && m.User.IsActive, ct);
            var orderCount = await _db.Orders.CountAsync(o => o.OrganizationId == id && !o.IsDeleted, ct);
            var ordersThisMonth = await _db.Orders.CountAsync(ord =>
                ord.OrganizationId == id &&
                !ord.IsDeleted &&
                ord.CreatedAt >= monthStartUtc &&
                ord.CreatedAt < monthEndUtc &&
                ord.Status != OrderStatus.Refunded &&
                ord.Status != OrderStatus.Cancelled &&
                ord.PaymentStatus != PaymentStatus.Failed &&
                (ord.Status != OrderStatus.Pending || ord.CreatedAt >= pendingCutoffUtc), ct);
            var nowUtc = DateTime.UtcNow;
            var isTrialExpired = TenantQuotaService.IsTrialExpired(org.Status, org.TrialEndsAt, nowUtc);
            var isInTrialGrace = TenantQuotaService.IsInTrialGracePeriod(org.Status, org.TrialEndsAt, org.TrialGraceDays, nowUtc);
            var effectiveLimit = TenantQuotaService.ComputeEffectiveOrderLimit(org.MaxOrdersPerMonth, org.QuotaGracePercent);
            var isOrderExceeded = org.MaxOrdersPerMonth.HasValue && ordersThisMonth >= org.MaxOrdersPerMonth.Value;
            var isOrderHardBlocked = org.QuotaHardStopEnabled && effectiveLimit.HasValue && ordersThisMonth >= effectiveLimit.Value;
            var isInOrderGrace = isOrderExceeded && !isOrderHardBlocked && effectiveLimit.HasValue && ordersThisMonth < effectiveLimit.Value;

            var detail = new PlatformTenantDetailDto(
                org.Id,
                org.Name,
                org.Slug,
                org.CustomDomain,
                org.IsCustomDomainVerified,
                org.Status,
                org.PlanTier,
                org.TrialEndsAt,
                org.MaxOrdersPerMonth,
                org.MaxStaffUsers,
                org.IsActive,
                org.Branding == null ? null : new BrandingSettingsDto(
                    org.Branding.StorefrontTitle,
                    org.Branding.LogoUrl,
                    org.Branding.FaviconUrl,
                    org.Branding.PrimaryColor,
                    org.Branding.SecondaryColor,
                    org.Branding.AccentColor,
                    org.Branding.SupportEmail,
                    org.Branding.SupportPhone,
                    org.Branding.FooterText,
                    org.Branding.InvoiceFooterNote),
                org.PaymentConfig?.PaymentMode ?? PaymentMode.PlatformManaged,
                org.PaymentConfig?.IsEnabled ?? false,
                staffCount,
                orderCount,
                org.CreatedAt,
                ordersThisMonth,
                isTrialExpired,
                org.QuotaHardStopEnabled,
                org.QuotaGracePercent,
                org.TrialGraceDays,
                isInTrialGrace,
                isInOrderGrace,
                isOrderExceeded
            );

            return JsonModel<PlatformTenantDetailDto>.Success(detail);
        }
    }

    public async Task<JsonModel<List<TenantSubscriptionAuditLogDto>>> GetTenantAuditLogsAsync(Guid id, CancellationToken ct = default)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var exists = await _db.Organizations.AsNoTracking().AnyAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (!exists)
                return JsonModel<List<TenantSubscriptionAuditLogDto>>.Error("Organization not found.", 404);

            var logs = await _db.TenantSubscriptionAuditLogs
                .AsNoTracking()
                .Where(l => l.OrganizationId == id && !l.IsDeleted)
                .OrderByDescending(l => l.CreatedAt)
                .Take(100)
                .Select(l => new TenantSubscriptionAuditLogDto(
                    l.Id,
                    l.OrganizationId,
                    l.ActorUserId,
                    l.ActorEmail,
                    l.Action,
                    l.FieldName,
                    l.OldValue,
                    l.NewValue,
                    l.Reason,
                    l.CreatedAt))
                .ToListAsync(ct);

            return JsonModel<List<TenantSubscriptionAuditLogDto>>.Success(logs);
        }
    }

    public async Task<JsonModel<bool>> UpdateTenantAsync(
        Guid id,
        UpdateTenantRequest request,
        CancellationToken ct = default,
        Guid? actorUserId = null,
        string? actorEmail = null)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return JsonModel<bool>.Error("Organization not found.", 404);

            var oldDomain = org.CustomDomain;
            var newDomain = string.IsNullOrWhiteSpace(request.CustomDomain)
                ? null
                : request.CustomDomain.Trim().ToLowerInvariant();

            if (newDomain != null && !string.Equals(newDomain, oldDomain, StringComparison.OrdinalIgnoreCase))
            {
                var domainTaken = await _db.Organizations
                    .AnyAsync(o => o.Id != id && o.CustomDomain != null && o.CustomDomain.ToLower() == newDomain && !o.IsDeleted, ct);
                if (domainTaken)
                    return JsonModel<bool>.Error($"Custom domain '{newDomain}' is already in use.", 409);

                org.IsCustomDomainVerified = false;
            }
            else if (newDomain == null)
            {
                org.IsCustomDomainVerified = false;
            }

            var newName = request.Name.Trim();
            var newPlan = string.IsNullOrWhiteSpace(request.PlanTier) ? org.PlanTier : request.PlanTier.Trim();
            var newTrialEndsAt = request.TrialEndsAt?.ToUniversalTime();
            var newHardStop = request.QuotaHardStopEnabled ?? org.QuotaHardStopEnabled;
            var newGracePct = request.QuotaGracePercent.HasValue ? Math.Clamp(request.QuotaGracePercent.Value, 0, 100) : org.QuotaGracePercent;
            var newTrialGraceDays = request.TrialGraceDays.HasValue ? Math.Clamp(request.TrialGraceDays.Value, 0, 30) : org.TrialGraceDays;
            var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

            var auditLogs = new List<TenantSubscriptionAuditLog>();
            void Track(string field, string? oldVal, string? newVal)
            {
                if (string.Equals(oldVal, newVal, StringComparison.Ordinal)) return;
                auditLogs.Add(new TenantSubscriptionAuditLog
                {
                    OrganizationId = org.Id,
                    ActorUserId = actorUserId,
                    ActorEmail = actorEmail,
                    Action = "PlanUpdated",
                    FieldName = field,
                    OldValue = oldVal,
                    NewValue = newVal,
                    Reason = reason
                });
            }

            Track("Name", org.Name, newName);
            Track("CustomDomain", oldDomain, newDomain);
            Track("PlanTier", org.PlanTier, newPlan);
            Track("TrialEndsAt", org.TrialEndsAt?.ToString("O"), newTrialEndsAt?.ToString("O"));
            Track("MaxOrdersPerMonth", org.MaxOrdersPerMonth?.ToString(), request.MaxOrdersPerMonth?.ToString());
            Track("MaxStaffUsers", org.MaxStaffUsers?.ToString(), request.MaxStaffUsers?.ToString());
            Track("QuotaHardStopEnabled", org.QuotaHardStopEnabled.ToString(), newHardStop.ToString());
            Track("QuotaGracePercent", org.QuotaGracePercent.ToString(), newGracePct.ToString());
            Track("TrialGraceDays", org.TrialGraceDays.ToString(), newTrialGraceDays.ToString());

            // Reset alert idempotency markers when limits are expanded or trial date shifts
            if (org.TrialEndsAt != newTrialEndsAt)
            {
                org.LastTrialAlertStage = null;
            }
            if ((request.MaxOrdersPerMonth == null && org.MaxOrdersPerMonth != null) ||
                (request.MaxOrdersPerMonth.HasValue && org.MaxOrdersPerMonth.HasValue && request.MaxOrdersPerMonth.Value > org.MaxOrdersPerMonth.Value))
            {
                org.LastOrderQuotaAlertMonth = null;
                org.LastOrderQuotaAlertLevel = null;
            }

            org.Name = newName;
            org.CustomDomain = newDomain;
            org.PlanTier = newPlan;
            org.TrialEndsAt = newTrialEndsAt;
            org.MaxOrdersPerMonth = request.MaxOrdersPerMonth;
            org.MaxStaffUsers = request.MaxStaffUsers;
            org.QuotaHardStopEnabled = newHardStop;
            org.QuotaGracePercent = newGracePct;
            org.TrialGraceDays = newTrialGraceDays;

            if (auditLogs.Count > 0)
            {
                _db.TenantSubscriptionAuditLogs.AddRange(auditLogs);
            }

            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, oldDomain);
            _resolver.Invalidate(org.Id, org.Slug, newDomain);

            return JsonModel<bool>.Success(true, "Organization updated successfully.");
        }
    }

    public async Task<JsonModel<bool>> UpdateTenantStatusAsync(
        Guid id,
        UpdateTenantStatusRequest request,
        CancellationToken ct = default,
        Guid? actorUserId = null,
        string? actorEmail = null)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return JsonModel<bool>.Error("Organization not found.", 404);

            var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
            if (org.Status != request.Status)
            {
                _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
                {
                    OrganizationId = org.Id,
                    ActorUserId = actorUserId,
                    ActorEmail = actorEmail,
                    Action = "StatusChanged",
                    FieldName = "Status",
                    OldValue = org.Status.ToString(),
                    NewValue = request.Status.ToString(),
                    Reason = reason
                });
                org.LastTrialAlertStage = null;
            }
            if (org.IsActive != request.IsActive)
            {
                _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
                {
                    OrganizationId = org.Id,
                    ActorUserId = actorUserId,
                    ActorEmail = actorEmail,
                    Action = "StatusChanged",
                    FieldName = "IsActive",
                    OldValue = org.IsActive.ToString(),
                    NewValue = request.IsActive.ToString(),
                    Reason = reason
                });
            }

            org.Status = request.Status;
            org.IsActive = request.IsActive;
            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, org.CustomDomain);
            return JsonModel<bool>.Success(true, $"Organization status updated to {org.Status}.");
        }
    }

    public async Task<JsonModel<bool>> VerifyTenantDomainAsync(
        Guid id,
        VerifyTenantDomainRequest request,
        CancellationToken ct = default,
        Guid? actorUserId = null,
        string? actorEmail = null)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, ct);
            if (org == null)
                return JsonModel<bool>.Error("Organization not found.", 404);

            if (string.IsNullOrWhiteSpace(org.CustomDomain))
                return JsonModel<bool>.Error("Set a custom domain before toggling verification.", 400);

            if (org.IsCustomDomainVerified != request.IsVerified)
            {
                _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
                {
                    OrganizationId = org.Id,
                    ActorUserId = actorUserId,
                    ActorEmail = actorEmail,
                    Action = "DomainVerificationChanged",
                    FieldName = "IsCustomDomainVerified",
                    OldValue = org.IsCustomDomainVerified.ToString(),
                    NewValue = request.IsVerified.ToString(),
                    Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim()
                });
            }

            org.IsCustomDomainVerified = request.IsVerified;
            await _db.SaveChangesAsync(ct);

            _resolver.Invalidate(org.Id, org.Slug, org.CustomDomain);
            return JsonModel<bool>.Success(true, $"Custom domain verification set to {request.IsVerified}.");
        }
    }

    public async Task<JsonModel<LoginResponse>> ImpersonateTenantAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken ct = default,
        string? actorEmail = null)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var response = await _authService.SwitchOrganizationAsync(userId, tenantId, ct, impersonatedByUserId: userId);
            if (response == null)
                return JsonModel<LoginResponse>.Error("Organization not found or inactive.", 404);

            _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
            {
                OrganizationId = tenantId,
                ActorUserId = userId,
                ActorEmail = actorEmail ?? response.Email,
                Action = "Impersonated",
                FieldName = "Session",
                OldValue = null,
                NewValue = $"Entered /s/{response.ActiveOrganizationSlug}",
                Reason = "Platform support access"
            });
            await _db.SaveChangesAsync(ct);

            return JsonModel<LoginResponse>.Success(response, "Switched into organization scope.");
        }
    }

    public async Task<JsonModel<LoginResponse>> ExitImpersonationAsync(
        Guid userId,
        Guid? previousOrganizationId = null,
        CancellationToken ct = default,
        string? actorEmail = null)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var response = await _authService.ExitImpersonationAsync(userId, ct);
            if (response == null)
                return JsonModel<LoginResponse>.Error("Unable to restore platform session.", 401);

            if (previousOrganizationId.HasValue && previousOrganizationId.Value != Guid.Empty)
            {
                var orgExists = await _db.Organizations.AsNoTracking()
                    .AnyAsync(o => o.Id == previousOrganizationId.Value && !o.IsDeleted, ct);
                if (orgExists)
                {
                    _db.TenantSubscriptionAuditLogs.Add(new TenantSubscriptionAuditLog
                    {
                        OrganizationId = previousOrganizationId.Value,
                        ActorUserId = userId,
                        ActorEmail = actorEmail ?? response.Email,
                        Action = "ExitedImpersonation",
                        FieldName = "Session",
                        OldValue = previousOrganizationId.Value.ToString(),
                        NewValue = "Platform Console",
                        Reason = "Exited school workspace"
                    });
                    await _db.SaveChangesAsync(ct);
                }
            }

            return JsonModel<LoginResponse>.Success(response, "Returned to platform session.");
        }
    }

    public async Task<JsonModel<PublicTenantResolveDto>> ResolvePublicTenantAsync(
        string? host,
        string? slug,
        string requestHost,
        CancellationToken ct = default)
    {
        ResolvedTenantInfo? resolved;
        if (!string.IsNullOrWhiteSpace(slug))
            resolved = await _resolver.ResolveBySlugAsync(slug, ct);
        else if (!string.IsNullOrWhiteSpace(host))
            resolved = await _resolver.ResolveByHostAsync(host, ct);
        else
            resolved = await _resolver.ResolveByHostAsync(requestHost, ct);

        if (resolved == null || !resolved.IsActive)
            return JsonModel<PublicTenantResolveDto>.Error("Store not found.", 404);

        var branding = await _db.OrganizationBrandings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.OrganizationId == resolved.Id && !b.IsDeleted, ct);

        var dto = new PublicTenantResolveDto(
            resolved.Id,
            resolved.Name,
            resolved.Slug,
            resolved.Status,
            new PublicTenantBrandingDto(
                StorefrontTitle: !string.IsNullOrWhiteSpace(branding?.StorefrontTitle) ? branding!.StorefrontTitle : resolved.Name,
                LogoUrl: branding?.LogoUrl,
                FaviconUrl: branding?.FaviconUrl,
                PrimaryColor: !string.IsNullOrWhiteSpace(branding?.PrimaryColor) ? branding!.PrimaryColor : "#0F172A",
                SecondaryColor: !string.IsNullOrWhiteSpace(branding?.SecondaryColor) ? branding!.SecondaryColor : "#4F46E5",
                AccentColor: !string.IsNullOrWhiteSpace(branding?.AccentColor) ? branding!.AccentColor : "#10B981",
                SupportEmail: branding?.SupportEmail,
                SupportPhone: branding?.SupportPhone,
                FooterText: branding?.FooterText
            )
        );

        return JsonModel<PublicTenantResolveDto>.Success(dto);
    }
}
