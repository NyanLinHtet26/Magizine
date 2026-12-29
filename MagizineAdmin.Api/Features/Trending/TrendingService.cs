using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Trending;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using MagizineAdmin.Api.Features.Activity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Trending;

public sealed class TrendingService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly StaffActivityLogger _activityLogger;
    private readonly ILogger<TrendingService> _logger;

    public TrendingService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        StaffActivityLogger activityLogger,
        ILogger<TrendingService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _activityLogger = activityLogger;
        _logger = logger;
    }

    public async Task<Result<TrendingDetailResModel>> GetDetailAsync(CancellationToken ct = default)
    {
        try
        {
            var detail = await TrendingQueryHelper.GetAdminDetailAsync(_db, _timeProvider, ct);
            return Result<TrendingDetailResModel>.Success(detail);
        }
        catch (Exception ex)
        {
            return Result<TrendingDetailResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error retrieving trending story detail"));
        }
    }

    public async Task<Result<TrendingDetailResModel>> SetAsync(
        string actorAdminId,
        string actorName,
        string actorRole,
        SetTrendingReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var publishedStatus = EnumArticleStatus.Published.ToDbString();
            var article = await _db.TblArticles
                .AsNoTracking()
                .Where(a => a.ArticleId == req.ArticleId && a.Status == publishedStatus)
                .Select(a => new { a.ArticleId, a.Title, a.PhotoUrl })
                .FirstOrDefaultAsync(ct);

            if (article is null)
            {
                return Result<TrendingDetailResModel>.Error(
                    JsonResource.Validation,
                    "Only a published article can be chosen as the trending story.");
            }

            if (string.IsNullOrWhiteSpace(article.PhotoUrl))
            {
                return Result<TrendingDetailResModel>.Error(
                    JsonResource.Validation,
                    "The trending story must have a cover photo.");
            }

            var now = _timeProvider.GetUtcNow();
            if (req.EndsAt.HasValue && req.EndsAt.Value <= now)
            {
                return Result<TrendingDetailResModel>.Error(
                    JsonResource.Validation,
                    "Trending end time must be in the future.");
            }

            var useTransaction = _db.Database.IsRelational()
                && !string.Equals(_db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal);

            await using var transaction = useTransaction
                ? await _db.Database.BeginTransactionAsync(ct)
                : null;

            // Close any currently active overrides atomically in the same transaction.
            var activeOverrides = await _db.TblTrendingOverrides
                .IgnoreQueryFilters()
                .Where(o => o.RemovedAt == null)
                .ToListAsync(ct);

            foreach (var item in activeOverrides)
            {
                item.RemovedAt = now;
                item.RemovedByAdminId = string.IsNullOrWhiteSpace(actorAdminId) ? null : actorAdminId;
            }

            _db.TblTrendingOverrides.Add(new TblTrendingOverride
            {
                TrendingOverrideId = Ulid.NewUlid().ToString(),
                ArticleId = article.ArticleId,
                EndsAt = req.EndsAt,
                SetByAdminId = actorAdminId,
                CreatedAt = now
            });

            await _db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.SetTrending,
                EnumRelatedEntityType.Article.ToDbString(),
                article.ArticleId,
                $"Set trending story to \"{article.Title}\".",
                ct);

            var detail = await TrendingQueryHelper.GetAdminDetailAsync(_db, _timeProvider, ct);
            return Result<TrendingDetailResModel>.Success(detail);
        }
        catch (Exception ex)
        {
            return Result<TrendingDetailResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error setting trending story '{ArticleId}'", req.ArticleId));
        }
    }

    public async Task<Result<TrendingDetailResModel>> ClearAsync(
        string actorAdminId,
        string actorName,
        string actorRole,
        CancellationToken ct = default)
    {
        try
        {
            var now = _timeProvider.GetUtcNow();
            var activeOverrides = await _db.TblTrendingOverrides
                .IgnoreQueryFilters()
                .Where(o => o.RemovedAt == null)
                .ToListAsync(ct);

            if (activeOverrides.Count > 0)
            {
                foreach (var item in activeOverrides)
                {
                    item.RemovedAt = now;
                    item.RemovedByAdminId = string.IsNullOrWhiteSpace(actorAdminId) ? null : actorAdminId;
                }

                await _db.SaveChangesAsync(ct);
            }

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.ClearTrending,
                EnumRelatedEntityType.Article.ToDbString(),
                null,
                "Cleared manual trending override and returned to automatic selection.",
                ct);

            var detail = await TrendingQueryHelper.GetAdminDetailAsync(_db, _timeProvider, ct);
            return Result<TrendingDetailResModel>.Success(detail);
        }
        catch (Exception ex)
        {
            return Result<TrendingDetailResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error clearing trending story override"));
        }
    }
}
