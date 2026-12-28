using Himgiri.Core.DTOs;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Centralizes tenant plan quota (MaxOrdersPerMonth, MaxStaffUsers), soft-limit grace,
/// and TrialEndsAt / TrialGraceDays enforcement.
/// </summary>
public sealed class TenantQuotaService : ITenantQuotaService
{
    /// <summary>
    /// Unpaid Pending orders hold a temporary quota slot for 30 minutes to prevent
    /// concurrent over-quota bursts without letting abandoned checkouts DoS a store for 48h.
    /// </summary>
    public static readonly TimeSpan PendingReservationWindow = TimeSpan.FromMinutes(30);

    private readonly HimgiriDbContext _db;

    public TenantQuotaService(HimgiriDbContext db)
    {
        _db = db;
    }

    public async Task<JsonModel<bool>> EnsureCanCreateOrderAsync(Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            return JsonModel<bool>.Error("Organization context is missing.", 400);

        var org = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == organizationId && !o.IsDeleted)
            .Select(o => new
            {
                o.Status,
                o.TrialEndsAt,
                o.TrialGraceDays,
                o.MaxOrdersPerMonth,
                o.QuotaHardStopEnabled,
                o.QuotaGracePercent
            })
            .FirstOrDefaultAsync(ct);

        if (org is null)
            return JsonModel<bool>.Error("Store not found.", 404);

        if (org.Status == OrganizationStatus.Suspended)
        {
            return JsonModel<bool>.Error("This store is currently unavailable. Please contact the school administrator.", 403);
        }

        if (IsTrialHardBlocked(org.Status, org.TrialEndsAt, org.TrialGraceDays))
        {
            return JsonModel<bool>.Error("This store is currently unavailable. Please contact the school administrator.", 403);
        }

        // Soft-limit mode (default false) warns tenant admins instead of blocking school-rush checkouts.
        if (org.QuotaHardStopEnabled && org.MaxOrdersPerMonth.HasValue)
        {
            var effectiveLimit = ComputeEffectiveOrderLimit(org.MaxOrdersPerMonth, org.QuotaGracePercent)!.Value;
            var ordersThisMonth = await CountBillableOrdersThisMonthAsync(organizationId, ct);
            if (ordersThisMonth >= effectiveLimit)
            {
                // Do not expose internal plan quotas to anonymous parents.
                return JsonModel<bool>.Error("This store has reached its monthly order limit. Please contact the school administrator.", 403);
            }
        }

        return JsonModel<bool>.Success(true);
    }

    public async Task<JsonModel<bool>> EnsureCanAddStaffAsync(Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            return JsonModel<bool>.Error("Organization context is missing.", 400);

        var org = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == organizationId && !o.IsDeleted)
            .Select(o => new { o.Status, o.TrialEndsAt, o.TrialGraceDays, o.MaxStaffUsers })
            .FirstOrDefaultAsync(ct);

        if (org is null)
            return JsonModel<bool>.Error("Organization not found.", 404);

        if (IsTrialHardBlocked(org.Status, org.TrialEndsAt, org.TrialGraceDays))
        {
            return JsonModel<bool>.Error("Your free trial and grace period have expired. Contact your platform administrator to activate your plan.", 403);
        }

        if (org.MaxStaffUsers.HasValue)
        {
            var activeStaffCount = await CountActiveStaffAsync(organizationId, ct);
            if (activeStaffCount >= org.MaxStaffUsers.Value)
            {
                return JsonModel<bool>.Error(
                    $"Staff limit reached ({activeStaffCount}/{org.MaxStaffUsers.Value}). Contact your platform administrator to upgrade your plan.",
                    403);
            }
        }

        return JsonModel<bool>.Success(true);
    }

    public async Task<TenantUsageDto?> GetTenantUsageAsync(Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) return null;

        var org = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == organizationId && !o.IsDeleted)
            .Select(o => new
            {
                o.PlanTier,
                o.Status,
                o.TrialEndsAt,
                o.TrialGraceDays,
                o.MaxOrdersPerMonth,
                o.MaxStaffUsers,
                o.QuotaHardStopEnabled,
                o.QuotaGracePercent
            })
            .FirstOrDefaultAsync(ct);

        if (org is null) return null;

        var nowUtc = DateTime.UtcNow;
        var ordersThisMonth = await CountBillableOrdersThisMonthAsync(organizationId, ct);
        var activeStaffCount = await CountActiveStaffAsync(organizationId, ct);

        var isExpired = IsTrialExpired(org.Status, org.TrialEndsAt, nowUtc);
        var trialGraceEndsAt = ComputeTrialGraceEndsAt(org.Status, org.TrialEndsAt, org.TrialGraceDays);
        var isInTrialGrace = IsInTrialGracePeriod(org.Status, org.TrialEndsAt, org.TrialGraceDays, nowUtc);
        var isTrialHardBlocked = IsTrialHardBlocked(org.Status, org.TrialEndsAt, org.TrialGraceDays, nowUtc);

        int? trialDaysRemaining = null;
        if (org.Status == OrganizationStatus.Trial && org.TrialEndsAt.HasValue)
        {
            var delta = (org.TrialEndsAt.Value - nowUtc).TotalDays;
            trialDaysRemaining = delta <= 0 ? 0 : (int)Math.Ceiling(delta);
        }

        var effectiveOrderLimit = ComputeEffectiveOrderLimit(org.MaxOrdersPerMonth, org.QuotaGracePercent);
        var isOrderQuotaExceeded = org.MaxOrdersPerMonth.HasValue && ordersThisMonth >= org.MaxOrdersPerMonth.Value;
        var isOrderHardBlocked = org.QuotaHardStopEnabled && effectiveOrderLimit.HasValue && ordersThisMonth >= effectiveOrderLimit.Value;
        var isInOrderGrace = isOrderQuotaExceeded && !isOrderHardBlocked && effectiveOrderLimit.HasValue && ordersThisMonth < effectiveOrderLimit.Value;

        return new TenantUsageDto(
            org.PlanTier,
            org.Status,
            org.TrialEndsAt,
            isExpired,
            trialDaysRemaining,
            ordersThisMonth,
            org.MaxOrdersPerMonth,
            activeStaffCount,
            org.MaxStaffUsers,
            org.QuotaHardStopEnabled,
            org.QuotaGracePercent,
            org.TrialGraceDays,
            trialGraceEndsAt,
            isInTrialGrace,
            isTrialHardBlocked,
            effectiveOrderLimit,
            isInOrderGrace,
            isOrderQuotaExceeded,
            isOrderHardBlocked);
    }

    public Task<int> CountBillableOrdersThisMonthAsync(Guid organizationId, CancellationToken ct = default)
    {
        var (startUtc, endUtc) = IstDateHelper.GetCurrentMonthBoundariesUtc();
        var pendingCutoffUtc = DateTime.UtcNow.Subtract(PendingReservationWindow);

        return _db.Orders
            .AsNoTracking()
            .CountAsync(o =>
                o.OrganizationId == organizationId &&
                !o.IsDeleted &&
                o.CreatedAt >= startUtc &&
                o.CreatedAt < endUtc &&
                o.Status != OrderStatus.Refunded &&
                o.Status != OrderStatus.Cancelled &&
                o.PaymentStatus != PaymentStatus.Failed &&
                (o.Status != OrderStatus.Pending || o.CreatedAt >= pendingCutoffUtc), ct);
    }

    private Task<int> CountActiveStaffAsync(Guid organizationId, CancellationToken ct)
    {
        return _db.UserOrganizationRoles
            .AsNoTracking()
            .CountAsync(m =>
                m.OrganizationId == organizationId &&
                !m.IsDeleted &&
                m.IsActive &&
                !m.User.IsDeleted &&
                m.User.IsActive, ct);
    }

    public static int? ComputeEffectiveOrderLimit(int? maxOrdersPerMonth, int quotaGracePercent)
    {
        if (!maxOrdersPerMonth.HasValue) return null;
        var clampedGrace = Math.Clamp(quotaGracePercent, 0, 100);
        return (int)Math.Floor(maxOrdersPerMonth.Value * (1m + clampedGrace / 100m));
    }

    public static DateTime? ComputeTrialGraceEndsAt(OrganizationStatus status, DateTime? trialEndsAt, int trialGraceDays)
    {
        if (status != OrganizationStatus.Trial || !trialEndsAt.HasValue) return null;
        var clampedDays = Math.Clamp(trialGraceDays, 0, 30);
        return trialEndsAt.Value.AddDays(clampedDays);
    }

    public static bool IsTrialExpired(OrganizationStatus status, DateTime? trialEndsAt, DateTime? nowUtc = null) =>
        status == OrganizationStatus.Trial && trialEndsAt.HasValue && trialEndsAt.Value < (nowUtc ?? DateTime.UtcNow);

    public static bool IsInTrialGracePeriod(OrganizationStatus status, DateTime? trialEndsAt, int trialGraceDays, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        if (!IsTrialExpired(status, trialEndsAt, now)) return false;
        var graceEnd = ComputeTrialGraceEndsAt(status, trialEndsAt, trialGraceDays);
        return graceEnd.HasValue && now <= graceEnd.Value;
    }

    public static bool IsTrialHardBlocked(OrganizationStatus status, DateTime? trialEndsAt, int trialGraceDays, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        if (!IsTrialExpired(status, trialEndsAt, now)) return false;
        var graceEnd = ComputeTrialGraceEndsAt(status, trialEndsAt, trialGraceDays);
        return graceEnd.HasValue && now > graceEnd.Value;
    }
}
