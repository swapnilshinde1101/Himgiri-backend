using System.Text.RegularExpressions;
using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Core.Models;
using Himgiri.Core.Security;
using Himgiri.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Himgiri.Infrastructure.Services;

public sealed class EmailSettingsService : IEmailSettingsService
{
    private static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    private readonly HimgiriDbContext _db;
    private readonly IEmailService _emailService;
    private readonly IDataProtector _protector;

    public EmailSettingsService(
        HimgiriDbContext db,
        IEmailService emailService,
        IDataProtectionProvider dataProtectionProvider)
    {
        _db = db;
        _emailService = emailService;
        _protector = dataProtectionProvider.CreateProtector(DataProtectionPurposes.EmailSmtpPassword);
    }

    public async Task<JsonModel<EmailSettingsDto>> GetSettingsAsync(CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<EmailSettingsDto>.Error("Active organization context is required.");

        var config = await _db.EmailConfigurations.FirstOrDefaultAsync(c => !c.IsDeleted, ct);
        if (config == null)
        {
            var org = await _db.Organizations
                .Include(o => o.Branding)
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == _db.CurrentOrganizationId && !o.IsDeleted, ct);

            config = new EmailConfiguration
            {
                Id = Guid.NewGuid(),
                SmtpHost = "smtp.gmail.com",
                SmtpPort = 587,
                SenderEmail = org?.Branding?.SupportEmail ?? string.Empty,
                SenderName = org?.Branding?.StorefrontTitle ?? org?.Name ?? string.Empty,
                SmtpPassword = string.Empty,
                EnableSsl = true,
                IsConfigured = false,
                CreatedAt = DateTime.UtcNow
            };
            _db.EmailConfigurations.Add(config);
            await _db.SaveChangesAsync(ct);
        }

        return JsonModel<EmailSettingsDto>.Success(MapToDto(config));
    }

    public async Task<JsonModel<EmailSettingsDto>> UpdateSettingsAsync(UpdateEmailSettingsRequest request, CancellationToken ct = default)
    {
        if (_db.CurrentOrganizationId == Guid.Empty)
            return JsonModel<EmailSettingsDto>.Error("Active organization context is required.");

        if (request == null)
            return JsonModel<EmailSettingsDto>.Error("Invalid request body.");

        if (string.IsNullOrWhiteSpace(request.SmtpHost))
            return JsonModel<EmailSettingsDto>.Error("SMTP Host is required.");

        if (request.SmtpPort <= 0 || request.SmtpPort > 65535)
            return JsonModel<EmailSettingsDto>.Error("Valid SMTP Port (1-65535) is required.");

        if (string.IsNullOrWhiteSpace(request.SenderEmail))
            return JsonModel<EmailSettingsDto>.Error("Sender Email is required.");

        var config = await _db.EmailConfigurations.FirstOrDefaultAsync(c => !c.IsDeleted, ct);
        if (config == null)
        {
            config = new EmailConfiguration
            {
                Id = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow
            };
            _db.EmailConfigurations.Add(config);
        }

        config.SmtpHost = request.SmtpHost.Trim();
        config.SmtpPort = request.SmtpPort;
        config.SmtpUsername = string.IsNullOrWhiteSpace(request.SmtpUsername) ? null : request.SmtpUsername.Trim();
        config.SenderEmail = request.SenderEmail.Trim();
        config.SenderName = string.IsNullOrWhiteSpace(request.SenderName) ? request.SenderEmail.Trim() : request.SenderName.Trim();
        config.EnableSsl = request.EnableSsl;
        config.IsConfigured = request.IsConfigured;

        if (!string.IsNullOrWhiteSpace(request.SmtpPassword) && !request.SmtpPassword.Contains("•••"))
        {
            config.SmtpPassword = _protector.Protect(request.SmtpPassword.Trim());
        }

        if (string.IsNullOrWhiteSpace(config.SmtpPassword))
        {
            config.IsConfigured = false;
        }

        config.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return JsonModel<EmailSettingsDto>.Success(MapToDto(config), "Email settings saved successfully.");
    }

    public async Task<JsonModel<object>> TestConnectionAsync(TestEmailRequest request, CancellationToken ct = default)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.ToEmail))
            return JsonModel<object>.Error("Recipient email address is required for test.");

        if (!EmailRegex.IsMatch(request.ToEmail.Trim()))
            return JsonModel<object>.Error("Please provide a valid recipient email address.");

        var (success, message) = await _emailService.SendTestEmailAsync(
            request.ToEmail.Trim(),
            request.SmtpHost,
            request.SmtpPort,
            request.SenderEmail,
            request.SenderName,
            request.SmtpPassword,
            request.EnableSsl,
            request.SmtpUsername,
            ct);

        if (!success)
            return JsonModel<object>.Error(message);

        return JsonModel<object>.Success(new { success = true, message }, message);
    }

    private static EmailSettingsDto MapToDto(EmailConfiguration config) => new(
        config.Id,
        config.SmtpHost,
        config.SmtpPort,
        config.SmtpUsername,
        config.SenderEmail,
        config.SenderName,
        config.EnableSsl,
        config.IsConfigured,
        !string.IsNullOrWhiteSpace(config.SmtpPassword)
    );
}
