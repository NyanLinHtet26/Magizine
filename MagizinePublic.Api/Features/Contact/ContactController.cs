using Magizine.Shared.Models.Office;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MagizinePublic.Api.Features.Contact;

[AllowAnonymous]
[ApiController]
[Route("api/public/contact")]
public sealed class ContactController : ControllerBase
{
    private readonly ContactService _contactService;

    public ContactController(ContactService contactService)
    {
        _contactService = contactService;
    }

    [EnableRateLimiting("pitch-submit")]
    [HttpPost("submit")]
    public async Task<IActionResult> Submit([FromBody] PublicContactSubmitReqModel reqModel, CancellationToken ct)
    {
        var result = await _contactService.SubmitAsync(reqModel, ct);
        return Ok(result);
    }
}
