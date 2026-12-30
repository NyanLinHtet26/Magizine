using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Article;

public sealed class ArticleService
{
    private const int MaxGalleryPhotosPerRequest = 10;

    private readonly MagizineDbContext _db;
    private readonly DapperService _dapperService;
    private readonly IFileStorageService _fileStorage;
    private readonly IStoryHtmlSanitizer _htmlSanitizer;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<ArticleService> _logger;
    private readonly TimeProvider _timeProvider;

    private string? AuthorizedAdminId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public ArticleService(
        MagizineDbContext db,
        DapperService dapperService,
        IFileStorageService fileStorage,
        IStoryHtmlSanitizer htmlSanitizer,
        IHttpContextAccessor httpContextAccessor,
        ILogger<ArticleService> logger,
        TimeProvider? timeProvider = null)
    {
        _db = db;
        _dapperService = dapperService;
        _fileStorage = fileStorage;
        _htmlSanitizer = htmlSanitizer;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<Result<PagedResult<ArticleCardResModel>>> GetArticleList(ArticleListReqModel req, CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            var parameters = new
            {
                p_search_keyword = req.SearchKeyword,
                p_category_id = req.ArticleCategoryId,
                p_author_id = req.AuthorId,
                p_status = req.Status,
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

            return Result<PagedResult<ArticleCardResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<ArticleCardResModel>>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving article list via Dapper"));
        }
    }

    public async Task<Result<ArticleResModel>> GetArticleById(ArticleDetailReqModel req, CancellationToken ct = default)
    {
        try
        {
            var article = await _dapperService.GetFirstOrDefaultAsync<ArticleResModel>(
                "fn_get_article_by_id",
                new { p_article_id = req.ArticleId, p_author_id = (string?)null });

            if (article == null)
            {
                return Result<ArticleResModel>.Error(JsonResource.NotExist, "Article not found.");
            }

            article.Photos = await _dapperService.GetListAsync<ArticlePhotoResModel>(
                "fn_get_article_photos_by_article_id",
                new { p_article_id = article.ArticleId });

            return Result<ArticleResModel>.Success(article);
        }
        catch (Exception ex)
        {
            return Result<ArticleResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving article via Dapper"));
        }
    }

    public async Task<Result<ArticleResModel>> CreateArticle(CreateArticleReqModel req, CancellationToken ct = default)
    {
        var newlySavedFiles = new List<string>();
        try
        {
            var statusInput = string.IsNullOrWhiteSpace(req.Status)
                ? EnumArticleStatus.Draft.ToDbString()
                : req.Status.Trim();

            if (!statusInput.TryToEnum<EnumArticleStatus>(out var parsedStatus))
            {
                return Result<ArticleResModel>.Error(
                    JsonResource.Validation,
                    "Status must be Draft, InReview, Published, or Archived.");
            }

            var isCategoryValid = await _db.TblArticleCategories.AnyAsync(c => c.ArticleCategoryId == req.ArticleCategoryId, ct);
            if (!isCategoryValid)
                return Result<ArticleResModel>.Error(JsonResource.Validation, "Selected Category does not exist.");

            var isAuthorValid = await _db.TblAuthors.AnyAsync(a => a.AuthorId == req.AuthorId, ct);
            if (!isAuthorValid)
                return Result<ArticleResModel>.Error(JsonResource.Validation, "Selected Author does not exist.");

            if (req.GalleryItems is { Count: > MaxGalleryPhotosPerRequest })
            {
                return Result<ArticleResModel>.Error(JsonResource.Validation, $"Maximum {MaxGalleryPhotosPerRequest} gallery photos are allowed per article.");
            }

            if (req.CoverPhoto is null && !IsTrustedCoverPhotoUrl(req.PhotoUrl))
            {
                return Result<ArticleResModel>.Error(JsonResource.Validation, "Cover photo must be an uploaded media path (/uploads/...).");
            }

            var hasCover = req.CoverPhoto is not null || !string.IsNullOrWhiteSpace(req.PhotoUrl);
            if (req.GalleryItems is { Count: > 0 } && !hasCover)
            {
                return Result<ArticleResModel>.Error(JsonResource.Validation, "A cover photo is required before adding gallery photos.");
            }

            // 1. Save CoverPhoto if uploaded
            var coverPhotoUrl = string.IsNullOrWhiteSpace(req.PhotoUrl) ? null : req.PhotoUrl.Trim();
            if (req.CoverPhoto is not null)
            {
                var coverUpload = await _fileStorage.SavePhotoAsync(req.CoverPhoto, "articles", ct);
                if (coverUpload.IsError)
                {
                    return Result<ArticleResModel>.Error(coverUpload.RespCode, coverUpload.RespDesp ?? "Invalid cover photo.");
                }

                coverPhotoUrl = coverUpload.Data!;
                newlySavedFiles.Add(coverPhotoUrl);
            }

            var slug = ArticleSlugHelper.EnsureNotReserved(Slugify(req.Title));
            var isSlugTaken = await _db.TblArticles.AnyAsync(a => a.Slug == slug, ct);
            if (isSlugTaken)
            {
                slug = $"{slug}-{Guid.NewGuid().ToString()[..5]}";
            }

            var articleId = Ulid.NewUlid().ToString();
            var now = _timeProvider.GetUtcNow();
            var sanitizedBody = _htmlSanitizer.Sanitize(req.Body);

            var article = new TblArticle
            {
                ArticleId = articleId,
                Title = req.Title.Trim(),
                SubTitle = req.SubTitle?.Trim(),
                Slug = slug,
                Body = sanitizedBody,
                ReadMinutes = ReadMinutesCalculator.Calculate(sanitizedBody),
                PhotoUrl = coverPhotoUrl,
                PhotoCaption = req.PhotoCaption?.Trim(),
                PhotoCredit = req.PhotoCredit?.Trim(),
                ArticleCategoryId = req.ArticleCategoryId,
                AuthorId = req.AuthorId,
                Status = parsedStatus.ToDbString(),
                IsFeatured = req.IsFeatured,
                IsSpotlight = req.IsSpotlight,
                CreatedAt = now,
                PublishedAt = parsedStatus == EnumArticleStatus.Published ? now : null
            };

            // 2. Save structured GalleryItems if uploaded
            var photoEntities = new List<TblArticlePhoto>();
            if (req.GalleryItems is { Count: > 0 })
            {
                for (var i = 0; i < req.GalleryItems.Count; i++)
                {
                    var item = req.GalleryItems[i];
                    var photoUpload = await _fileStorage.SavePhotoAsync(item.File, "articles", ct);
                    if (photoUpload.IsError)
                    {
                        await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
                        return Result<ArticleResModel>.Error(photoUpload.RespCode, $"Gallery photo #{i + 1}: {photoUpload.RespDesp}");
                    }

                    newlySavedFiles.Add(photoUpload.Data!);
                    photoEntities.Add(new TblArticlePhoto
                    {
                        ArticlePhotoId = Ulid.NewUlid().ToString(),
                        ArticleId = articleId,
                        PhotoUrl = photoUpload.Data!,
                        Caption = item.Caption?.Trim(),
                        Credit = item.Credit?.Trim(),
                        SortOrder = item.SortOrder > 0 ? item.SortOrder : i + 1,
                        CreatedAt = now
                    });
                }
            }

            _db.TblArticles.Add(article);
            if (photoEntities.Count > 0)
            {
                _db.TblArticlePhotos.AddRange(photoEntities);
            }

            await _db.SaveChangesAsync(ct);

            return await GetArticleById(new ArticleDetailReqModel { ArticleId = article.ArticleId }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            if (newlySavedFiles.Count > 0)
            {
                await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            }
            return Result<ArticleResModel>.Error(JsonResource.Validation, "An article with this slug already exists.");
        }
        catch (Exception ex)
        {
            if (newlySavedFiles.Count > 0)
            {
                await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            }
            return Result<ArticleResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error creating article"));
        }
    }

    public async Task<Result<ArticleResModel>> UpdateArticle(UpdateArticleReqModel req, CancellationToken ct = default)
    {
        var newlySavedFiles = new List<string>();
        try
        {
            var article = await _db.TblArticles
                .FirstOrDefaultAsync(a => a.ArticleId == req.ArticleId, ct);

            if (article == null)
            {
                return Result<ArticleResModel>.Error(JsonResource.NotExist, "Article not found.");
            }

            if (article.ArticleCategoryId != req.ArticleCategoryId)
            {
                var isCategoryValid = await _db.TblArticleCategories.AnyAsync(c => c.ArticleCategoryId == req.ArticleCategoryId, ct);
                if (!isCategoryValid) return Result<ArticleResModel>.Error(JsonResource.Validation, "Selected Category does not exist.");
            }

            if (article.AuthorId != req.AuthorId)
            {
                var isAuthorValid = await _db.TblAuthors.AnyAsync(a => a.AuthorId == req.AuthorId, ct);
                if (!isAuthorValid) return Result<ArticleResModel>.Error(JsonResource.Validation, "Selected Author does not exist.");
            }

            if (req.CoverPhoto is null && !req.RemoveCover && !IsTrustedCoverPhotoUrl(req.PhotoUrl, article.PhotoUrl))
            {
                return Result<ArticleResModel>.Error(JsonResource.Validation, "Cover photo must be an uploaded media path (/uploads/...).");
            }

            var existingPhotos = await _db.TblArticlePhotos
                .Where(p => p.ArticleId == article.ArticleId)
                .ToListAsync(ct);

            var removeIds = req.RemoveArticlePhotoIds is { Count: > 0 }
                ? req.RemoveArticlePhotoIds.ToHashSet(StringComparer.Ordinal)
                : [];

            var photosToRemove = existingPhotos.Where(p => removeIds.Contains(p.ArticlePhotoId)).ToList();
            var keptPhotos = existingPhotos.Where(p => !removeIds.Contains(p.ArticlePhotoId)).ToList();
            var newGalleryCount = req.NewGalleryItems?.Count ?? 0;

            if (keptPhotos.Count + newGalleryCount > MaxGalleryPhotosPerRequest)
            {
                return Result<ArticleResModel>.Error(JsonResource.Validation, $"Maximum {MaxGalleryPhotosPerRequest} gallery photos are allowed per article.");
            }

            var willHaveCover = req.CoverPhoto is not null
                || (!req.RemoveCover && (!string.IsNullOrWhiteSpace(req.PhotoUrl) || !string.IsNullOrWhiteSpace(article.PhotoUrl)));

            if (!willHaveCover && (keptPhotos.Count + newGalleryCount) > 0)
            {
                return Result<ArticleResModel>.Error(
                    JsonResource.Validation,
                    "A cover photo is required while gallery photos are attached. Remove gallery photos first or provide a cover photo.");
            }

            var now = _timeProvider.GetUtcNow();

            // 1. Replace, remove, or keep CoverPhoto
            if (req.CoverPhoto is not null)
            {
                var coverUpload = await _fileStorage.SavePhotoAsync(req.CoverPhoto, "articles", ct);
                if (coverUpload.IsError)
                {
                    return Result<ArticleResModel>.Error(coverUpload.RespCode, coverUpload.RespDesp ?? "Invalid cover photo.");
                }

                newlySavedFiles.Add(coverUpload.Data!);
                article.PhotoUrl = coverUpload.Data!;
                article.PhotoCaption = req.PhotoCaption?.Trim();
                article.PhotoCredit = req.PhotoCredit?.Trim();
            }
            else if (req.RemoveCover)
            {
                article.PhotoUrl = null;
                article.PhotoCaption = null;
                article.PhotoCredit = null;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(req.PhotoUrl))
                {
                    article.PhotoUrl = req.PhotoUrl.Trim();
                }

                article.PhotoCaption = req.PhotoCaption?.Trim();
                article.PhotoCredit = req.PhotoCredit?.Trim();
            }

            // 2. Soft-delete any removed gallery photos
            foreach (var photo in photosToRemove)
            {
                photo.IsDeleted = true;
                photo.DeletedAt = now;
                photo.DeletedByAdminId = AuthorizedAdminId;
                photo.UpdatedAt = now;
            }

            // 3. Save and append any NewGalleryItems
            var nextSortOrder = keptPhotos.Select(p => p.SortOrder).DefaultIfEmpty(0).Max();
            if (req.NewGalleryItems is { Count: > 0 })
            {
                for (var i = 0; i < req.NewGalleryItems.Count; i++)
                {
                    var item = req.NewGalleryItems[i];
                    var photoUpload = await _fileStorage.SavePhotoAsync(item.File, "articles", ct);
                    if (photoUpload.IsError)
                    {
                        await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
                        return Result<ArticleResModel>.Error(photoUpload.RespCode, $"New gallery photo #{i + 1}: {photoUpload.RespDesp}");
                    }

                    newlySavedFiles.Add(photoUpload.Data!);
                    _db.TblArticlePhotos.Add(new TblArticlePhoto
                    {
                        ArticlePhotoId = Ulid.NewUlid().ToString(),
                        ArticleId = article.ArticleId,
                        PhotoUrl = photoUpload.Data!,
                        Caption = item.Caption?.Trim(),
                        Credit = item.Credit?.Trim(),
                        SortOrder = item.SortOrder > 0 ? item.SortOrder : ++nextSortOrder,
                        CreatedAt = now
                    });
                }
            }

            var sanitizedBody = _htmlSanitizer.Sanitize(req.Body);
            article.Title = req.Title.Trim();
            article.SubTitle = req.SubTitle?.Trim();
            article.Body = sanitizedBody;
            article.ReadMinutes = ReadMinutesCalculator.Calculate(sanitizedBody);
            article.ArticleCategoryId = req.ArticleCategoryId;
            article.AuthorId = req.AuthorId;
            article.UpdatedAt = now;

            await _db.SaveChangesAsync(ct);

            return await GetArticleById(new ArticleDetailReqModel { ArticleId = article.ArticleId }, ct);
        }
        catch (Exception ex)
        {
            if (newlySavedFiles.Count > 0)
            {
                await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            }
            return Result<ArticleResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error updating article"));
        }
    }

    public async Task<Result<string>> ChangeArticleStatus(ChangeArticleStatusReqModel req, CancellationToken ct = default)
    {
        try
        {
            if (!req.Status.Trim().TryToEnum<EnumArticleStatus>(out var parsedStatus))
            {
                return Result<string>.Error(
                    JsonResource.Validation,
                    "Status must be Draft, InReview, Published, or Archived.");
            }

            var article = await _db.TblArticles
                .FirstOrDefaultAsync(a => a.ArticleId == req.ArticleId, ct);

            if (article == null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Article not found.");
            }

            var now = _timeProvider.GetUtcNow();
            if (parsedStatus == EnumArticleStatus.Published)
            {
                article.PublishedAt ??= now;
            }

            article.Status = parsedStatus.ToDbString();
            if (req.IsFeatured.HasValue)
            {
                article.IsFeatured = req.IsFeatured.Value;
            }
            if (req.IsSpotlight.HasValue)
            {
                article.IsSpotlight = req.IsSpotlight.Value;
            }
            article.UpdatedAt = now;

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Article status updated successfully.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error updating article status"));
        }
    }

    public async Task<Result<string>> DeleteArticle(ArticleDetailReqModel req, CancellationToken ct = default)
    {
        try
        {
            var article = await _db.TblArticles
                .FirstOrDefaultAsync(a => a.ArticleId == req.ArticleId, ct);

            if (article == null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Article not found.");
            }

            var now = _timeProvider.GetUtcNow();
            article.IsDeleted = true;
            article.DeletedAt = now;

            var adminId = AuthorizedAdminId;
            if (!string.IsNullOrWhiteSpace(adminId))
            {
                article.DeletedByAdminId = adminId;
            }

            // Also soft-delete associated gallery photos
            var galleryPhotos = await _db.TblArticlePhotos
                .Where(p => p.ArticleId == article.ArticleId)
                .ToListAsync(ct);

            foreach (var photo in galleryPhotos)
            {
                photo.IsDeleted = true;
                photo.DeletedAt = now;
                photo.DeletedByAdminId = adminId;
            }

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Article deleted successfully.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error deleting article"));
        }
    }

    /// <summary>
    /// Permanently deletes database rows and physical files for soft-deleted article photos older than the retention window.
    /// Database rows are committed before physical files are removed so a DB failure cannot orphan live rows.
    /// </summary>
    public async Task<Result<int>> PurgeExpiredPhotosAsync(PurgeExpiredPhotosReqModel req, CancellationToken ct = default)
    {
        try
        {
            var retentionDays = req.RetentionDays > 0 ? req.RetentionDays : 30;
            var cutoff = _timeProvider.GetUtcNow().AddDays(-retentionDays);

            var expiredPhotos = await _db.TblArticlePhotos
                .IgnoreQueryFilters()
                .Where(p => p.IsDeleted && p.DeletedAt != null && p.DeletedAt < cutoff)
                .ToListAsync(ct);

            if (expiredPhotos.Count == 0)
            {
                return Result<int>.Success(0);
            }

            var fileUrls = expiredPhotos.Select(p => p.PhotoUrl).ToList();

            _db.TblArticlePhotos.RemoveRange(expiredPhotos);
            await _db.SaveChangesAsync(ct);

            await _fileStorage.DeletePhotosAsync(fileUrls, ct);

            return Result<int>.Success(expiredPhotos.Count);
        }
        catch (Exception ex)
        {
            return Result<int>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error purging expired article photos"));
        }
    }

    private static bool IsTrustedCoverPhotoUrl(string? url, string? existingUrl = null)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        var trimmed = url.Trim();
        if (!string.IsNullOrWhiteSpace(existingUrl)
            && string.Equals(trimmed, existingUrl.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return trimmed.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Contains("..", StringComparison.Ordinal)
            && !trimmed.Contains('\\', StringComparison.Ordinal)
            && !trimmed.Contains("://", StringComparison.Ordinal);
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
        => (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
           || (ex.InnerException?.Message.Contains("UNIQUE KEY", StringComparison.OrdinalIgnoreCase) == true)
           || (ex.InnerException?.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) == true);

    private static string Slugify(string input)
    {
        var result = new System.Text.StringBuilder(input.Length);
        bool prevWasHyphen = true;

        foreach (var c in input.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                result.Append(c);
                prevWasHyphen = false;
            }
            else if (!prevWasHyphen)
            {
                result.Append('-');
                prevWasHyphen = true;
            }
        }

        while (result.Length > 0 && result[^1] == '-')
        {
            result.Remove(result.Length - 1, 1);
        }

        return result.Length == 0 ? "article" : result.ToString();
    }
}
