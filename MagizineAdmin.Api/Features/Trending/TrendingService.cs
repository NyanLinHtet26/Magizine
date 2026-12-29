using System.Text.Json;
using Magizine.DataBase;
using Magizine.DataBase.Models;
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
    private const string TrendingOverrideKey = "TrendingOverride";
    private const string EditorialGroup = "Editorial";

    private sealed record TrendingOverridePayload(string ArticleId, DateTimeOffset? EndsAt);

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
            var detail = await BuildDetailAsync(ct);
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

            var payloadJson = JsonSerializer.Serialize(new TrendingOverridePayload(article.ArticleId, req.EndsAt));
            var existing = await _db.TblAboutAndAppData
                .FirstOrDefaultAsync(x => x.Key == TrendingOverrideKey, ct);

            if (existing is null)
            {
                _db.TblAboutAndAppData.Add(new TblAboutAndAppDatum
                {
                    AppDataId = Ulid.NewUlid().ToString(),
                    Key = TrendingOverrideKey,
                    Value = payloadJson,
                    GroupName = EditorialGroup,
                    UpdatedByAdminId = string.IsNullOrWhiteSpace(actorAdminId) ? null : actorAdminId,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                existing.Value = payloadJson;
                existing.GroupName = EditorialGroup;
                existing.UpdatedByAdminId = string.IsNullOrWhiteSpace(actorAdminId) ? null : actorAdminId;
                existing.UpdatedAt = now;
            }

            await _db.SaveChangesAsync(ct);

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.SetTrending,
                EnumRelatedEntityType.Article.ToDbString(),
                article.ArticleId,
                $"Set trending story to \"{article.Title}\".",
                ct);

            var detail = await BuildDetailAsync(ct);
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
            var existing = await _db.TblAboutAndAppData
                .FirstOrDefaultAsync(x => x.Key == TrendingOverrideKey, ct);

            if (existing is not null)
            {
                _db.TblAboutAndAppData.Remove(existing);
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

            var detail = await BuildDetailAsync(ct);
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

    private async Task<TrendingDetailResModel> BuildDetailAsync(CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow();
        var publishedStatus = EnumArticleStatus.Published.ToDbString();

        var candidates = await _db.TblArticles
            .AsNoTracking()
            .Where(a => a.Status == publishedStatus && a.PhotoUrl != null && a.PhotoUrl != "")
            .Select(a => new
            {
                a.ArticleId,
                a.Title,
                a.Slug,
                a.ViewCount,
                SaveCount = a.TblReaderBookmarks.Count,
                PublishedAt = a.PublishedAt ?? a.CreatedAt
            })
            .ToListAsync(ct);

        var ranked = candidates
            .Select(c => new
            {
                c.ArticleId,
                c.Title,
                c.Slug,
                c.ViewCount,
                c.SaveCount,
                Score = c.ViewCount + (c.SaveCount * 3),
                c.PublishedAt
            })
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.PublishedAt)
            .Take(10)
            .ToList();

        var scores = ranked
            .Select(r => new TrendingScoreResModel
            {
                ArticleId = r.ArticleId,
                Title = r.Title,
                Score = r.Score,
                ViewCount = r.ViewCount,
                SaveCount = r.SaveCount
            })
            .ToList();

        var overrideRow = await _db.TblAboutAndAppData
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == TrendingOverrideKey, ct);

        if (overrideRow is not null && !string.IsNullOrWhiteSpace(overrideRow.Value))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<TrendingOverridePayload>(overrideRow.Value);
                if (parsed is not null
                    && !string.IsNullOrWhiteSpace(parsed.ArticleId)
                    && (!parsed.EndsAt.HasValue || parsed.EndsAt.Value > now))
                {
                    var chosen = await _db.TblArticles
                        .AsNoTracking()
                        .Where(a => a.ArticleId == parsed.ArticleId && a.Status == publishedStatus)
                        .Select(a => new { a.ArticleId, a.Title, a.Slug })
                        .FirstOrDefaultAsync(ct);

                    if (chosen is not null)
                    {
                        return new TrendingDetailResModel
                        {
                            ArticleId = chosen.ArticleId,
                            Title = chosen.Title,
                            Slug = chosen.Slug,
                            IsAutomatic = false,
                            EndsAt = parsed.EndsAt,
                            Scores = scores
                        };
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed override JSON and fall back cleanly to automatic ranking.
            }
        }

        var top = ranked.FirstOrDefault();
        return new TrendingDetailResModel
        {
            ArticleId = top?.ArticleId,
            Title = top?.Title,
            Slug = top?.Slug,
            IsAutomatic = true,
            EndsAt = null,
            Scores = scores
        };
    }
}
