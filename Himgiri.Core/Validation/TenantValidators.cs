using FluentValidation;
using Himgiri.Core.DTOs;

namespace Himgiri.Core.Validation;

public class CreateTenantRequestValidator : AbstractValidator<CreateTenantRequest>
{
    public CreateTenantRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Slug)
            .NotEmpty()
            .MaximumLength(63)
            .Matches(@"^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$")
            .WithMessage("Slug must be lowercase alphanumeric characters or hyphens.");
        RuleFor(x => x.AdminName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.AdminEmail).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.AdminPassword)
            .NotEmpty()
            .MinimumLength(8)
            .When(x => !x.ReuseExistingAdminUser)
            .WithMessage("Initial admin password must be at least 8 characters.");
        RuleFor(x => x.CustomDomain).MaximumLength(255).When(x => !string.IsNullOrWhiteSpace(x.CustomDomain));
        RuleFor(x => x.MaxOrdersPerMonth).GreaterThan(0).When(x => x.MaxOrdersPerMonth.HasValue);
        RuleFor(x => x.MaxStaffUsers).GreaterThan(0).When(x => x.MaxStaffUsers.HasValue);
        RuleFor(x => x.QuotaGracePercent).InclusiveBetween(0, 100);
        RuleFor(x => x.TrialGraceDays).InclusiveBetween(0, 30);
    }
}

public class UpdateTenantRequestValidator : AbstractValidator<UpdateTenantRequest>
{
    public UpdateTenantRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.PlanTier).NotEmpty().MaximumLength(50);
        RuleFor(x => x.CustomDomain).MaximumLength(255).When(x => !string.IsNullOrWhiteSpace(x.CustomDomain));
        RuleFor(x => x.MaxOrdersPerMonth).GreaterThan(0).When(x => x.MaxOrdersPerMonth.HasValue);
        RuleFor(x => x.MaxStaffUsers).GreaterThan(0).When(x => x.MaxStaffUsers.HasValue);
        RuleFor(x => x.QuotaGracePercent).InclusiveBetween(0, 100).When(x => x.QuotaGracePercent.HasValue);
        RuleFor(x => x.TrialGraceDays).InclusiveBetween(0, 30).When(x => x.TrialGraceDays.HasValue);
        RuleFor(x => x.Reason).MaximumLength(500).When(x => !string.IsNullOrWhiteSpace(x.Reason));
    }
}

public class UpdateBrandingSettingsRequestValidator : AbstractValidator<UpdateBrandingSettingsRequest>
{
    public UpdateBrandingSettingsRequestValidator()
    {
        RuleFor(x => x.StorefrontTitle).NotEmpty().MaximumLength(150);
        RuleFor(x => x.PrimaryColor).MaximumLength(20);
        RuleFor(x => x.SecondaryColor).MaximumLength(20);
        RuleFor(x => x.AccentColor).MaximumLength(20);
        RuleFor(x => x.LogoUrl).MaximumLength(500).When(x => !string.IsNullOrWhiteSpace(x.LogoUrl));
        RuleFor(x => x.FaviconUrl).MaximumLength(500).When(x => !string.IsNullOrWhiteSpace(x.FaviconUrl));
        RuleFor(x => x.SupportEmail).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.SupportEmail));
        RuleFor(x => x.SupportPhone).MaximumLength(30).When(x => !string.IsNullOrWhiteSpace(x.SupportPhone));
        RuleFor(x => x.FooterText).MaximumLength(500).When(x => !string.IsNullOrWhiteSpace(x.FooterText));
        RuleFor(x => x.InvoiceFooterNote).MaximumLength(500).When(x => !string.IsNullOrWhiteSpace(x.InvoiceFooterNote));
    }
}

public class UpdatePaymentSettingsRequestValidator : AbstractValidator<UpdatePaymentSettingsRequest>
{
    public UpdatePaymentSettingsRequestValidator()
    {
        RuleFor(x => x.Provider).NotEmpty().MaximumLength(50);
        RuleFor(x => x.BaseUrl).MaximumLength(255).When(x => !string.IsNullOrWhiteSpace(x.BaseUrl));
        RuleFor(x => x.SubMerchantId).MaximumLength(100).When(x => !string.IsNullOrWhiteSpace(x.SubMerchantId));
    }
}

public class UpdateWhatsAppSettingsRequestValidator : AbstractValidator<UpdateWhatsAppSettingsRequest>
{
    public UpdateWhatsAppSettingsRequestValidator()
    {
        RuleFor(x => x.Provider).NotEmpty().MaximumLength(50);
        RuleFor(x => x.ApiUrl).MaximumLength(255).When(x => !string.IsNullOrWhiteSpace(x.ApiUrl));
        RuleFor(x => x.PhoneNumberId).MaximumLength(100).When(x => !string.IsNullOrWhiteSpace(x.PhoneNumberId));
        RuleFor(x => x.SenderName).MaximumLength(100).When(x => !string.IsNullOrWhiteSpace(x.SenderName));
    }
}

public class UpdateEmailSettingsRequestValidator : AbstractValidator<UpdateEmailSettingsRequest>
{
    public UpdateEmailSettingsRequestValidator()
    {
        RuleFor(x => x.SmtpHost).NotEmpty().MaximumLength(255);
        RuleFor(x => x.SmtpPort).InclusiveBetween(1, 65535);
        RuleFor(x => x.SenderEmail).NotEmpty().EmailAddress().MaximumLength(255);
        RuleFor(x => x.SenderName).MaximumLength(255);
        RuleFor(x => x.SmtpUsername).MaximumLength(255).When(x => !string.IsNullOrWhiteSpace(x.SmtpUsername));
    }
}

public class UpdateVendorSettingsRequestValidator : AbstractValidator<UpdateVendorSettingsRequest>
{
    public UpdateVendorSettingsRequestValidator()
    {
        RuleFor(x => x.CompanyName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.InvoicePrefix).NotEmpty().MaximumLength(20);
        RuleFor(x => x.ContactEmail).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.ContactEmail));
        RuleFor(x => x.DefaultLowStockThreshold).GreaterThanOrEqualTo(0);
    }
}

public class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().WithMessage("Current password is required.");
        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128)
            .WithMessage("New password must be between 8 and 128 characters.");
        RuleFor(x => x.NewPassword)
            .NotEqual(x => x.CurrentPassword)
            .WithMessage("New password must be different from your current password.");
    }
}

public class UpdatePlatformSettingsRequestValidator : AbstractValidator<UpdatePlatformSettingsRequest>
{
    public UpdatePlatformSettingsRequestValidator()
    {
        RuleFor(x => x.AppName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Tagline).MaximumLength(200).When(x => !string.IsNullOrWhiteSpace(x.Tagline));
        RuleFor(x => x.PoweredByText).MaximumLength(100).When(x => !string.IsNullOrWhiteSpace(x.PoweredByText));
        RuleFor(x => x.SupportEmail).EmailAddress().MaximumLength(255).When(x => !string.IsNullOrWhiteSpace(x.SupportEmail));
        RuleFor(x => x.AlertEmail).EmailAddress().MaximumLength(255).When(x => !string.IsNullOrWhiteSpace(x.AlertEmail));
        RuleFor(x => x.LogoUrl)
            .MaximumLength(500)
            .Must(BeHttpOrHttpsUrl)
            .WithMessage("Logo URL must be a valid http:// or https:// URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.LogoUrl));
        RuleFor(x => x.FaviconUrl)
            .MaximumLength(500)
            .Must(BeHttpOrHttpsUrl)
            .WithMessage("Favicon URL must be a valid http:// or https:// URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.FaviconUrl));
    }

    private static bool BeHttpOrHttpsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}

public class PlatformResetPasswordRequestValidator : AbstractValidator<PlatformResetPasswordRequest>
{
    public PlatformResetPasswordRequestValidator()
    {
        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128)
            .WithMessage("New password must be between 8 and 128 characters.");
        RuleFor(x => x.Reason).MaximumLength(500).When(x => !string.IsNullOrWhiteSpace(x.Reason));
    }
}

public class CreatePlatformOperatorRequestValidator : AbstractValidator<CreatePlatformOperatorRequest>
{
    public CreatePlatformOperatorRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128)
            .WithMessage("Password must be between 8 and 128 characters.");
    }
}
