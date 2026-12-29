using Magizine.Shared.Models.Office;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Newsletter;

[Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
[ApiController]
[Route("api/admin/newsletter")]
public sealed class NewsletterController : ControllerBase
{
    private readonly NewsletterService _newsletterService;

    public NewsletterController(NewsletterService newsletterService)
    {
        _newsletterService = newsletterService;
    }

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] NewsletterListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _newsletterService.ListAsync(reqModel ?? new NewsletterListReqModel(), ct);
        return Ok(result);
    }
}
