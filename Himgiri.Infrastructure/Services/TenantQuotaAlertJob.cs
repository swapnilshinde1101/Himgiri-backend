using System.Net;
using Himgiri.Core.Constants;
using Himgiri.Core.Enums;
using Himgiri.Core.Helpers;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Daily Hangfire job that sends idempotent platform lifecycle emails for monthly order quota
/// thresholds (80%, 100%) and trial expiry stages (7d, 1d, expired) via platform SMTP.
/// </summary>
public sealed class TenantQuotaAlertJob : ITenantQuotaAlertJob
{
    private readonly HimgiriDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantQuotaService _quotaService;
    private readonly IEmailService _emailService;
    private readonly IConfiguration _config;
    private readonly ILogger<TenantQuotaAlertJob> _logger;
    private readonly IPlatformSettingsService? _platformSettings;

    public TenantQuotaAlertJob(
        HimgiriDbContext db,
        ITenantContext tenantContext,
        ITenantQuotaService quotaService,
        IEmailService emailService,
        IConfiguration config,
        ILogger<TenantQuotaAlertJob> logger,
        IPlatformSettingsService? platformSettings = null)
    {
        _db = db;
        _tenantContext = tenantContext;
        _quotaService = quotaService;
        _emailService = emailService;
        _config = config;
        _logger = logger;
        _platformSettings = platformSettings;
    }

    public async Task RunDailyAlertsAsync(CancellationToken ct = default)
    {
        var monthKey = IstDateHelper.GetCurrentMonthKey();
        var nowUtc = DateTime.UtcNow;

        var appName = TenantConstants.DefaultPlatformAppName;
        string? settingsAlertEmail = null;
        if (_platformSettings != null)
        {
            var settings = (await _platformSettings.GetSettingsAsync(ct)).Data;
            if (settings != null)
            {
                if (!string.IsNullOrWhiteSpace(settings.AppName)) appName = settings.AppName;
                settingsAlertEmail = settings.AlertEmail;
            }
        }

        List<Guid> candidateIds;
        List<string> platformOpsEmails;

        using (_tenantContext.BeginPlatformScope())
        {
            candidateIds = await _db.Organizations
                .AsNoTracking()
                .Where(o =>
                    !o.IsDeleted &&
                    o.Status != OrganizationStatus.Suspended &&
                    (o.MaxOrdersPerMonth.HasValue || (o.Status == OrganizationStatus.Trial && o.TrialEndsAt.HasValue)))
                .Select(o => o.Id)
                .ToListAsync(ct);

            platformOpsEmails = await _db.AdminUsers
                .AsNoTracking()
                .Where(u => !u.IsDeleted && u.IsActive && u.IsPlatformSuperAdmin && !string.IsNullOrWhiteSpace(u.Email))
                .Select(u => u.Email)
                .ToListAsync(ct);

            if (!string.IsNullOrWhiteSpace(settingsAlertEmail))
            {
                platformOpsEmails.Add(settingsAlertEmail.Trim());
            }
            var configuredAlertEmail = _config["Platform:AlertEmail"];
            if (!string.IsNullOrWhiteSpace(configuredAlertEmail))
            {
                platformOpsEmails.Add(configuredAlertEmail.Trim());
            }
            platformOpsEmails = platformOpsEmails
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        foreach (var orgId in candidateIds)
        {
            try
            {
                await ProcessOrganizationAsync(orgId, monthKey, nowUtc, platformOpsEmails, appName, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process daily quota/trial alert for organization {OrganizationId}", orgId);
            }
        }
    }

    private async Task ProcessOrganizationAsync(
        Guid orgId,
        string monthKey,
        DateTime nowUtc,
        List<string> platformOpsEmails,
        string appName,
        CancellationToken ct)
    {
        using (_tenantContext.BeginPlatformScope())
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == orgId && !o.IsDeleted, ct);
            if (org == null || org.Status == OrganizationStatus.Suspended) return;

            var tenantAdminEmails = await _db.UserOrganizationRoles
                .AsNoTracking()
                .Where(m =>
                    m.OrganizationId == orgId &&
                    !m.IsDeleted &&
                    m.IsActive &&
                    m.Role == AdminRole.SuperAdmin &&
                    !m.User.IsDeleted &&
                    m.User.IsActive &&
                    !string.IsNullOrWhiteSpace(m.User.Email))
                .Select(m => m.User.Email)
                .ToListAsync(ct);

            var recipients = tenantAdminEmails
                .Concat(platformOpsEmails)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (recipients.Count == 0) return;

            var dirty = false;

            // 1. Monthly order quota alerts (80%, 100%)
            if (org.MaxOrdersPerMonth is > 0)
            {
                var ordersThisMonth = await _quotaService.CountBillableOrdersThisMonthAsync(orgId, ct);
                var usagePct = ordersThisMonth * 100m / org.MaxOrdersPerMonth.Value;
                var targetLevel = usagePct >= 100m ? 100 : usagePct >= 80m ? 80 : 0;
                var lastLevel = string.Equals(org.LastOrderQuotaAlertMonth, monthKey, StringComparison.Ordinal)
                    ? (org.LastOrderQuotaAlertLevel ?? 0)
                    : 0;

                if (targetLevel > lastLevel)
                {
                    var modeNote = org.QuotaHardStopEnabled
                        ? $"Hard-stop is enabled (grace allowance: {org.QuotaGracePercent}%)."
                        : "Soft-warning mode is active — storefront orders are still accepted.";
                    var safeName = WebUtility.HtmlEncode(org.Name);
                    var safeSlug = WebUtility.HtmlEncode(org.Slug);
                    var safeAppName = WebUtility.HtmlEncode(appName);
                    var subject = targetLevel >= 100
                        ? $"[{appName}] Action Needed: {org.Name} reached 100% monthly order quota"
                        : $"[{appName}] Quota Alert: {org.Name} reached {targetLevel}% monthly order quota";
                    var body = $@"
<div style='font-family:Segoe UI,Arial,sans-serif;max-width:600px;margin:0 auto;padding:20px;border:1px solid #e2e8f0;border-radius:8px;'>
  <h2 style='margin-top:0;color:#0f172a;'>Monthly Order Quota Alert ({targetLevel}%)</h2>
  <p><strong>{safeName}</strong> (<code>/s/{safeSlug}</code>) has used <strong>{ordersThisMonth} / {org.MaxOrdersPerMonth.Value}</strong> billable orders for <strong>{monthKey} (IST)</strong>.</p>
  <p style='color:#475569;font-size:14px;'>{WebUtility.HtmlEncode(modeNote)}</p>
  <p style='color:#94a3b8;font-size:12px;margin-top:20px;border-top:1px solid #e2e8f0;padding-top:12px;'>Sent by {safeAppName}</p>
</div>";

                    var sentAny = await SendViaPlatformSmtpAsync(recipients, subject, body, ct);
                    if (sentAny)
                    {
                        org.LastOrderQuotaAlertMonth = monthKey;
                        org.LastOrderQuotaAlertLevel = targetLevel;
                        dirty = true;
                    }
                }
            }

            // 2. Trial expiry stage alerts (7d, 1d, expired)
            if (org.Status == OrganizationStatus.Trial && org.TrialEndsAt.HasValue)
            {
                var deltaDays = (org.TrialEndsAt.Value - nowUtc).TotalDays;
                var targetStage = deltaDays <= 0 ? "expired" : deltaDays <= 1 ? "1d" : deltaDays <= 7 ? "7d" : null;

                if (targetStage != null && GetTrialStageRank(targetStage) > GetTrialStageRank(org.LastTrialAlertStage))
                {
                    var safeName = WebUtility.HtmlEncode(org.Name);
                    var safeSlug = WebUtility.HtmlEncode(org.Slug);
                    var graceEndsAt = TenantQuotaService.ComputeTrialGraceEndsAt(org.Status, org.TrialEndsAt, org.TrialGraceDays);
                    var istDate = org.TrialEndsAt.Value.AddHours(5.5).ToString("dd MMM yyyy");

                    var safeAppName = WebUtility.HtmlEncode(appName);
                    var subject = targetStage switch
                    {
                        "expired" => $"[{appName}] Trial Expired: {org.Name} free trial has ended",
                        "1d" => $"[{appName}] Urgent: {org.Name} free trial expires within 24 hours",
                        _ => $"[{appName}] Reminder: {org.Name} free trial expires on {istDate}"
                    };

                    var graceNote = org.TrialGraceDays > 0 && graceEndsAt.HasValue
                        ? $"Grace period ends on {graceEndsAt.Value.AddHours(5.5):dd MMM yyyy HH:mm} IST ({org.TrialGraceDays} day(s) after expiry)."
                        : "No grace period is configured; storefront checkout blocks immediately after expiry.";

                    var body = $@"
<div style='font-family:Segoe UI,Arial,sans-serif;max-width:600px;margin:0 auto;padding:20px;border:1px solid #e2e8f0;border-radius:8px;'>
  <h2 style='margin-top:0;color:#0f172a;'>Free Trial Status: {WebUtility.HtmlEncode(targetStage.ToUpperInvariant())}</h2>
  <p>The free trial for <strong>{safeName}</strong> (<code>/s/{safeSlug}</code>) {(targetStage == "expired" ? "expired on" : "ends on")} <strong>{istDate} (IST)</strong>.</p>
  <p style='color:#475569;font-size:14px;'>{WebUtility.HtmlEncode(graceNote)}</p>
  <p style='color:#94a3b8;font-size:12px;margin-top:20px;border-top:1px solid #e2e8f0;padding-top:12px;'>Sent by {safeAppName}</p>
</div>";

                    var sentAny = await SendViaPlatformSmtpAsync(recipients, subject, body, ct);
                    if (sentAny)
                    {
                        org.LastTrialAlertStage = targetStage;
                        dirty = true;
                    }
                }
            }

            if (dirty)
            {
                await _db.SaveChangesAsync(ct);
            }
        }
    }

    private async Task<bool> SendViaPlatformSmtpAsync(
        List<string> recipients,
        string subject,
        string htmlBody,
        CancellationToken ct)
    {
        var sentAny = false;
        // Lifecycle/billing alerts are sent from platform SMTP (DefaultOrganizationId),
        // never from a tenant's unconfigured SMTP settings.
        using (_tenantContext.BeginScope(TenantConstants.DefaultOrganizationId))
        {
            foreach (var email in recipients)
            {
                if (await _emailService.SendEmailAsync(email, subject, htmlBody, ct: ct))
                {
                    sentAny = true;
                }
            }
        }
        return sentAny;
    }

    public static int GetTrialStageRank(string? stage) => stage switch
    {
        "7d" => 1,
        "1d" => 2,
        "expired" => 3,
        _ => 0
    };
}
