using Himgiri.API.Extensions;
using Himgiri.API.Middleware;
using Himgiri.Core.Models;
using Himgiri.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Serilog;
using System.Threading.RateLimiting;
using Hangfire;

var builder = WebApplication.CreateBuilder(args);

// ── Serilog Configuration ──
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        "Logs/himgiri-log-.txt",
        rollingInterval: RollingInterval.Day,
        fileSizeLimitBytes: 10_485_760,
        rollOnFileSizeLimit: true,
        retainedFileCountLimit: 14)
    .CreateLogger();

builder.Host.UseSerilog();

// ── Services ──
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddJwtAuth(builder.Configuration);
builder.Services.AddSwagger();
builder.Services.AddAppServices(builder.Configuration); // Pass config for Hangfire

// ── Data Protection (persisted in Postgres; encrypted at rest when X.509 certificate is configured) ──
builder.Services.AddTenantDataProtection(builder.Configuration, builder.Environment);

builder.Services.AddCors(options =>
{
    var allowedOrigins = (builder.Configuration["AllowedOrigins"] ?? "http://localhost:5173")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var baseDomain = builder.Configuration["Saas:BaseDomain"]?.Trim().ToLowerInvariant();

    options.AddPolicy("AllowFrontend", policy =>
    {
        policy
            .SetIsOriginAllowed(origin =>
            {
                if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
                if (allowedOrigins.Any(o => string.Equals(o, origin, StringComparison.OrdinalIgnoreCase))) return true;
                if (uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrWhiteSpace(baseDomain) &&
                    (string.Equals(uri.Host, baseDomain, StringComparison.OrdinalIgnoreCase) ||
                     uri.Host.EndsWith($".{baseDomain}", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
                return false;
            })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

static string BuildTenantRateLimitKey(HttpContext httpContext)
{
    var orgId = httpContext.Items["OrganizationId"]?.ToString()
                ?? httpContext.Request.Headers["X-Tenant-Slug"].FirstOrDefault()
                ?? "global";
    var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
    return $"{orgId}:{ip}";
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Without this, a rejected request gets an empty body, so the frontend can't extract any
    // message and falls back to a generic "Something went wrong" — misleading for what's
    // actually a transient, self-resolving "slow down" condition.
    options.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        }

        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            JsonModel<object>.Error("Too many requests. Please wait a moment and try again.", StatusCodes.Status429TooManyRequests),
            ct);
    };

    options.AddPolicy("AuthPolicy", httpContext =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            BuildTenantRateLimitKey(httpContext),
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("OrderCreationPolicy", httpContext =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            BuildTenantRateLimitKey(httpContext),
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("LookupPolicy", httpContext =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            BuildTenantRateLimitKey(httpContext),
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("PaymentInitiatePolicy", httpContext =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            BuildTenantRateLimitKey(httpContext),
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

var app = builder.Build();

// ── Auto-migrate on startup (dev only) ──
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<HimgiriDbContext>();
    db.Database.Migrate();
}

// ── Middleware pipeline ──
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", $"{Himgiri.Core.Constants.TenantConstants.DefaultPlatformAppName} API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseMiddleware<ExceptionMiddleware>();
app.UseMiddleware<ApiAuditLoggingMiddleware>();

app.UseSerilogRequestLogging(); // Structured request logging

app.UseCors("AllowFrontend");
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

// ── Hangfire Dashboard ──
app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = new[] { new HangfireAuthorizationFilter() } // We'll create this
});

RecurringJob.AddOrUpdate<Himgiri.Core.Interfaces.Services.IOrderService>(
    "cancel-stale-pending-orders",
    service => service.CancelStalePendingOrdersAsync(default),
    Cron.Daily
);

RecurringJob.AddOrUpdate<Himgiri.Core.Interfaces.Services.ITenantQuotaAlertJob>(
    "tenant-quota-trial-alerts",
    job => job.RunDailyAlertsAsync(default),
    Cron.Daily
);

app.MapControllers();

app.Run();
