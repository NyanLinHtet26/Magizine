using Magizine.Shared.Models;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MagizinePublic.Api.Features.Article;

[AllowAnonymous]
[ApiController]
[Route("api/public/article")]
public sealed class ArticleController : ControllerBase
{
    private readonly ArticleService _articleService;

    public ArticleController(ArticleService articleService)
    {
        _articleService = articleService;
    }

    [HttpGet("list")]
    public async Task<ActionResult<Result<PagedResult<ArticleCardResModel>>>> GetList([FromQuery] ArticleListReqModel reqModel, CancellationToken ct)
    {
        var result = await _articleService.GetPublishedArticlesAsync(reqModel, ct);
        return Ok(result);
    }

    [HttpGet("trending")]
    public async Task<ActionResult<Result<ArticleCardResModel?>>> GetTrending(CancellationToken ct)
    {
        var result = await _articleService.GetTrendingArticleAsync(ct);
        return Ok(result);
    }

    [HttpGet("{slug}")]
    public async Task<ActionResult<Result<ArticleResModel>>> GetBySlug([FromRoute] string slug, CancellationToken ct)
    {
        var result = await _articleService.GetPublishedArticleBySlugAsync(slug, ct);
        return Ok(result);
    }

    [EnableRateLimiting("article-view")]
    [HttpPost("{slug}/view")]
    public async Task<ActionResult<Result<bool>>> RecordView([FromRoute] string slug, CancellationToken ct)
    {
        var result = await _articleService.RecordViewAsync(slug, ct);
        return Ok(result);
    }
}
