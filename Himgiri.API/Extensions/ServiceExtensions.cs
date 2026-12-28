using System.Text;
using FluentValidation;
using FluentValidation.AspNetCore;
using Hangfire;
using Hangfire.PostgreSql;
using Mapster;
using Himgiri.Core.Interfaces.Repositories;
using Himgiri.Core.Interfaces.Services;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Data.Transactions;
using Himgiri.Infrastructure.Services;
using Himgiri.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Himgiri.Core.Models;

namespace Himgiri.API.Extensions;

public static class ServiceExtensions
{
    public static IServiceCollection AddDatabase(this IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<TenantConnectionInterceptor>();
        services.AddMemoryCache();
        services.AddScoped<ITenantResolverService, TenantResolverService>();

        services.AddDbContext<HimgiriDbContext>((sp, options) =>
        {
            options.UseNpgsql(config.GetConnectionString("DefaultConnection"));
            options.AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>());
        });
        return services;
    }

    public static IServiceCollection AddJwtAuth(this IServiceCollection services, IConfiguration config)
    {
        var key = config["Jwt:Key"] ?? throw new InvalidOperationException("JWT Key missing in config.");

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = config["Jwt:Issuer"],
                    ValidAudience = config["Jwt:Audience"],
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
                };

                options.Events = new JwtBearerEvents
                {
                    OnAuthenticationFailed = context =>
                    {
                        var logger = context.HttpContext.RequestServices
                            .GetRequiredService<ILoggerFactory>()
                            .CreateLogger("Himgiri.API.Auth");
                        logger.LogWarning(context.Exception, "JWT authentication failed");
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy("PlatformSuperAdmin", policy => policy.RequireClaim("is_platform_admin", "true"));
            options.AddPolicy("SuperAdmin", policy => policy.RequireRole("SuperAdmin"));
            options.AddPolicy("InventoryOrAdmin", policy => policy.RequireRole("SuperAdmin", "InventoryManager"));
            options.AddPolicy("OrderOrAdmin", policy => policy.RequireRole("SuperAdmin", "OrderManager"));
            options.AddPolicy("AnyAdmin", policy => policy.RequireRole("SuperAdmin", "InventoryManager", "OrderManager"));
        });

        return services;
    }

    public static IServiceCollection AddSwagger(this IServiceCollection services)
    {
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = $"{Himgiri.Core.Constants.TenantConstants.DefaultPlatformAppName} API",
                Version = "v1",
                Description = $"Multi-tenant {Himgiri.Core.Constants.TenantConstants.DefaultPlatformTagline} API"
            });

            // Auto-handle the Bearer prefix
            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "JWT Authorization header using the Bearer scheme. Just paste your token below.",
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            });

            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                    },
                    Array.Empty<string>()
                }
            });
        });

        return services;
    }

    public static IServiceCollection AddAppServices(this IServiceCollection services, IConfiguration config)
    {
        // FluentValidation
        services.AddFluentValidationAutoValidation();
        services.AddValidatorsFromAssemblyContaining<Himgiri.Core.Entities.BaseEntity>();

        // Standardize ASP.NET Core Model Validation errors into JsonModel format
        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = actionContext =>
            {
                var firstError = actionContext.ModelState
                    .Where(e => e.Value?.Errors.Count > 0)
                    .Select(e => e.Value!.Errors.First().ErrorMessage)
                    .FirstOrDefault(msg => !string.IsNullOrWhiteSpace(msg))
                    ?? "One or more validation errors occurred.";

                var traceId = actionContext.HttpContext.TraceIdentifier;
                var response = JsonModel<object>.Error(firstError, 400, traceId);
                return new BadRequestObjectResult(response);
            };
        });

        // Mapster
        services.AddMapster();

        // Hangfire
        services.AddHangfire(h => h
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(config.GetConnectionString("DefaultConnection"))));
        services.AddHangfireServer();

        // Repositories
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IApiErrorLogRepository, ApiErrorLogRepository>();
        services.AddScoped<IItemRepository, ItemRepository>();
        services.AddScoped<IGradeRepository, GradeRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IGstRateRepository, GstRateRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<ISchoolKitRepository, SchoolKitRepository>();
        services.AddScoped<IStateRepository, StateRepository>();
        
        // Services
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ICsvService, CsvService>();
        services.AddScoped<IExcelService, ExcelService>();
        services.AddScoped<IItemService, ItemService>();
        services.AddScoped<IGradeService, GradeService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IGstRateService, GstRateService>();
        services.AddScoped<IStockService, StockService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<ISchoolKitService, SchoolKitService>();
        services.AddScoped<IStateService, StateService>();
        services.AddScoped<ITaxService, TaxService>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IStaffService, StaffService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddScoped<IOrderNotificationService, OrderNotificationService>();
        services.AddScoped<IPaymentConfigResolver, PaymentConfigResolver>();
        services.AddScoped<ITenantOnboardingService, TenantOnboardingService>();
        services.AddScoped<ITenantSettingsService, TenantSettingsService>();
        services.AddScoped<IPlatformSettingsService, PlatformSettingsService>();
        services.AddScoped<IPlatformOperationsService, PlatformOperationsService>();
        services.AddScoped<ITenantQuotaService, TenantQuotaService>();
        services.AddScoped<ITenantQuotaAlertJob, TenantQuotaAlertJob>();
        services.AddScoped<IPlatformTenantService, PlatformTenantService>();
        services.AddScoped<IEmailSettingsService, EmailSettingsService>();
        services.AddScoped<IVendorSettingsService, VendorSettingsService>();
        services.AddScoped<IPaymentService, PaymentService>();

        // Register Jodo HTTP client and Payment Gateway
        services.AddHttpClient<IPaymentGateway, JodoGatewayService>();

        // Typed HttpClient (not AddScoped) — WhatsAppService previously fell back to `new HttpClient()`
        // on every construction since nothing supplied one; being Scoped, that meant a brand-new,
        // unpooled HttpClient per background job (every order confirmation/dispatch/cancellation).
        services.AddHttpClient<IWhatsAppService, WhatsAppService>();
        
        // Phase 2+ services registered here as built
        return services;
    }
}
