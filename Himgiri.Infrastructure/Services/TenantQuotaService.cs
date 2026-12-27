using Himgiri.Core.DTOs;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Centralizes tenant plan quota (MaxOrdersPerMonth, MaxStaffUsers) and TrialEndsAt enforcement.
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
            .Select(o => new { o.Status, o.TrialEndsAt, o.MaxOrdersPerMonth })
            .FirstOrDefaultAsync(ct);

        if (org is null)
            return JsonModel<bool>.Error("Store not found.", 404);

        if (org.Status == OrganizationStatus.Suspended)
        {
            return JsonModel<bool>.Error("This store is currently unavailable. Please contact the school administrator.", 403);
        }

        if (IsTrialExpired(org.Status, org.TrialEndsAt))
        {
            return JsonModel<bool>.Error("This store is currently unavailable. Please contact the school administrator.", 403);
        }

        if (org.MaxOrdersPerMonth.HasValue)
        {
            var ordersThisMonth = await CountBillableOrdersThisMonthAsync(organizationId, ct);
            if (ordersThisMonth >= org.MaxOrdersPerMonth.Value)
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
            .Select(o => new { o.Status, o.TrialEndsAt, o.MaxStaffUsers })
            .FirstOrDefaultAsync(ct);

        if (org is null)
            return JsonModel<bool>.Error("Organization not found.", 404);

        if (IsTrialExpired(org.Status, org.TrialEndsAt))
        {
            return JsonModel<bool>.Error("Your free trial has expired. Contact your platform administrator to activate your plan.", 403);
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
                o.MaxOrdersPerMonth,
                o.MaxStaffUsers
            })
            .FirstOrDefaultAsync(ct);

        if (org is null) return null;

        var ordersThisMonth = await CountBillableOrdersThisMonthAsync(organizationId, ct);
        var activeStaffCount = await CountActiveStaffAsync(organizationId, ct);
        var isExpired = IsTrialExpired(org.Status, org.TrialEndsAt);

        int? trialDaysRemaining = null;
        if (org.Status == OrganizationStatus.Trial && org.TrialEndsAt.HasValue)
        {
            var delta = (org.TrialEndsAt.Value - DateTime.UtcNow).TotalDays;
            trialDaysRemaining = delta <= 0 ? 0 : (int)Math.Ceiling(delta);
        }

        return new TenantUsageDto(
            org.PlanTier,
            org.Status,
            org.TrialEndsAt,
            isExpired,
            trialDaysRemaining,
            ordersThisMonth,
            org.MaxOrdersPerMonth,
            activeStaffCount,
            org.MaxStaffUsers);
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

    public static bool IsTrialExpired(OrganizationStatus status, DateTime? trialEndsAt) =>
        status == OrganizationStatus.Trial && trialEndsAt.HasValue && trialEndsAt.Value < DateTime.UtcNow;
}
