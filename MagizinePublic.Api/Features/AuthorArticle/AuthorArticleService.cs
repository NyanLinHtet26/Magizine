using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Notifications;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.AuthorArticle;

public sealed class AuthorArticleService
{
    private const int MaxGalleryPhotosPerRequest = 10;

    private readonly MagizineDbContext _db;
    private readonly DapperService _dapperService;
    private readonly IFileStorageService _fileStorage;
    private readonly IStoryHtmlSanitizer _htmlSanitizer;
    private readonly ILogger<AuthorArticleService> _logger;
    private readonly TimeProvider _timeProvider;

    public AuthorArticleService(
        MagizineDbContext db,
        DapperService dapperService,
        IFileStorageService fileStorage,
        IStoryHtmlSanitizer htmlSanitizer,
        ILogger<AuthorArticleService> logger,
        TimeProvider? timeProvider = null)
    {
        _db = db;
        _dapperService = dapperService;
        _fileStorage = fileStorage;
        _htmlSanitizer = htmlSanitizer;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<Result<PagedResult<RequestArticleSummaryResModel>>> GetMyArticlesAsync(
        string authorId,
        RequestArticleListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            var parameters = new
            {
                p_search_keyword = req.SearchKeyword,
                p_category_id = req.ArticleCategoryId,
                p_author_id = authorId, // STRICT OWNERSHIP FILTER
                p_status = NormalizeAuthorStatusFilter(req.Status),
                p_exclude_draft = false,
                p_page = pageReq.Page,
                p_page_size = pageReq.PageSize
            };

            var (totalCount, items) = await _dapperService.GetMultipleListAsync<long, RequestArticleSummaryResModel>(
                "fn_get_request_article_list",
                parameters);

            var paged = PagedResult<RequestArticleSummaryResModel>.Create(items, totalCount, pageReq);

            return Result<PagedResult<RequestArticleSummaryResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<RequestArticleSummaryResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error retrieving author articles via Dapper"));
        }
    }

    public async Task<Result<RequestArticleResModel>> GetMyArticleByIdAsync(
        string authorId,
        RequestArticleDetailReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var requestArticle = await _dapperService.GetFirstOrDefaultAsync<RequestArticleResModel>(
                "fn_get_request_article_by_id",
                new
                {
                    p_request_id = req.RequestArticleId,
                    p_author_id = authorId,
                    p_exclude_draft = false
                });

            if (requestArticle == null)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.NotExist, "Article not found or access denied.");
            }

            requestArticle.Photos = await _dapperService.GetListAsync<ArticlePhotoResModel>(
                "fn_get_article_photos_by_request_id",
                new { p_request_id = requestArticle.RequestArticleId });

            return Result<RequestArticleResModel>.Success(requestArticle);
        }
        catch (Exception ex)
        {
            return Result<RequestArticleResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error retrieving author article via Dapper"));
        }
    }

    public async Task<Result<RequestArticleResModel>> CreateArticleAsync(
        string authorId,
        CreateRequestArticleReqModel req,
        CancellationToken ct = default)
    {
        var newlySavedFiles = new List<string>();
        try
        {
            var normalizedStatus = NormalizeAuthorInputStatus(req.Status);
            if (normalizedStatus is null)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Status must be either 'Draft' or 'Submitted'.");
            }

            var sanitizedBody = _htmlSanitizer.Sanitize(req.Body);
            if (normalizedStatus == EnumRequestArticleStatus.Submitted.ToDbString()
                && !_htmlSanitizer.HasReadableText(sanitizedBody))
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Write your story before submitting it for review.");
            }

            var isCategoryValid = await _db.TblArticleCategories.AnyAsync(c => c.ArticleCategoryId == req.ArticleCategoryId, ct);
            if (!isCategoryValid)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Selected Category does not exist.");
            }

            if (req.CoverPhoto is null && !IsTrustedCoverPhotoUrl(req.PhotoUrl))
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Cover photo must be an uploaded media path (/uploads/...).");
            }

            var validGalleryItems = req.GalleryItems?
                .Where(item => item.File is { Length: > 0 })
                .ToList() ?? [];

            if (validGalleryItems.Count > MaxGalleryPhotosPerRequest)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, $"Maximum {MaxGalleryPhotosPerRequest} gallery photos are allowed per article.");
            }

            var hasCover = req.CoverPhoto is not null || !string.IsNullOrWhiteSpace(req.PhotoUrl);
            if (validGalleryItems.Count > 0 && !hasCover)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "A cover photo is required before adding gallery photos.");
            }

            var coverPhotoUrl = string.IsNullOrWhiteSpace(req.PhotoUrl) ? null : req.PhotoUrl.Trim();
            if (req.CoverPhoto is not null)
            {
                var coverUpload = await _fileStorage.SavePhotoAsync(req.CoverPhoto, "articles", ct);
                if (coverUpload.IsError || string.IsNullOrWhiteSpace(coverUpload.Data))
                {
                    return Result<RequestArticleResModel>.Error(coverUpload.RespCode, coverUpload.RespDesp ?? "Invalid cover photo.");
                }

                coverPhotoUrl = coverUpload.Data;
                newlySavedFiles.Add(coverPhotoUrl);
            }

            var slug = ArticleSlugHelper.EnsureNotReserved(Slugify(req.Title));
            var isSlugTaken = await _db.TblRequestArticles.AnyAsync(r => r.Slug == slug, ct);
            if (isSlugTaken)
            {
                slug = $"{slug}-{Guid.NewGuid().ToString()[..5]}";
            }

            var requestArticleId = Ulid.NewUlid().ToString();
            var now = _timeProvider.GetUtcNow();

            var requestArticle = new TblRequestArticle
            {
                RequestArticleId = requestArticleId,
                Title = req.Title.Trim(),
                SubTitle = req.SubTitle?.Trim(),
                Slug = slug,
                Body = sanitizedBody,
                PhotoUrl = coverPhotoUrl,
                PhotoCaption = req.PhotoCaption?.Trim(),
                PhotoCredit = req.PhotoCredit?.Trim(),
                ArticleCategoryId = req.ArticleCategoryId,
                AuthorId = authorId,
                Status = normalizedStatus,
                SubmittedAt = normalizedStatus == EnumRequestArticleStatus.Submitted.ToDbString() ? now : null,
                ReviewVersion = Ulid.NewUlid().ToString(),
                CreatedAt = now
            };

            var photoEntities = new List<TblArticlePhoto>();
            for (var i = 0; i < validGalleryItems.Count; i++)
            {
                var item = validGalleryItems[i];
                var photoUpload = await _fileStorage.SavePhotoAsync(item.File, "articles", ct);
                if (photoUpload.IsError || string.IsNullOrWhiteSpace(photoUpload.Data))
                {
                    await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
                    return Result<RequestArticleResModel>.Error(photoUpload.RespCode, $"Gallery photo #{i + 1}: {photoUpload.RespDesp}");
                }

                newlySavedFiles.Add(photoUpload.Data);
                photoEntities.Add(new TblArticlePhoto
                {
                    ArticlePhotoId = Ulid.NewUlid().ToString(),
                    RequestArticleId = requestArticleId,
                    PhotoUrl = photoUpload.Data,
                    Caption = item.Caption?.Trim(),
                    Credit = item.Credit?.Trim(),
                    SortOrder = item.SortOrder > 0 ? item.SortOrder : i + 1,
                    CreatedAt = now
                });
            }

            _db.TblRequestArticles.Add(requestArticle);
            if (photoEntities.Count > 0)
            {
                _db.TblArticlePhotos.AddRange(photoEntities);
            }

            if (normalizedStatus == EnumRequestArticleStatus.Submitted.ToDbString())
            {
                _db.TblRequestArticleWorkflowEvents.Add(new TblRequestArticleWorkflowEvent
                {
                    WorkflowEventId = Ulid.NewUlid().ToString(),
                    RequestArticleId = requestArticleId,
                    EventType = EnumRequestArticleStatus.Submitted.ToDbString(),
                    ActorId = authorId,
                    OccurredAt = now
                });

                await NotificationWriter.StageForActiveStaffAsync(
                    _db,
                    _timeProvider,
                    "New story submitted",
                    $"\"{requestArticle.Title}\" was submitted for editorial review.",
                    EnumNotificationType.RequestArticle,
                    EnumRelatedEntityType.RequestArticle,
                    requestArticleId,
                    ct);
            }

            await _db.SaveChangesAsync(ct);

            return await GetMyArticleByIdAsync(authorId, new RequestArticleDetailReqModel { RequestArticleId = requestArticleId }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            if (newlySavedFiles.Count > 0)
            {
                await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            }
            return Result<RequestArticleResModel>.Error(JsonResource.Validation, "An article with this slug already exists.");
        }
        catch (Exception ex)
        {
            if (newlySavedFiles.Count > 0)
            {
                await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            }
            return Result<RequestArticleResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error creating article in Tbl_RequestArticle"));
        }
    }

    public async Task<Result<RequestArticleResModel>> UpdateArticleAsync(
        string authorId,
        UpdateRequestArticleReqModel req,
        CancellationToken ct = default)
    {
        var newlySavedFiles = new List<string>();
        try
        {
            var requestArticle = await _db.TblRequestArticles
                .FirstOrDefaultAsync(r => r.RequestArticleId == req.RequestArticleId && r.AuthorId == authorId, ct);

            if (requestArticle == null)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.NotExist, "Article not found or you do not have permission to edit it.");
            }

            // LOCK CHECK: Once Approved by Admin, the article is published in Tbl_Article and locked.
            if (requestArticle.Status == EnumRequestArticleStatus.Approved.ToDbString())
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Forbidden, "This article has already been approved and published, so it is locked and cannot be edited.");
            }

            string? targetStatus = null;
            if (!string.IsNullOrWhiteSpace(req.Status))
            {
                targetStatus = NormalizeAuthorInputStatus(req.Status);
                if (targetStatus is null)
                {
                    return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Status must be either 'Draft' or 'Submitted'.");
                }
            }

            var sanitizedBody = _htmlSanitizer.Sanitize(req.Body);
            var effectiveStatus = targetStatus ?? requestArticle.Status;
            if (effectiveStatus == EnumRequestArticleStatus.Submitted.ToDbString()
                && !_htmlSanitizer.HasReadableText(sanitizedBody))
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Write your story before submitting it for review.");
            }

            if (requestArticle.ArticleCategoryId != req.ArticleCategoryId)
            {
                var isCategoryValid = await _db.TblArticleCategories.AnyAsync(c => c.ArticleCategoryId == req.ArticleCategoryId, ct);
                if (!isCategoryValid)
                {
                    return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Selected Category does not exist.");
                }
            }

            if (req.CoverPhoto is null && !req.RemoveCover && !IsTrustedCoverPhotoUrl(req.PhotoUrl, requestArticle.PhotoUrl))
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Cover photo must be an uploaded media path (/uploads/...).");
            }

            var existingPhotos = await _db.TblArticlePhotos
                .Where(p => p.RequestArticleId == requestArticle.RequestArticleId)
                .ToListAsync(ct);

            var removeIds = req.RemoveArticlePhotoIds is { Count: > 0 }
                ? req.RemoveArticlePhotoIds.ToHashSet(StringComparer.Ordinal)
                : [];

            var photosToRemove = existingPhotos.Where(p => removeIds.Contains(p.ArticlePhotoId)).ToList();
            var keptPhotos = existingPhotos.Where(p => !removeIds.Contains(p.ArticlePhotoId)).ToList();

            var validNewGalleryItems = req.NewGalleryItems?
                .Where(item => item.File is { Length: > 0 })
                .ToList() ?? [];

            if (keptPhotos.Count + validNewGalleryItems.Count > MaxGalleryPhotosPerRequest)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, $"Maximum {MaxGalleryPhotosPerRequest} gallery photos are allowed per article.");
            }

            var willHaveCover = req.CoverPhoto is not null
                || (!req.RemoveCover && (!string.IsNullOrWhiteSpace(req.PhotoUrl) || !string.IsNullOrWhiteSpace(requestArticle.PhotoUrl)));

            if (!willHaveCover && (keptPhotos.Count + validNewGalleryItems.Count) > 0)
            {
                return Result<RequestArticleResModel>.Error(
                    JsonResource.Validation,
                    "A cover photo is required while gallery photos are attached. Remove gallery photos first or provide a cover photo.");
            }

            var now = _timeProvider.GetUtcNow();

            if (req.CoverPhoto is not null)
            {
                var coverUpload = await _fileStorage.SavePhotoAsync(req.CoverPhoto, "articles", ct);
                if (coverUpload.IsError || string.IsNullOrWhiteSpace(coverUpload.Data))
                {
                    return Result<RequestArticleResModel>.Error(coverUpload.RespCode, coverUpload.RespDesp ?? "Invalid cover photo.");
                }

                newlySavedFiles.Add(coverUpload.Data);
                requestArticle.PhotoUrl = coverUpload.Data;
                requestArticle.PhotoCaption = req.PhotoCaption?.Trim();
                requestArticle.PhotoCredit = req.PhotoCredit?.Trim();
            }
            else if (req.RemoveCover)
            {
                requestArticle.PhotoUrl = null;
                requestArticle.PhotoCaption = null;
                requestArticle.PhotoCredit = null;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(req.PhotoUrl))
                {
                    requestArticle.PhotoUrl = req.PhotoUrl.Trim();
                }

                requestArticle.PhotoCaption = req.PhotoCaption?.Trim();
                requestArticle.PhotoCredit = req.PhotoCredit?.Trim();
            }

            foreach (var photo in photosToRemove)
            {
                photo.IsDeleted = true;
                photo.DeletedAt = now;
                photo.UpdatedAt = now;
            }

            var nextSortOrder = keptPhotos.Select(p => p.SortOrder).DefaultIfEmpty(0).Max();
            for (var i = 0; i < validNewGalleryItems.Count; i++)
            {
                var item = validNewGalleryItems[i];
                var photoUpload = await _fileStorage.SavePhotoAsync(item.File, "articles", ct);
                if (photoUpload.IsError || string.IsNullOrWhiteSpace(photoUpload.Data))
                {
                    await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
                    return Result<RequestArticleResModel>.Error(photoUpload.RespCode, $"New gallery photo #{i + 1}: {photoUpload.RespDesp}");
                }

                newlySavedFiles.Add(photoUpload.Data);
                _db.TblArticlePhotos.Add(new TblArticlePhoto
                {
                    ArticlePhotoId = Ulid.NewUlid().ToString(),
                    RequestArticleId = requestArticle.RequestArticleId,
                    PhotoUrl = photoUpload.Data,
                    Caption = item.Caption?.Trim(),
                    Credit = item.Credit?.Trim(),
                    SortOrder = item.SortOrder > 0 ? item.SortOrder : ++nextSortOrder,
                    CreatedAt = now
                });
            }

            requestArticle.Title = req.Title.Trim();
            requestArticle.SubTitle = req.SubTitle?.Trim();
            requestArticle.Body = sanitizedBody;
            requestArticle.ArticleCategoryId = req.ArticleCategoryId;

            var transitionedToSubmitted = false;
            var wasReturned = requestArticle.Status == EnumRequestArticleStatus.Rejected.ToDbString();

            if (targetStatus is not null)
            {
                if (targetStatus == EnumRequestArticleStatus.Submitted.ToDbString() &&
                    requestArticle.Status != EnumRequestArticleStatus.Submitted.ToDbString())
                {
                    requestArticle.SubmittedAt = now;
                    transitionedToSubmitted = true;
                }
                else if (targetStatus == EnumRequestArticleStatus.Draft.ToDbString())
                {
                    requestArticle.SubmittedAt = null;
                }

                requestArticle.Status = targetStatus;
            }

            requestArticle.ReviewVersion = Ulid.NewUlid().ToString();
            requestArticle.UpdatedAt = now;

            if (transitionedToSubmitted)
            {
                _db.TblRequestArticleWorkflowEvents.Add(new TblRequestArticleWorkflowEvent
                {
                    WorkflowEventId = Ulid.NewUlid().ToString(),
                    RequestArticleId = requestArticle.RequestArticleId,
                    EventType = EnumRequestArticleStatus.Submitted.ToDbString(),
                    ActorId = authorId,
                    OccurredAt = now
                });

                await NotificationWriter.StageForActiveStaffAsync(
                    _db,
                    _timeProvider,
                    wasReturned ? "Story resubmitted" : "New story submitted",
                    $"\"{requestArticle.Title}\" was {(wasReturned ? "resubmitted" : "submitted")} for editorial review.",
                    EnumNotificationType.RequestArticle,
                    EnumRelatedEntityType.RequestArticle,
                    requestArticle.RequestArticleId,
                    ct);
            }

            await _db.SaveChangesAsync(ct);

            return await GetMyArticleByIdAsync(authorId, new RequestArticleDetailReqModel { RequestArticleId = requestArticle.RequestArticleId }, ct);
        }
        catch (Exception ex)
        {
            if (newlySavedFiles.Count > 0)
            {
                await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            }
            return Result<RequestArticleResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error updating article in Tbl_RequestArticle"));
        }
    }

    public async Task<Result<string>> SubmitForReviewAsync(
        string authorId,
        RequestArticleDetailReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var requestArticle = await _db.TblRequestArticles
                .FirstOrDefaultAsync(r => r.RequestArticleId == req.RequestArticleId && r.AuthorId == authorId, ct);

            if (requestArticle == null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Article not found or you do not have permission.");
            }

            if (requestArticle.Status == EnumRequestArticleStatus.Approved.ToDbString())
            {
                return Result<string>.Error(JsonResource.Forbidden, "This article has already been approved and published, so it is locked.");
            }

            var sanitizedBody = _htmlSanitizer.Sanitize(requestArticle.Body);
            if (!_htmlSanitizer.HasReadableText(sanitizedBody))
            {
                return Result<string>.Error(JsonResource.Validation, "Write your story before submitting it for review.");
            }

            var now = _timeProvider.GetUtcNow();
            var wasReturned = requestArticle.Status == EnumRequestArticleStatus.Rejected.ToDbString();
            var alreadySubmitted = requestArticle.Status == EnumRequestArticleStatus.Submitted.ToDbString();

            requestArticle.Body = sanitizedBody;
            requestArticle.Status = EnumRequestArticleStatus.Submitted.ToDbString();
            requestArticle.SubmittedAt = now;
            requestArticle.UpdatedAt = now;

            if (!alreadySubmitted)
            {
                requestArticle.ReviewVersion = Ulid.NewUlid().ToString();
                _db.TblRequestArticleWorkflowEvents.Add(new TblRequestArticleWorkflowEvent
                {
                    WorkflowEventId = Ulid.NewUlid().ToString(),
                    RequestArticleId = requestArticle.RequestArticleId,
                    EventType = EnumRequestArticleStatus.Submitted.ToDbString(),
                    ActorId = authorId,
                    OccurredAt = now
                });

                await NotificationWriter.StageForActiveStaffAsync(
                    _db,
                    _timeProvider,
                    wasReturned ? "Story resubmitted" : "New story submitted",
                    $"\"{requestArticle.Title}\" was {(wasReturned ? "resubmitted" : "submitted")} for editorial review.",
                    EnumNotificationType.RequestArticle,
                    EnumRelatedEntityType.RequestArticle,
                    requestArticle.RequestArticleId,
                    ct);
            }

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Article successfully submitted for Admin review.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error submitting article for review"));
        }
    }

    public async Task<Result<string>> DeleteMyArticleAsync(
        string authorId,
        RequestArticleDetailReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var requestArticle = await _db.TblRequestArticles
                .FirstOrDefaultAsync(r => r.RequestArticleId == req.RequestArticleId && r.AuthorId == authorId, ct);

            if (requestArticle == null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Article not found or you do not have permission.");
            }

            if (requestArticle.Status == EnumRequestArticleStatus.Approved.ToDbString())
            {
                return Result<string>.Error(JsonResource.Forbidden, "This article has already been approved and published, so it is locked and cannot be deleted.");
            }

            var now = _timeProvider.GetUtcNow();
            requestArticle.IsDeleted = true;
            requestArticle.DeletedAt = now;
            requestArticle.UpdatedAt = now;

            var galleryPhotos = await _db.TblArticlePhotos
                .Where(p => p.RequestArticleId == requestArticle.RequestArticleId)
                .ToListAsync(ct);

            foreach (var photo in galleryPhotos)
            {
                photo.IsDeleted = true;
                photo.DeletedAt = now;
                photo.UpdatedAt = now;
            }

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Article deleted successfully.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error deleting author article"));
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

    private static string? NormalizeAuthorInputStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return EnumRequestArticleStatus.Draft.ToDbString();

        var trimmed = status.Trim();
        if (trimmed.Equals("Draft", StringComparison.OrdinalIgnoreCase))
            return EnumRequestArticleStatus.Draft.ToDbString();

        if (trimmed.Equals("Submit", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Submitted", StringComparison.OrdinalIgnoreCase))
            return EnumRequestArticleStatus.Submitted.ToDbString();

        return null;
    }

    private static string? NormalizeAuthorStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return null;

        var trimmed = status.Trim();
        if (trimmed.Equals("Submit", StringComparison.OrdinalIgnoreCase))
            return EnumRequestArticleStatus.Submitted.ToDbString();

        return trimmed;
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
