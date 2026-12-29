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

    [EnableRateLimiting("auth-strict")]
    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm([FromBody] NewsletterTokenReqModel reqModel, CancellationToken ct)
    {
        var result = await _newsletterService.ConfirmAsync(reqModel, ct);
        return Ok(result);
    }

    [EnableRateLimiting("auth-strict")]
    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe([FromBody] NewsletterTokenReqModel reqModel, CancellationToken ct)
    {
        var result = await _newsletterService.UnsubscribeAsync(reqModel, ct);
        return Ok(result);
    }
}
