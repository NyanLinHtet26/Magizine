using Magizine.Shared.Models.Author;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizinePublic.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizinePublic.Api.Features.Author;

[ApiController]
[Route("api/public/author")]
public sealed class AuthorProfileController : ControllerBase
{
    private readonly AuthorProfileService _authorProfileService;
    private readonly ICurrentAuthor _currentAuthor;

    public AuthorProfileController(
        AuthorProfileService authorProfileService,
        ICurrentAuthor currentAuthor)
    {
        _authorProfileService = authorProfileService;
        _currentAuthor = currentAuthor;
    }

    [AllowAnonymous]
    [HttpGet("{slug}")]
    public async Task<IActionResult> GetPublicBySlug([FromRoute] string slug, CancellationToken ct)
    {
        var callerReaderId = User.FindFirst(MagizineClaims.Subject)?.Value;
        var result = await _authorProfileService.GetPublicBySlugAsync(slug, callerReaderId, ct);
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.AuthorDeskPolicy)]
    [HttpPost("profile/Detail")]
    public async Task<IActionResult> GetOwnProfile(CancellationToken ct)
    {
        var result = await _authorProfileService.GetOwnProfileAsync(_currentAuthor.AuthorId, ct);
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.AuthorDeskPolicy)]
    [HttpPost("profile/Update")]
    [RequestSizeLimit(FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    public async Task<IActionResult> UpdateOwnProfile([FromForm] UpdateAuthorDeskProfileReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorProfileService.UpdateOwnProfileAsync(_currentAuthor.AuthorId, reqModel, ct);
        return Ok(result);
    }
}
