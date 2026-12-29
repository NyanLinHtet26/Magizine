using Magizine.Shared.Models.Admin;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Activity;

[Authorize(Policy = MagizineClaims.StaffPolicy)]
[ApiController]
[Route("api/admin/activity")]
public sealed class ActivityController : ControllerBase
{
    private readonly ActivityService _activityService;

    public ActivityController(ActivityService activityService)
    {
        _activityService = activityService;
    }

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] StaffActivityListReqModel? reqModel, CancellationToken ct)
    {
        var adminId = User.FindFirst(MagizineClaims.Subject)?.Value ?? string.Empty;
        var role = User.FindFirst(MagizineClaims.Role)?.Value ?? MagizineClaims.EditorRole;
        var result = await _activityService.ListAsync(
            adminId,
            role,
            reqModel ?? new StaffActivityListReqModel(),
            ct);
        return Ok(result);
    }
}
