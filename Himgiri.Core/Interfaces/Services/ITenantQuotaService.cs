using Himgiri.Core.DTOs;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface ITenantQuotaService
{
    /// <summary>
    /// Enforces trial expiry and monthly order quota for the specified organization.
    /// Returns anonymous-safe 403 messages suitable for public storefront checkout.
    /// </summary>
    Task<JsonModel<bool>> EnsureCanCreateOrderAsync(Guid organizationId, CancellationToken ct = default);

    /// <summary>
    /// Enforces trial expiry and active staff seat quota for the specified organization.
    /// </summary>
    Task<JsonModel<bool>> EnsureCanAddStaffAsync(Guid organizationId, CancellationToken ct = default);

    /// <summary>
    /// Returns live monthly order usage, active staff count, and trial status for an organization.
    /// </summary>
    Task<TenantUsageDto?> GetTenantUsageAsync(Guid organizationId, CancellationToken ct = default);

    /// <summary>
    /// Counts billable orders created during the current IST calendar month
    /// (excludes deleted, refunded, and failed-payment orders).
    /// </summary>
    Task<int> CountBillableOrdersThisMonthAsync(Guid organizationId, CancellationToken ct = default);
}
