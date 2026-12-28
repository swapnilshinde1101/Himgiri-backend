namespace Himgiri.Core.Interfaces.Services;

public interface ITenantQuotaAlertJob
{
    /// <summary>
    /// Scans active/trial organizations and sends idempotent lifecycle emails for
    /// 80%/100% monthly order quota thresholds and 7d/1d/expired trial stages.
    /// </summary>
    Task RunDailyAlertsAsync(CancellationToken ct = default);
}
