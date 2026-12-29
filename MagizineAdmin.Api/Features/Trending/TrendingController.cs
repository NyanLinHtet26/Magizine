using Magizine.Shared.Models.Office;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Trending;

[Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
[ApiController]
[Route("api/admin/trending")]
public sealed class TrendingController : ControllerBase
{
    private readonly TrendingService _trendingService;

    public TrendingController(TrendingService trendingService)
    {
        _trendingService = trendingService;
    }

    private string CurrentAdminId => User.FindFirst(MagizineClaims.Subject)?.Value ?? string.Empty;
    private string CurrentAdminName => User.FindFirst(MagizineClaims.UserName)?.Value ?? "Admin";
    private string CurrentAdminRole => User.FindFirst(MagizineClaims.Role)?.Value ?? MagizineClaims.AdminRole;

    [HttpPost("Detail")]
    public async Task<IActionResult> Detail(CancellationToken ct)
    {
        var result = await _trendingService.GetDetailAsync(ct);
        return Ok(result);
    }

    [HttpPost("Set")]
    public async Task<IActionResult> Set([FromBody] SetTrendingReqModel reqModel, CancellationToken ct)
    {
        var result = await _trendingService.SetAsync(
            CurrentAdminId,
            CurrentAdminName,
            CurrentAdminRole,
            reqModel,
            ct);
        return Ok(result);
    }

    [HttpPost("Clear")]
    public async Task<IActionResult> Clear(CancellationToken ct)
    {
        var result = await _trendingService.ClearAsync(
            CurrentAdminId,
            CurrentAdminName,
            CurrentAdminRole,
            ct);
        return Ok(result);
    }
}
