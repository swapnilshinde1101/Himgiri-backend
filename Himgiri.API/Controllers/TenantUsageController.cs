using Himgiri.Core.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Himgiri.API.Controllers;

[Route("api/tenant")]
[Authorize]
public class TenantUsageController : BaseController
{
    private readonly ITenantQuotaService _quotaService;
    private readonly ITenantContext _tenantContext;

    public TenantUsageController(ITenantQuotaService quotaService, ITenantContext tenantContext)
    {
        _quotaService = quotaService;
        _tenantContext = tenantContext;
    }

    [HttpGet("usage")]
    public async Task<IActionResult> GetUsage(CancellationToken ct)
    {
        var usage = await _quotaService.GetTenantUsageAsync(_tenantContext.OrganizationId, ct);
        if (usage is null)
            return ErrorResponse("Organization not found.", 404);

        return OkResponse(usage);
    }
}
