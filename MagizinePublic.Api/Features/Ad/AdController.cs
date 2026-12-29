using Magizine.Shared.Models.Office;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MagizinePublic.Api.Features.Ad;

[AllowAnonymous]
[ApiController]
[Route("api/public/ad")]
public sealed class AdController : ControllerBase
{
    private readonly AdService _adService;

    public AdController(AdService adService)
    {
        _adService = adService;
    }

    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PublicAdListReqModel reqModel, CancellationToken ct)
    {
        var result = await _adService.ListActiveAsync(reqModel, ct);
        return Ok(result);
    }

    [EnableRateLimiting("article-view")]
    [HttpPost("{adId}/impression")]
    public async Task<IActionResult> RecordImpression([FromRoute] string adId, CancellationToken ct)
    {
        var result = await _adService.RecordImpressionAsync(adId, ct);
        return Ok(result);
    }

    [EnableRateLimiting("article-view")]
    [HttpPost("{adId}/click")]
    public async Task<IActionResult> RecordClick([FromRoute] string adId, CancellationToken ct)
    {
        var result = await _adService.RecordClickAsync(adId, ct);
        return Ok(result);
    }
}
