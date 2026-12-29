using Magizine.Shared.Enums;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Office;
using Microsoft.EntityFrameworkCore;

namespace Magizine.DataBase.Trending;

/// <summary>
/// Shared 7-day trending resolver used by both <c>MagizineAdmin.Api</c> and <c>MagizinePublic.Api</c>
/// so the editorial desk and public magazine homepage always resolve the exact same trending story.
/// Formula: <c>views_7d + (saves_7d * 5)</c>, restricted to published stories with a cover photo.
/// </summary>
public static class TrendingQueryHelper
{
    public const int WindowDays = 7;
    public const int SaveWeight = 5;

    private sealed record ActiveOverrideSelection(string ArticleId, DateTimeOffset? EndsAt);

    public static async Task<TrendingDetailResModel> GetAdminDetailAsync(
        MagizineDbContext db,
        TimeProvider clock,
        CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var publishedStatus = EnumArticleStatus.Published.ToDbString();

        var ranked = await ComputeTopRankedAsync(db, now, publishedStatus, take: 10, ct);

        var scores = ranked
            .Select(r => new TrendingScoreResModel
            {
                ArticleId = r.ArticleId,
                Title = r.Title,
                Score = r.Score,
                ViewCount = r.Views7d,
                SaveCount = r.Saves7d
            })
            .ToList();

        var activeOverride = await FindActiveOverrideAsync(db, now, publishedStatus, ct);
        if (activeOverride is not null)
        {
            var chosen = await db.TblArticles
                .AsNoTracking()
                .Where(a => a.ArticleId == activeOverride.ArticleId
                    && a.Status == publishedStatus
                    && a.PhotoUrl != null
                    && a.PhotoUrl != "")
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
                    EndsAt = activeOverride.EndsAt,
                    Scores = scores
                };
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

    public static async Task<ArticleCardResModel?> GetPublicTrendingCardAsync(
        MagizineDbContext db,
        TimeProvider clock,
        CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var publishedStatus = EnumArticleStatus.Published.ToDbString();

        string? winnerId = null;

        var activeOverride = await FindActiveOverrideAsync(db, now, publishedStatus, ct);
        if (activeOverride is not null)
        {
            winnerId = activeOverride.ArticleId;
        }
        else
        {
            var top = (await ComputeTopRankedAsync(db, now, publishedStatus, take: 1, ct))
                .FirstOrDefault();
            winnerId = top?.ArticleId;
        }

        if (string.IsNullOrWhiteSpace(winnerId))
        {
            return null;
        }

        return await db.TblArticles
            .AsNoTracking()
            .Where(a => a.ArticleId == winnerId
                && a.Status == publishedStatus
                && a.PhotoUrl != null
                && a.PhotoUrl != "")
            .Select(a => new ArticleCardResModel
            {
                ArticleId = a.ArticleId,
                Title = a.Title,
                SubTitle = a.SubTitle,
                Slug = a.Slug,
                PhotoUrl = a.PhotoUrl,
                PhotoCaption = a.PhotoCaption,
                PhotoCredit = a.PhotoCredit,
                ArticleCategoryId = a.ArticleCategoryId,
                CategoryName = a.ArticleCategory.Name,
                AuthorId = a.AuthorId,
                AuthorName = (a.Author.FirstName + " " + a.Author.LastName).Trim(),
                AuthorSlug = a.Author.Slug,
                Status = a.Status,
                PublishedAt = a.PublishedAt,
                ReadMinutes = a.ReadMinutes,
                IsFeatured = a.IsFeatured,
                IsSpotlight = a.IsSpotlight,
                CreatedAt = a.CreatedAt,
                UpdatedAt = a.UpdatedAt
            })
            .FirstOrDefaultAsync(ct);
    }

    private static async Task<ActiveOverrideSelection?> FindActiveOverrideAsync(
        MagizineDbContext db,
        DateTimeOffset now,
        string publishedStatus,
        CancellationToken ct)
    {
        var candidate = await db.TblTrendingOverrides
            .AsNoTracking()
            .Where(o => o.RemovedAt == null
                && (o.EndsAt == null || o.EndsAt > now)
                && o.Article.Status == publishedStatus
                && o.Article.PhotoUrl != null
                && o.Article.PhotoUrl != "")
            .OrderByDescending(o => o.CreatedAt)
            .Select(o => new ActiveOverrideSelection(o.ArticleId, o.EndsAt))
            .FirstOrDefaultAsync(ct);

        return candidate;
    }

    private sealed record RankedCandidate(
        string ArticleId,
        string Title,
        string Slug,
        int Views7d,
        int Saves7d,
        int Score,
        DateTimeOffset PublishedAt);

    private static async Task<List<RankedCandidate>> ComputeTopRankedAsync(
        MagizineDbContext db,
        DateTimeOffset now,
        string publishedStatus,
        int take,
        CancellationToken ct)
    {
        var cutoffUtc = now.AddDays(-WindowDays);
        var cutoffDate = DateOnly.FromDateTime(cutoffUtc.UtcDateTime);

        var candidates = await db.TblArticles
            .AsNoTracking()
            .Where(a => a.Status == publishedStatus
                && a.PhotoUrl != null
                && a.PhotoUrl != "")
            .Select(a => new
            {
                a.ArticleId,
                a.Title,
                a.Slug,
                PublishedAt = a.PublishedAt ?? a.CreatedAt
            })
            .ToListAsync(ct);

        if (candidates.Count == 0)
        {
            return [];
        }

        var candidateIds = candidates.Select(c => c.ArticleId).ToHashSet(StringComparer.Ordinal);

        var viewTotals = await db.TblArticleViewDailies
            .AsNoTracking()
            .Where(v => v.ViewDate >= cutoffDate)
            .GroupBy(v => v.ArticleId)
            .Select(g => new { ArticleId = g.Key, Views = g.Sum(x => x.ViewCount) })
            .ToDictionaryAsync(x => x.ArticleId, x => x.Views, StringComparer.Ordinal, ct);

        var saveTotals = await db.TblReaderBookmarks
            .AsNoTracking()
            .Where(b => b.CreatedAt >= cutoffUtc)
            .GroupBy(b => b.ArticleId)
            .Select(g => new { ArticleId = g.Key, Saves = g.Count() })
            .ToDictionaryAsync(x => x.ArticleId, x => x.Saves, StringComparer.Ordinal, ct);

        return candidates
            .Where(c => candidateIds.Contains(c.ArticleId))
            .Select(c =>
            {
                var views7d = viewTotals.GetValueOrDefault(c.ArticleId, 0);
                var saves7d = saveTotals.GetValueOrDefault(c.ArticleId, 0);
                return new RankedCandidate(
                    c.ArticleId,
                    c.Title,
                    c.Slug,
                    views7d,
                    saves7d,
                    views7d + (saves7d * SaveWeight),
                    c.PublishedAt);
            })
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.PublishedAt)
            .ThenByDescending(c => c.ArticleId, StringComparer.Ordinal)
            .Take(take)
            .ToList();
    }
}
