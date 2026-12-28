using Magizine.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizinePublic.Api.Features.RequestArticle;

[Authorize]
[ApiController]
[Route("api/public/requestarticle")]
public sealed class RequestArticleController : ControllerBase
{
    private readonly RequestArticleService _requestArticleService;

    public RequestArticleController(RequestArticleService requestArticleService)
    {
        _requestArticleService = requestArticleService;
    }

    [HttpPost("submit")]
    public async Task<ActionResult<Result<string>>> Submit([FromBody] SubmitPitchReqModel reqModel, CancellationToken ct)
    {
        var result = await _requestArticleService.SubmitPitchAsync(reqModel, ct);
        return Ok(result);
    }

    [HttpGet("mine")]
    public async Task<ActionResult<Result<List<MyPitchResModel>>>> Mine(CancellationToken ct)
    {
        var result = await _requestArticleService.ListMineAsync(ct);
        return Ok(result);
    }
}
