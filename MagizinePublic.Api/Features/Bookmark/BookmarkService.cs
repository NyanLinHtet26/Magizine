using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.Reader;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.Bookmark;

public sealed class BookmarkService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<BookmarkService> _logger;

    public BookmarkService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        IHttpContextAccessor httpContextAccessor,
        ILogger<BookmarkService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    private string? AuthorizedReaderId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public async Task<Result<BookmarkToggleResModel>> ToggleBookmarkAsync(string articleId, CancellationToken ct = default)
    {
        try
        {
            var readerId = AuthorizedReaderId;
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<BookmarkToggleResModel>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to bookmark articles.");
            }

            var article = await _db.TblArticles
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.ArticleId == articleId && a.Status == "Published", ct);

            if (article == null)
            {
                return Result<BookmarkToggleResModel>.Error(
                    JsonResource.Validation,
                    "Article not found or not published.");
            }

            var existing = await _db.TblReaderBookmarks
                .FirstOrDefaultAsync(b => b.ReaderId == readerId && b.ArticleId == articleId, ct);

            bool isBookmarked;
            string message;

            if (existing != null)
            {
                _db.TblReaderBookmarks.Remove(existing);
                await _db.SaveChangesAsync(ct);
                isBookmarked = false;
                message = "Article removed from bookmarks.";
            }
            else
            {
                var newBookmark = new TblReaderBookmark
                {
                    ReaderBookmarkId = Ulid.NewUlid().ToString(),
                    ReaderId = readerId,
                    ArticleId = articleId,
                    CreatedAt = _timeProvider.GetUtcNow()
                };

                _db.TblReaderBookmarks.Add(newBookmark);
                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex))
                {
                    _db.Entry(newBookmark).State = EntityState.Detached;
                }
                isBookmarked = true;
                message = "Article bookmarked successfully.";
            }

            var count = await _db.TblReaderBookmarks
                .CountAsync(b => b.ArticleId == articleId, ct);

            return Result<BookmarkToggleResModel>.Success(new BookmarkToggleResModel
            {
                ArticleId = articleId,
                IsBookmarked = isBookmarked,
                BookmarkCount = count,
                Message = message
            });
        }
        catch (Exception ex)
        {
            return Result<BookmarkToggleResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error toggling bookmark for article '{ArticleId}'", articleId));
        }
    }

    public async Task<Result<BookmarkToggleResModel>> AddBookmarkAsync(string articleId, CancellationToken ct = default)
    {
        try
        {
            var readerId = AuthorizedReaderId;
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<BookmarkToggleResModel>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to bookmark articles.");
            }

            var article = await _db.TblArticles
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.ArticleId == articleId && a.Status == "Published", ct);

            if (article == null)
            {
                return Result<BookmarkToggleResModel>.Error(
                    JsonResource.Validation,
                    "Article not found or not published.");
            }

            var existing = await _db.TblReaderBookmarks
                .FirstOrDefaultAsync(b => b.ReaderId == readerId && b.ArticleId == articleId, ct);

            if (existing == null)
            {
                var newBookmark = new TblReaderBookmark
                {
                    ReaderBookmarkId = Ulid.NewUlid().ToString(),
                    ReaderId = readerId,
                    ArticleId = articleId,
                    CreatedAt = _timeProvider.GetUtcNow()
                };

                _db.TblReaderBookmarks.Add(newBookmark);
                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex))
                {
                    _db.Entry(newBookmark).State = EntityState.Detached;
                }
            }

            var count = await _db.TblReaderBookmarks
                .CountAsync(b => b.ArticleId == articleId, ct);

            return Result<BookmarkToggleResModel>.Success(new BookmarkToggleResModel
            {
                ArticleId = articleId,
                IsBookmarked = true,
                BookmarkCount = count,
                Message = "Article bookmarked successfully."
            });
        }
        catch (Exception ex)
        {
            return Result<BookmarkToggleResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error adding bookmark for article '{ArticleId}'", articleId));
        }
    }

    public async Task<Result<BookmarkToggleResModel>> RemoveBookmarkAsync(string articleId, CancellationToken ct = default)
    {
        try
        {
            var readerId = AuthorizedReaderId;
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<BookmarkToggleResModel>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to manage bookmarks.");
            }

            var existing = await _db.TblReaderBookmarks
                .FirstOrDefaultAsync(b => b.ReaderId == readerId && b.ArticleId == articleId, ct);

            if (existing != null)
            {
                _db.TblReaderBookmarks.Remove(existing);
                await _db.SaveChangesAsync(ct);
            }

            var count = await _db.TblReaderBookmarks
                .CountAsync(b => b.ArticleId == articleId, ct);

            return Result<BookmarkToggleResModel>.Success(new BookmarkToggleResModel
            {
                ArticleId = articleId,
                IsBookmarked = false,
                BookmarkCount = count,
                Message = "Article removed from bookmarks."
            });
        }
        catch (Exception ex)
        {
            return Result<BookmarkToggleResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error removing bookmark for article '{ArticleId}'", articleId));
        }
    }

    public async Task<Result<BookmarkCheckResModel>> IsArticleBookmarkedAsync(string articleId, CancellationToken ct = default)
    {
        try
        {
            var readerId = AuthorizedReaderId;
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<BookmarkCheckResModel>.Success(new BookmarkCheckResModel
                {
                    ArticleId = articleId,
                    IsBookmarked = false
                });
            }

            var isBookmarked = await _db.TblReaderBookmarks
                .AnyAsync(b => b.ReaderId == readerId && b.ArticleId == articleId, ct);

            return Result<BookmarkCheckResModel>.Success(new BookmarkCheckResModel
            {
                ArticleId = articleId,
                IsBookmarked = isBookmarked
            });
        }
        catch (Exception ex)
        {
            return Result<BookmarkCheckResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error checking bookmark status for article '{ArticleId}'", articleId));
        }
    }

    public async Task<Result<PagedResult<BookmarkedArticleResModel>>> GetMyBookmarksAsync(BookmarkListReqModel req, CancellationToken ct = default)
    {
        try
        {
            var readerId = AuthorizedReaderId;
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<PagedResult<BookmarkedArticleResModel>>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to view your bookmarks.");
            }

            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            var query = _db.TblReaderBookmarks
                .AsNoTracking()
                .Where(b => b.ReaderId == readerId && b.Article.Status == "Published");

            if (!string.IsNullOrWhiteSpace(req.ArticleCategoryId))
            {
                query = query.Where(b => b.Article.ArticleCategoryId == req.ArticleCategoryId);
            }

            if (!string.IsNullOrWhiteSpace(req.SearchKeyword))
            {
                var keyword = req.SearchKeyword.Trim();
                query = query.Where(b =>
                    b.Article.Title.Contains(keyword) ||
                    (b.Article.SubTitle != null && b.Article.SubTitle.Contains(keyword)));
            }

            var totalCount = await query.CountAsync(ct);

            var rows = await query
                .OrderByDescending(b => b.CreatedAt)
                .ThenByDescending(b => b.ReaderBookmarkId)
                .Skip(pageReq.Offset)
                .Take(pageReq.PageSize)
                .Select(b => new
                {
                    b.ReaderBookmarkId,
                    b.ArticleId,
                    BookmarkedAt = b.CreatedAt,
                    b.Article.Title,
                    b.Article.SubTitle,
                    b.Article.Slug,
                    b.Article.PhotoUrl,
                    b.Article.PhotoCaption,
                    b.Article.PhotoCredit,
                    b.Article.ArticleCategoryId,
                    CategoryName = b.Article.ArticleCategory.Name,
                    b.Article.AuthorId,
                    AuthorFirstName = b.Article.Author.FirstName,
                    AuthorLastName = b.Article.Author.LastName,
                    AuthorSlug = b.Article.Author.Slug,
                    b.Article.Status,
                    b.Article.PublishedAt,
                    b.Article.ReadMinutes,
                    b.Article.IsFeatured,
                    b.Article.IsSpotlight,
                    b.Article.CreatedAt,
                    b.Article.UpdatedAt
                })
                .ToListAsync(ct);

            var articleIds = rows.Select(b => b.ArticleId).ToList();

            var counts = articleIds.Count == 0
                ? new Dictionary<string, int>()
                : await _db.TblReaderBookmarks
                    .AsNoTracking()
                    .Where(b => articleIds.Contains(b.ArticleId))
                    .GroupBy(b => b.ArticleId)
                    .Select(g => new { ArticleId = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.ArticleId, x => x.Count, ct);

            var items = rows.Select(b => new BookmarkedArticleResModel
            {
                ReaderBookmarkId = b.ReaderBookmarkId,
                ArticleId = b.ArticleId,
                BookmarkedAt = b.BookmarkedAt,
                Article = new ArticleCardResModel
                {
                    ArticleId = b.ArticleId,
                    Title = b.Title,
                    SubTitle = b.SubTitle,
                    Slug = b.Slug,
                    PhotoUrl = b.PhotoUrl,
                    PhotoCaption = b.PhotoCaption,
                    PhotoCredit = b.PhotoCredit,
                    ArticleCategoryId = b.ArticleCategoryId,
                    CategoryName = b.CategoryName ?? string.Empty,
                    AuthorId = b.AuthorId,
                    AuthorName = $"{b.AuthorFirstName} {b.AuthorLastName}".Trim(),
                    AuthorSlug = b.AuthorSlug ?? string.Empty,
                    Status = b.Status,
                    PublishedAt = b.PublishedAt,
                    ReadMinutes = b.ReadMinutes,
                    IsFeatured = b.IsFeatured,
                    IsSpotlight = b.IsSpotlight,
                    CreatedAt = b.CreatedAt,
                    UpdatedAt = b.UpdatedAt,
                    IsBookmarked = true,
                    BookmarkCount = counts.GetValueOrDefault(b.ArticleId, 1)
                }
            }).ToList();

            return Result<PagedResult<BookmarkedArticleResModel>>.Success(
                PagedResult<BookmarkedArticleResModel>.Create(items, totalCount, pageReq));
        }
        catch (Exception ex)
        {
            return Result<PagedResult<BookmarkedArticleResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error retrieving bookmarked articles for reader"));
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
        => (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
           || (ex.InnerException?.Message.Contains("UNIQUE KEY", StringComparison.OrdinalIgnoreCase) == true)
           || (ex.InnerException?.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) == true);
}
