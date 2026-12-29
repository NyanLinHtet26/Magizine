using Magizine.DataBase;
using Magizine.DataBase.Paging;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Notification;

public sealed class NotificationService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<NotificationService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private IQueryable<Magizine.DataBase.Models.TblNotification> StaffNotificationsFor(string adminId) =>
        _db.TblNotifications.Where(n =>
            n.RecipientAdminId == adminId
            || (n.RecipientAdminId == null && n.RecipientAuthorId == null));

    public async Task<Result<PagedResult<StaffNotificationResModel>>> ListAsync(
        string adminId,
        NotificationListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);
            var query = StaffNotificationsFor(adminId)
                .AsNoTracking()
                .OrderByDescending(n => n.CreatedAt)
                .ThenByDescending(n => n.NotificationId);

            var paged = await query.ToPagedResultAsync(
                n => new StaffNotificationResModel
                {
                    NotificationId = n.NotificationId,
                    Title = n.Title,
                    Message = n.Message,
                    Type = n.Type,
                    IsRead = n.IsRead,
                    RelatedEntityType = n.RelatedEntityType,
                    RelatedEntityId = n.RelatedEntityId,
                    CreatedAt = n.CreatedAt
                },
                pageReq,
                ct);

            return Result<PagedResult<StaffNotificationResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<StaffNotificationResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing notifications for admin '{AdminId}'", adminId));
        }
    }

    public async Task<Result<int>> UnreadCountAsync(string adminId, CancellationToken ct = default)
    {
        try
        {
            var count = await StaffNotificationsFor(adminId)
                .AsNoTracking()
                .CountAsync(n => !n.IsRead, ct);

            return Result<int>.Success(count);
        }
        catch (Exception ex)
        {
            return Result<int>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error counting unread notifications for admin '{AdminId}'", adminId));
        }
    }

    public async Task<Result<bool>> MarkReadAsync(
        string adminId,
        string notificationId,
        CancellationToken ct = default)
    {
        try
        {
            var item = await StaffNotificationsFor(adminId)
                .FirstOrDefaultAsync(n => n.NotificationId == notificationId, ct);

            if (item is null)
            {
                return Result<bool>.Error(
                    JsonResource.NotExist,
                    "Notification not found.");
            }

            if (!item.IsRead)
            {
                var now = _timeProvider.GetUtcNow();
                item.IsRead = true;
                item.ReadAt = now;
                item.UpdatedAt = now;
                await _db.SaveChangesAsync(ct);
            }

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error marking notification '{NotificationId}' read", notificationId));
        }
    }

    public async Task<Result<bool>> MarkAllReadAsync(string adminId, CancellationToken ct = default)
    {
        try
        {
            var unread = await StaffNotificationsFor(adminId)
                .Where(n => !n.IsRead)
                .ToListAsync(ct);

            if (unread.Count > 0)
            {
                var now = _timeProvider.GetUtcNow();
                foreach (var item in unread)
                {
                    item.IsRead = true;
                    item.ReadAt = now;
                    item.UpdatedAt = now;
                }

                await _db.SaveChangesAsync(ct);
            }

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error marking all notifications read for admin '{AdminId}'", adminId));
        }
    }
}
