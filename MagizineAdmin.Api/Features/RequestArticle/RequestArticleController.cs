using Magizine.Shared.JsonResources;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.RequestArticle;

[Authorize(Policy = MagizineClaims.StaffPolicy)]
[ApiController]
[Route("api/admin/requestarticle")]
public sealed class RequestArticleController : ControllerBase
{
    private readonly RequestArticleService _requestArticleService;

    public RequestArticleController(RequestArticleService requestArticleService)
    {
        _requestArticleService = requestArticleService;
    }

    [HttpPost("List")]
    public async Task<IActionResult> GetList([FromBody] RequestArticleListReqModel reqModel, CancellationToken ct)
    {
        var result = await _requestArticleService.GetRequestArticleList(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Detail")]
    public async Task<IActionResult> GetDetail([FromBody] RequestArticleDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _requestArticleService.GetRequestArticleById(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Review")]
    public async Task<IActionResult> ReviewRequest([FromBody] ReviewRequestArticleReqModel reqModel, CancellationToken ct)
    {
        var result = await _requestArticleService.ReviewRequestArticle(reqModel, ct);
        if (result.IsError && result.RespCode == JsonResource.Conflict)
        {
            return StatusCode(StatusCodes.Status409Conflict, result);
        }

        return Ok(result);
    }

    [HttpPost("Pitches")]
    public async Task<IActionResult> Pitches([FromBody] WritingPitchesReqModel? reqModel, CancellationToken ct)
    {
        var result = await _requestArticleService.ListWritingAccountsAsync(reqModel ?? new WritingPitchesReqModel(), ct);
        return Ok(result);
    }

    [HttpPost("OpenWriting")]
    public async Task<IActionResult> OpenWriting([FromBody] OpenWritingReqModel reqModel, CancellationToken ct)
    {
        var result = await _requestArticleService.ResolveWritingAsync(reqModel, ct);
        if (result.IsError && result.RespCode == JsonResource.Conflict)
        {
            return StatusCode(StatusCodes.Status409Conflict, result);
        }

        return Ok(result);
    }
}
