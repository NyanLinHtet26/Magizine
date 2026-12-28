using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Paging;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.Reader;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.AuthorSubscription;

public sealed class AuthorSubscriptionService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AuthorSubscriptionService> _logger;

    public AuthorSubscriptionService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<AuthorSubscriptionService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<PagedResult<FollowedAuthorResModel>>> ListAsync(
        string readerId,
        AuthorSubscriptionListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<PagedResult<FollowedAuthorResModel>>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to view followed authors.");
            }

            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            var query = _db.TblReaderAuthorSubscriptions
                .AsNoTracking()
                .Where(s => s.ReaderId == readerId && s.Author.IsApproved && s.Author.IsActive)
                .OrderByDescending(s => s.CreatedAt)
                .ThenByDescending(s => s.ReaderAuthorSubscriptionId);

            var paged = await query.ToPagedResultAsync(
                s => new FollowedAuthorResModel
                {
                    AuthorId = s.AuthorId,
                    FirstName = s.Author.FirstName,
                    LastName = s.Author.LastName,
                    Slug = s.Author.Slug,
                    PhotoUrl = s.Author.PhotoUrl,
                    Bio = s.Author.Bio,
                    SubscribedAt = s.CreatedAt
                },
                pageReq,
                ct);

            return Result<PagedResult<FollowedAuthorResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<FollowedAuthorResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing followed authors for reader '{ReaderId}'", readerId));
        }
    }

    public async Task<Result<AuthorSubscriptionResModel>> SubscribeAsync(
        string readerId,
        string authorId,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<AuthorSubscriptionResModel>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to follow an author.");
            }

            var authorExists = await _db.TblAuthors
                .AsNoTracking()
                .AnyAsync(a => a.AuthorId == authorId && a.IsApproved && a.IsActive, ct);

            if (!authorExists)
            {
                return Result<AuthorSubscriptionResModel>.Error(
                    JsonResource.Validation,
                    "Author not found or not available to follow.");
            }

            var alreadySubscribed = await _db.TblReaderAuthorSubscriptions
                .AsNoTracking()
                .AnyAsync(s => s.ReaderId == readerId && s.AuthorId == authorId, ct);

            if (!alreadySubscribed)
            {
                var subscription = new TblReaderAuthorSubscription
                {
                    ReaderAuthorSubscriptionId = Ulid.NewUlid().ToString(),
                    ReaderId = readerId,
                    AuthorId = authorId,
                    CreatedAt = _timeProvider.GetUtcNow()
                };

                _db.TblReaderAuthorSubscriptions.Add(subscription);
                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex))
                {
                    _db.Entry(subscription).State = EntityState.Detached;
                }
            }

            var count = await _db.TblReaderAuthorSubscriptions
                .CountAsync(s => s.AuthorId == authorId, ct);

            return Result<AuthorSubscriptionResModel>.Success(new AuthorSubscriptionResModel
            {
                AuthorId = authorId,
                IsSubscribed = true,
                SubscriberCount = count,
                Message = "Subscribed to author successfully."
            });
        }
        catch (Exception ex)
        {
            return Result<AuthorSubscriptionResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error subscribing reader '{ReaderId}' to author '{AuthorId}'", readerId, authorId));
        }
    }

    public async Task<Result<AuthorSubscriptionResModel>> UnsubscribeAsync(
        string readerId,
        string authorId,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<AuthorSubscriptionResModel>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to unfollow an author.");
            }

            var existing = await _db.TblReaderAuthorSubscriptions
                .FirstOrDefaultAsync(s => s.ReaderId == readerId && s.AuthorId == authorId, ct);

            if (existing is not null)
            {
                _db.TblReaderAuthorSubscriptions.Remove(existing);
                await _db.SaveChangesAsync(ct);
            }

            var count = await _db.TblReaderAuthorSubscriptions
                .CountAsync(s => s.AuthorId == authorId, ct);

            return Result<AuthorSubscriptionResModel>.Success(new AuthorSubscriptionResModel
            {
                AuthorId = authorId,
                IsSubscribed = false,
                SubscriberCount = count,
                Message = "Unsubscribed from author successfully."
            });
        }
        catch (Exception ex)
        {
            return Result<AuthorSubscriptionResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error unsubscribing reader '{ReaderId}' from author '{AuthorId}'", readerId, authorId));
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };
}
