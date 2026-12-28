using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizinePublic.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizinePublic.Api.Features.AuthorArticle;

[Authorize(Policy = MagizineClaims.AuthorDeskPolicy)]
[ApiController]
[Route("api/public/author/article")]
public sealed class AuthorArticleController : ControllerBase
{
    private readonly AuthorArticleService _authorArticleService;
    private readonly ICurrentAuthor _currentAuthor;

    public AuthorArticleController(
        AuthorArticleService authorArticleService,
        ICurrentAuthor currentAuthor)
    {
        _authorArticleService = authorArticleService;
        _currentAuthor = currentAuthor;
    }

    [HttpPost("Detail")]
    public async Task<IActionResult> GetMyArticleById([FromBody] RequestArticleDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorArticleService.GetMyArticleByIdAsync(_currentAuthor.AuthorId, reqModel, ct);
        return Ok(result);
    }

    [HttpPost("List")]
    public async Task<IActionResult> GetMyArticles([FromBody] RequestArticleListReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorArticleService.GetMyArticlesAsync(_currentAuthor.AuthorId, reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Create")]
    [RequestSizeLimit(FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    public async Task<IActionResult> Create([FromForm] CreateRequestArticleReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorArticleService.CreateArticleAsync(_currentAuthor.AuthorId, reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Update")]
    [RequestSizeLimit(FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    public async Task<IActionResult> Update([FromForm] UpdateRequestArticleReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorArticleService.UpdateArticleAsync(_currentAuthor.AuthorId, reqModel, ct);
        return Ok(result);
    }

    [HttpPost("SubmitForReview")]
    public async Task<IActionResult> SubmitForReview([FromBody] RequestArticleDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorArticleService.SubmitForReviewAsync(_currentAuthor.AuthorId, reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Delete")]
    public async Task<IActionResult> Delete([FromBody] RequestArticleDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorArticleService.DeleteMyArticleAsync(_currentAuthor.AuthorId, reqModel, ct);
        return Ok(result);
    }
}
