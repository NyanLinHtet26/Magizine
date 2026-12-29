using Magizine.DataBase;
using Magizine.DataBase.Paging;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Newsletter;

public sealed class NewsletterService
{
    private readonly MagizineDbContext _db;
    private readonly ILogger<NewsletterService> _logger;

    public NewsletterService(MagizineDbContext db, ILogger<NewsletterService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<Result<PagedResult<NewsletterSubscriberResModel>>> ListAsync(
        NewsletterListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);
            var query = _db.TblNewsletters.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(req.SearchKeyword))
            {
                var keyword = req.SearchKeyword.Trim().ToLowerInvariant();
                query = query.Where(n =>
                    n.Email.ToLower().Contains(keyword)
                    || (n.FullName != null && n.FullName.ToLower().Contains(keyword)));
            }

            if (req.IsActive.HasValue)
            {
                query = query.Where(n => n.IsActive == req.IsActive.Value);
            }

            var ordered = query
                .OrderByDescending(n => n.SubscribedAt)
                .ThenByDescending(n => n.NewsletterId);

            var paged = await ordered.ToPagedResultAsync(
                n => new NewsletterSubscriberResModel
                {
                    NewsletterId = n.NewsletterId,
                    Email = n.Email,
                    FullName = n.FullName,
                    SubscribedAt = n.SubscribedAt,
                    ConfirmedAt = n.ConfirmedAt,
                    IsActive = n.IsActive
                },
                pageReq,
                ct);

            return Result<PagedResult<NewsletterSubscriberResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<NewsletterSubscriberResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing newsletter subscribers"));
        }
    }
}
