using Magizine.Shared.Models.Office;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MagizinePublic.Api.Features.Newsletter;

[AllowAnonymous]
[ApiController]
[Route("api/public/newsletter")]
public sealed class NewsletterController : ControllerBase
{
    private readonly NewsletterService _newsletterService;

    public NewsletterController(NewsletterService newsletterService)
    {
        _newsletterService = newsletterService;
    }

    [EnableRateLimiting("pitch-submit")]
    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe([FromBody] PublicNewsletterSubscribeReqModel reqModel, CancellationToken ct)
    {
        var result = await _newsletterService.SubscribeAsync(reqModel, ct);
        return Ok(result);
    }
}
