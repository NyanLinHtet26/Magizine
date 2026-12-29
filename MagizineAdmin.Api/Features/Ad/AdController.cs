using Magizine.Shared.Models.Office;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Ad;

[Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
[ApiController]
[Route("api/admin/ad")]
public sealed class AdController : ControllerBase
{
    private readonly AdService _adService;

    public AdController(AdService adService)
    {
        _adService = adService;
    }

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] AdListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _adService.ListAsync(reqModel ?? new AdListReqModel(), ct);
        return Ok(result);
    }

    [HttpPost("Create")]
    public async Task<IActionResult> Create([FromBody] CreateAdReqModel reqModel, CancellationToken ct)
    {
        var result = await _adService.CreateAsync(reqModel, ct);
        return Ok(result);
    }
}
