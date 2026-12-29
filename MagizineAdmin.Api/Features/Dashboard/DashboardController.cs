using Magizine.Shared.Models.Admin;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Dashboard;

[Authorize(Policy = MagizineClaims.StaffPolicy)]
[ApiController]
[Route("api/admin/dashboard")]
public sealed class DashboardController : ControllerBase
{
    private readonly DashboardService _dashboardService;

    public DashboardController(DashboardService dashboardService)
    {
        _dashboardService = dashboardService;
    }

    [HttpPost("Summary")]
    public async Task<IActionResult> Summary([FromBody] DashboardSummaryReqModel? reqModel, CancellationToken ct)
    {
        var result = await _dashboardService.GetSummaryAsync(reqModel ?? new DashboardSummaryReqModel(), ct);
        return Ok(result);
    }
}
