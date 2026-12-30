using Magizine.Shared.Models.Author;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Author;

[Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
[ApiController]
[Route("api/admin/author")]
public sealed class AuthorController : ControllerBase
{
    private readonly AuthorService _authorService;

    public AuthorController(AuthorService authorService)
    {
        _authorService = authorService;
    }

    [HttpPost("Detail")]
    public async Task<IActionResult> GetById([FromBody] AuthorDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.GetAuthorById(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("List")]
    public async Task<IActionResult> GetList([FromBody] AuthorListReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.GetAuthorList(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Create")]
    public async Task<IActionResult> Create([FromBody] CreateAuthorReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.CreateAuthor(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Update")]
    public async Task<IActionResult> Update([FromBody] UpdateAuthorReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.UpdateAuthor(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("ChangeStatus")]
    public async Task<IActionResult> ChangeStatus([FromBody] ChangeAuthorStatusReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.ChangeAuthorStatus(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("ReaderCandidates")]
    public async Task<IActionResult> ReaderCandidates([FromBody] ReaderCandidateListReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.ListReaderCandidatesAsync(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("LinkReader")]
    public async Task<IActionResult> LinkReader([FromBody] LinkAuthorReaderReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.LinkReaderAsync(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Delete")]
    public async Task<IActionResult> Delete([FromBody] AuthorDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorService.DeleteAuthor(reqModel, ct);
        return Ok(result);
    }
}
