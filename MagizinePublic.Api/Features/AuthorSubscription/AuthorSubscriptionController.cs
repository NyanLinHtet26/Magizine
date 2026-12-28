using Magizine.Shared.Models.Reader;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizinePublic.Api.Features.AuthorSubscription;

[Authorize(Policy = MagizineClaims.ReaderPolicy)]
[ApiController]
[Route("api/public/author-subscription")]
public sealed class AuthorSubscriptionController : ControllerBase
{
    private readonly AuthorSubscriptionService _authorSubscriptionService;

    public AuthorSubscriptionController(AuthorSubscriptionService authorSubscriptionService)
    {
        _authorSubscriptionService = authorSubscriptionService;
    }

    private string CurrentReaderId =>
        User.FindFirst(MagizineClaims.Subject)?.Value ?? string.Empty;

    [HttpPost("list")]
    public async Task<IActionResult> List([FromBody] AuthorSubscriptionListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _authorSubscriptionService.ListAsync(
            CurrentReaderId,
            reqModel ?? new AuthorSubscriptionListReqModel(),
            ct);
        return Ok(result);
    }

    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe([FromBody] AuthorSubscriptionReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorSubscriptionService.SubscribeAsync(
            CurrentReaderId,
            reqModel.AuthorId,
            ct);
        return Ok(result);
    }

    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe([FromBody] AuthorSubscriptionReqModel reqModel, CancellationToken ct)
    {
        var result = await _authorSubscriptionService.UnsubscribeAsync(
            CurrentReaderId,
            reqModel.AuthorId,
            ct);
        return Ok(result);
    }
}
