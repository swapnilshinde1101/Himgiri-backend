using Hangfire.Dashboard;

namespace Himgiri.API.Middleware;

public class HangfireAuthorizationFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();
        var user = httpContext.User;

        if (user.Identity?.IsAuthenticated != true)
            return false;

        // Strictly restrict background job dashboard to Platform SuperAdmin
        // (tenant users must never inspect cross-tenant jobs).
        return string.Equals(
            user.FindFirst("is_platform_admin")?.Value,
            "true",
            StringComparison.OrdinalIgnoreCase);
    }
}
