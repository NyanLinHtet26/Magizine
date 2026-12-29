using Magizine.Shared.Models.Office;
using Magizine.Shared.Security;
using MagizinePublic.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizinePublic.Api.Features.AuthorNotification;

[Authorize(Policy = MagizineClaims.AuthorDeskPolicy)]
[ApiController]
[Route("api/public/author/notification")]
public sealed class AuthorNotificationController : ControllerBase
{
    private readonly AuthorNotificationService _notificationService;
    private readonly ICurrentAuthor _currentAuthor;

    public AuthorNotificationController(
        AuthorNotificationService notificationService,
        ICurrentAuthor currentAuthor)
    {
        _notificationService = notificationService;
        _currentAuthor = currentAuthor;
    }

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] NotificationListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _notificationService.ListAsync(
            _currentAuthor.AuthorId,
            reqModel ?? new NotificationListReqModel(),
            ct);
        return Ok(result);
    }

    [HttpPost("UnreadCount")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct)
    {
        var result = await _notificationService.UnreadCountAsync(_currentAuthor.AuthorId, ct);
        return Ok(result);
    }

    [HttpPost("MarkRead")]
    public async Task<IActionResult> MarkRead([FromBody] NotificationIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _notificationService.MarkReadAsync(_currentAuthor.AuthorId, reqModel.NotificationId, ct);
        return Ok(result);
    }

    [HttpPost("MarkAllRead")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var result = await _notificationService.MarkAllReadAsync(_currentAuthor.AuthorId, ct);
        return Ok(result);
    }
}
