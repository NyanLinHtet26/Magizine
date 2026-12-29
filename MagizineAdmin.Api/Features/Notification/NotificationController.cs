using Magizine.Shared.Models.Office;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Notification;

[Authorize(Policy = MagizineClaims.StaffPolicy)]
[ApiController]
[Route("api/admin/notification")]
public sealed class NotificationController : ControllerBase
{
    private readonly NotificationService _notificationService;

    public NotificationController(NotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    private string CurrentAdminId => User.FindFirst(MagizineClaims.Subject)?.Value ?? string.Empty;

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] NotificationListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _notificationService.ListAsync(
            CurrentAdminId,
            reqModel ?? new NotificationListReqModel(),
            ct);
        return Ok(result);
    }

    [HttpPost("UnreadCount")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct)
    {
        var result = await _notificationService.UnreadCountAsync(CurrentAdminId, ct);
        return Ok(result);
    }

    [HttpPost("MarkRead")]
    public async Task<IActionResult> MarkRead([FromBody] NotificationIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _notificationService.MarkReadAsync(CurrentAdminId, reqModel.NotificationId, ct);
        return Ok(result);
    }

    [HttpPost("MarkAllRead")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var result = await _notificationService.MarkAllReadAsync(CurrentAdminId, ct);
        return Ok(result);
    }
}
