using Magizine.DataBase;
using Magizine.DataBase.Paging;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Contact;

public sealed class ContactService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ContactService> _logger;

    public ContactService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<ContactService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<PagedResult<ContactMessageResModel>>> ListAsync(
        ContactListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);
            var query = _db.TblContactMessages.AsNoTracking().AsQueryable();

            if (req.IsRead.HasValue)
            {
                query = query.Where(m => m.IsRead == req.IsRead.Value);
            }

            var ordered = query
                .OrderByDescending(m => m.CreatedAt)
                .ThenByDescending(m => m.ContactMessageId);

            var paged = await ordered.ToPagedResultAsync(
                m => new ContactMessageResModel
                {
                    ContactMessageId = m.ContactMessageId,
                    SenderName = m.SenderName,
                    SenderEmail = m.SenderEmail,
                    Subject = m.Subject,
                    MessageBody = m.MessageBody,
                    IsRead = m.IsRead,
                    CreatedAt = m.CreatedAt
                },
                pageReq,
                ct);

            return Result<PagedResult<ContactMessageResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<ContactMessageResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing contact messages"));
        }
    }

    public async Task<Result<ContactMessageResModel>> GetDetailAsync(
        string contactMessageId,
        CancellationToken ct = default)
    {
        try
        {
            var message = await _db.TblContactMessages
                .AsNoTracking()
                .Where(m => m.ContactMessageId == contactMessageId)
                .Select(m => new ContactMessageResModel
                {
                    ContactMessageId = m.ContactMessageId,
                    SenderName = m.SenderName,
                    SenderEmail = m.SenderEmail,
                    Subject = m.Subject,
                    MessageBody = m.MessageBody,
                    IsRead = m.IsRead,
                    CreatedAt = m.CreatedAt
                })
                .FirstOrDefaultAsync(ct);

            if (message is null)
            {
                return Result<ContactMessageResModel>.Error(
                    JsonResource.NotExist,
                    "Contact message not found.");
            }

            return Result<ContactMessageResModel>.Success(message);
        }
        catch (Exception ex)
        {
            return Result<ContactMessageResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error retrieving contact message '{ContactMessageId}'", contactMessageId));
        }
    }

    public async Task<Result<bool>> MarkReadAsync(
        string adminId,
        string contactMessageId,
        CancellationToken ct = default)
    {
        try
        {
            var message = await _db.TblContactMessages
                .FirstOrDefaultAsync(m => m.ContactMessageId == contactMessageId, ct);

            if (message is null)
            {
                return Result<bool>.Error(
                    JsonResource.NotExist,
                    "Contact message not found.");
            }

            if (!message.IsRead)
            {
                var now = _timeProvider.GetUtcNow();
                message.IsRead = true;
                message.ReadAt = now;
                message.ReadByAdminId = string.IsNullOrWhiteSpace(adminId) ? null : adminId;
                message.UpdatedAt = now;
                await _db.SaveChangesAsync(ct);
            }

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error marking contact message '{ContactMessageId}' read", contactMessageId));
        }
    }

    public async Task<Result<bool>> DeleteAsync(
        string adminId,
        string contactMessageId,
        CancellationToken ct = default)
    {
        try
        {
            var message = await _db.TblContactMessages
                .FirstOrDefaultAsync(m => m.ContactMessageId == contactMessageId, ct);

            if (message is null)
            {
                return Result<bool>.Error(
                    JsonResource.NotExist,
                    "Contact message not found.");
            }

            var now = _timeProvider.GetUtcNow();
            message.IsDeleted = true;
            message.DeletedAt = now;
            message.DeletedByAdminId = string.IsNullOrWhiteSpace(adminId) ? null : adminId;
            message.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error deleting contact message '{ContactMessageId}'", contactMessageId));
        }
    }
}
