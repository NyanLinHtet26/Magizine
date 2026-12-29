using Magizine.Shared.Models.Office;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Contact;

[Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
[ApiController]
[Route("api/admin/contact")]
public sealed class ContactController : ControllerBase
{
    private readonly ContactService _contactService;

    public ContactController(ContactService contactService)
    {
        _contactService = contactService;
    }

    private string CurrentAdminId => User.FindFirst(MagizineClaims.Subject)?.Value ?? string.Empty;

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] ContactListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _contactService.ListAsync(reqModel ?? new ContactListReqModel(), ct);
        return Ok(result);
    }

    [HttpPost("Detail")]
    public async Task<IActionResult> Detail([FromBody] ContactIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _contactService.GetDetailAsync(reqModel.ContactMessageId, ct);
        return Ok(result);
    }

    [HttpPost("MarkRead")]
    public async Task<IActionResult> MarkRead([FromBody] ContactIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _contactService.MarkReadAsync(CurrentAdminId, reqModel.ContactMessageId, ct);
        return Ok(result);
    }

    [HttpPost("Delete")]
    public async Task<IActionResult> Delete([FromBody] ContactIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _contactService.DeleteAsync(CurrentAdminId, reqModel.ContactMessageId, ct);
        return Ok(result);
    }
}
