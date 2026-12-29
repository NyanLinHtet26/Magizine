using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Paging;
using Magizine.DataBase.Trending;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.Article;

public sealed class ArticleService
{
    private const string TrendingCacheKey = "public:article:trending";

    private readonly MagizineDbContext _db;
    private readonly DapperService _dapperService;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _timeProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ArticleService> _logger;

    public ArticleService(
        MagizineDbContext db,
        DapperService dapperService,
        IHttpContextAccessor httpContextAccessor,
        IMemoryCache cache,
        TimeProvider timeProvider,
        IConfiguration configuration,
        ILogger<ArticleService> logger)
    {
        _db = db;
        _dapperService = dapperService;
        _httpContextAccessor = httpContextAccessor;
        _cache = cache;
        _timeProvider = timeProvider;
        _configuration = configuration;
        _logger = logger;
    }

    private string? CallerReaderId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public async Task<Result<PagedResult<ArticleCardResModel>>> GetPublishedArticlesAsync(ArticleListReqModel req, CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            var parameters = new
            {
                p_search_keyword = req.SearchKeyword,
                p_category_id = req.ArticleCategoryId,
                p_author_id = req.AuthorId,
                p_status = "Published", // PUBLIC API RULE: STRICTLY Published
                p_is_featured = req.IsFeatured,
                p_is_spotlight = req.IsSpotlight,
                p_has_cover = req.HasCover,
                p_exclude_article_id = req.ExcludeArticleId,
                p_page = pageReq.Page,
                p_page_size = pageReq.PageSize
            };

            var (totalCount, items) = await _dapperService.GetMultipleListAsync<long, ArticleCardResModel>(
                "fn_get_article_list",
                parameters);

            var paged = PagedResult<ArticleCardResModel>.Create(items, totalCount, pageReq);

            if (paged.Items.Count > 0)
            {
                var articleIds = paged.Items.Select(x => x.ArticleId).ToList();

                var counts = await _db.TblReaderBookmarks
                    .AsNoTracking()
                    .Where(b => articleIds.Contains(b.ArticleId))
                    .GroupBy(b => b.ArticleId)
                    .Select(g => new { ArticleId = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.ArticleId, x => x.Count, ct);

                var readerId = CallerReaderId;
                HashSet<string>? userBookmarkedIds = null;

                if (!string.IsNullOrWhiteSpace(readerId))
                {
                    userBookmarkedIds = (await _db.TblReaderBookmarks
                        .AsNoTracking()
                        .Where(b => b.ReaderId == readerId && articleIds.Contains(b.ArticleId))
                        .Select(b => b.ArticleId)
                        .ToListAsync(ct)).ToHashSet();
                }

                foreach (var item in paged.Items)
                {
                    item.BookmarkCount = counts.GetValueOrDefault(item.ArticleId, 0);
                    item.IsBookmarked = userBookmarkedIds?.Contains(item.ArticleId) ?? false;
                }
            }

            return Result<PagedResult<ArticleCardResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<ArticleCardResModel>>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving public article list via Dapper"));
        }
    }

    public async Task<Result<ArticleCardResModel?>> GetTrendingArticleAsync(CancellationToken ct = default)
    {
        try
        {
            var cacheMinutes = _configuration.GetValue("Trending:CacheMinutes", 5);
            ArticleCardResModel? card;

            if (cacheMinutes > 0 && _cache.TryGetValue(TrendingCacheKey, out ArticleCardResModel? cached))
            {
                card = cached;
            }
            else
            {
                card = await TrendingQueryHelper.GetPublicTrendingCardAsync(_db, _timeProvider, ct);
                if (cacheMinutes > 0)
                {
                    _cache.Set(TrendingCacheKey, card, TimeSpan.FromMinutes(cacheMinutes));
                }
            }

            if (card is null)
            {
                return Result<ArticleCardResModel?>.Success((ArticleCardResModel?)null);
            }

            // Clone per-request bookmark fields so cached card never leaks user-specific IsBookmarked state.
            var responseCard = new ArticleCardResModel
            {
                ArticleId = card.ArticleId,
                Title = card.Title,
                SubTitle = card.SubTitle,
                Slug = card.Slug,
                PhotoUrl = card.PhotoUrl,
                PhotoCaption = card.PhotoCaption,
                PhotoCredit = card.PhotoCredit,
                ArticleCategoryId = card.ArticleCategoryId,
                CategoryName = card.CategoryName,
                AuthorId = card.AuthorId,
                AuthorName = card.AuthorName,
                AuthorSlug = card.AuthorSlug,
                Status = card.Status,
                PublishedAt = card.PublishedAt,
                ReadMinutes = card.ReadMinutes,
                IsFeatured = card.IsFeatured,
                IsSpotlight = card.IsSpotlight,
                CreatedAt = card.CreatedAt,
                UpdatedAt = card.UpdatedAt,
                BookmarkCount = await _db.TblReaderBookmarks
                    .AsNoTracking()
                    .CountAsync(b => b.ArticleId == card.ArticleId, ct)
            };

            var readerId = CallerReaderId;
            if (!string.IsNullOrWhiteSpace(readerId))
            {
                responseCard.IsBookmarked = await _db.TblReaderBookmarks
                    .AsNoTracking()
                    .AnyAsync(b => b.ReaderId == readerId && b.ArticleId == card.ArticleId, ct);
            }

            return Result<ArticleCardResModel?>.Success(responseCard);
        }
        catch (Exception ex)
        {
            return Result<ArticleCardResModel?>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error resolving public trending article"));
        }
    }

    public async Task<Result<bool>> RecordViewAsync(string slug, CancellationToken ct = default)
    {
        try
        {
            var normalizedSlug = slug?.Trim();
            if (string.IsNullOrWhiteSpace(normalizedSlug))
            {
                return Result<bool>.Error(JsonResource.NotExist, "Article not found.");
            }

            var publishedStatus = EnumArticleStatus.Published.ToDbString();
            var articleId = await _db.TblArticles
                .AsNoTracking()
                .Where(a => a.Slug == normalizedSlug && a.Status == publishedStatus)
                .Select(a => a.ArticleId)
                .FirstOrDefaultAsync(ct);

            if (articleId is null)
            {
                return Result<bool>.Error(JsonResource.NotExist, "Article not found.");
            }

            var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
            var isRelational = _db.Database.IsRelational()
                && !string.Equals(_db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal);

            if (isRelational)
            {
                // Atomic upsert into Tbl_ArticleViewDaily + total ViewCount increment (safe under concurrent visitors).
                await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    SET XACT_ABORT ON;
                    UPDATE dbo.Tbl_ArticleViewDaily WITH (UPDLOCK, SERIALIZABLE)
                    SET ViewCount = ViewCount + 1
                    WHERE ArticleId = {articleId} AND ViewDate = {today};
                    IF @@ROWCOUNT = 0
                    BEGIN
                        BEGIN TRY
                            INSERT INTO dbo.Tbl_ArticleViewDaily (ArticleId, ViewDate, ViewCount)
                            VALUES ({articleId}, {today}, 1);
                        END TRY
                        BEGIN CATCH
                            IF ERROR_NUMBER() IN (2601, 2627)
                            BEGIN
                                UPDATE dbo.Tbl_ArticleViewDaily
                                SET ViewCount = ViewCount + 1
                                WHERE ArticleId = {articleId} AND ViewDate = {today};
                            END
                            ELSE THROW;
                        END CATCH
                    END;
                    UPDATE dbo.Tbl_Article
                    SET ViewCount = ViewCount + 1
                    WHERE ArticleId = {articleId} AND IsDeleted = 0;", ct);
            }
            else
            {
                var daily = await _db.TblArticleViewDailies
                    .FirstOrDefaultAsync(v => v.ArticleId == articleId && v.ViewDate == today, ct);

                if (daily is null)
                {
                    _db.TblArticleViewDailies.Add(new TblArticleViewDaily
                    {
                        ArticleId = articleId,
                        ViewDate = today,
                        ViewCount = 1
                    });
                }
                else
                {
                    daily.ViewCount += 1;
                }

                var article = await _db.TblArticles
                    .FirstOrDefaultAsync(a => a.ArticleId == articleId, ct);
                if (article is not null)
                {
                    article.ViewCount += 1;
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
                e => _logger.LogError(e, "Error recording article view for slug '{Slug}'", slug));
        }
    }

    public async Task<Result<ArticleResModel>> GetPublishedArticleBySlugAsync(string slug, CancellationToken ct = default)
    {
        try
        {
            var article = await _dapperService.GetFirstOrDefaultAsync<ArticleResModel>(
                "fn_get_article_by_slug", 
                new { p_slug = slug });

            // Ensure it's actually published (in case fn_get_article_by_slug doesn't filter status)
            if (article == null || article.Status != "Published")
            {
                return Result<ArticleResModel>.Error(JsonResource.NotExist, "Article not found.");
            }

            article.Photos = await _dapperService.GetListAsync<ArticlePhotoResModel>(
                "fn_get_article_photos_by_article_id",
                new { p_article_id = article.ArticleId });

            var count = await _db.TblReaderBookmarks
                .AsNoTracking()
                .CountAsync(b => b.ArticleId == article.ArticleId, ct);

            article.BookmarkCount = count;

            var readerId = CallerReaderId;
            if (!string.IsNullOrWhiteSpace(readerId))
            {
                article.IsBookmarked = await _db.TblReaderBookmarks
                    .AsNoTracking()
                    .AnyAsync(b => b.ReaderId == readerId && b.ArticleId == article.ArticleId, ct);
            }
            else
            {
                article.IsBookmarked = false;
            }

            return Result<ArticleResModel>.Success(article);
        }
        catch (Exception ex)
        {
            return Result<ArticleResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving public article by slug via Dapper"));
        }
    }
}
