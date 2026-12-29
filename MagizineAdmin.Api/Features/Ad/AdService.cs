using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Paging;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Ad;

public sealed class AdService
{
    private readonly MagizineDbContext _db;
    private readonly IFileStorageService _fileStorage;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AdService> _logger;

    public AdService(
        MagizineDbContext db,
        IFileStorageService fileStorage,
        TimeProvider timeProvider,
        ILogger<AdService> logger)
    {
        _db = db;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<PagedResult<AdResModel>>> ListAsync(
        AdListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);
            var query = _db.TblAds
                .AsNoTracking()
                .OrderByDescending(a => a.CreatedAt)
                .ThenByDescending(a => a.AdId);

            var paged = await query.ToPagedResultAsync(
                a => new AdResModel
                {
                    AdId = a.AdId,
                    Title = a.Title,
                    ImageUrl = a.ImageUrl,
                    TargetUrl = a.TargetUrl,
                    Placement = a.Placement,
                    ArticleCategoryId = a.ArticleCategoryId,
                    StartDate = a.StartDate,
                    EndDate = a.EndDate,
                    IsActive = a.IsActive,
                    ClickCount = a.ClickCount,
                    ImpressionCount = a.ImpressionCount,
                    CreatedAt = a.CreatedAt
                },
                pageReq,
                ct);

            return Result<PagedResult<AdResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<AdResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing ads"));
        }
    }

    public async Task<Result<AdResModel>> DetailAsync(string adId, CancellationToken ct = default)
    {
        try
        {
            var ad = await _db.TblAds
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.AdId == adId, ct);

            if (ad is null)
            {
                return Result<AdResModel>.Error(JsonResource.NotExist, "Ad not found.");
            }

            return Result<AdResModel>.Success(MapAd(ad));
        }
        catch (Exception ex)
        {
            return Result<AdResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error retrieving ad '{AdId}'", adId));
        }
    }

    public async Task<Result<AdResModel>> CreateAsync(
        CreateAdReqModel req,
        CancellationToken ct = default)
    {
        var newlySavedFiles = new List<string>();
        try
        {
            if (!req.Placement.TryToEnum(out EnumAdPlacement parsedPlacement))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    $"Invalid ad placement '{req.Placement}'.");
            }

            var targetUrl = req.TargetUrl.Trim();
            if (!IsSafeHttpsUrl(targetUrl))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "TargetUrl must be a valid https:// URL.");
            }

            if (req.StartDate.HasValue && req.EndDate.HasValue && req.EndDate.Value <= req.StartDate.Value)
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "EndDate must be later than StartDate.");
            }

            var (categoryId, categoryErr) = await ValidateCategoryAsync(req.ArticleCategoryId, ct);
            if (categoryErr is not null)
            {
                return Result<AdResModel>.Error(JsonResource.Validation, categoryErr);
            }

            var imageUrl = string.IsNullOrWhiteSpace(req.ImageUrl) ? string.Empty : req.ImageUrl.Trim();
            if (req.Image is not null)
            {
                var upload = await _fileStorage.SavePhotoAsync(req.Image, "ads", ct);
                if (upload.IsError || string.IsNullOrWhiteSpace(upload.Data))
                {
                    return Result<AdResModel>.Error(upload.RespCode, upload.RespDesp ?? "Ad image upload failed.");
                }

                newlySavedFiles.Add(upload.Data);
                imageUrl = upload.Data;
            }
            else if (imageUrl.Length > 0 && !IsSafeImageUrl(imageUrl))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "ImageUrl must be a /uploads/... path or an https:// URL.");
            }

            var now = _timeProvider.GetUtcNow();
            var ad = new TblAd
            {
                AdId = Ulid.NewUlid().ToString(),
                Title = req.Title.Trim(),
                ImageUrl = imageUrl,
                TargetUrl = targetUrl,
                Placement = parsedPlacement.ToDbString(),
                ArticleCategoryId = categoryId,
                StartDate = req.StartDate,
                EndDate = req.EndDate,
                IsActive = true,
                ClickCount = 0,
                ImpressionCount = 0,
                CreatedAt = now,
                IsDeleted = false
            };

            _db.TblAds.Add(ad);
            await _db.SaveChangesAsync(ct);

            return Result<AdResModel>.Success(MapAd(ad));
        }
        catch (Exception ex)
        {
            await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            return Result<AdResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error creating ad '{Title}'", req.Title));
        }
    }

    public async Task<Result<AdResModel>> UpdateAsync(
        UpdateAdReqModel req,
        CancellationToken ct = default)
    {
        var newlySavedFiles = new List<string>();
        try
        {
            var ad = await _db.TblAds.FirstOrDefaultAsync(a => a.AdId == req.AdId, ct);
            if (ad is null)
            {
                return Result<AdResModel>.Error(JsonResource.NotExist, "Ad not found.");
            }

            if (!req.Placement.TryToEnum(out EnumAdPlacement parsedPlacement))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    $"Invalid ad placement '{req.Placement}'.");
            }

            var targetUrl = req.TargetUrl.Trim();
            if (!IsSafeHttpsUrl(targetUrl))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "TargetUrl must be a valid https:// URL.");
            }

            if (req.StartDate.HasValue && req.EndDate.HasValue && req.EndDate.Value <= req.StartDate.Value)
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "EndDate must be later than StartDate.");
            }

            var (categoryId, categoryErr) = await ValidateCategoryAsync(req.ArticleCategoryId, ct);
            if (categoryErr is not null)
            {
                return Result<AdResModel>.Error(JsonResource.Validation, categoryErr);
            }

            string? supersededLocalImage = null;
            var previousImage = ad.ImageUrl;

            if (req.Image is not null)
            {
                var upload = await _fileStorage.SavePhotoAsync(req.Image, "ads", ct);
                if (upload.IsError || string.IsNullOrWhiteSpace(upload.Data))
                {
                    return Result<AdResModel>.Error(upload.RespCode, upload.RespDesp ?? "Ad image upload failed.");
                }

                newlySavedFiles.Add(upload.Data);
                ad.ImageUrl = upload.Data;
                if (IsManagedUploadPath(previousImage))
                {
                    supersededLocalImage = previousImage;
                }
            }
            else if (req.RemoveImage)
            {
                ad.ImageUrl = string.Empty;
                if (IsManagedUploadPath(previousImage))
                {
                    supersededLocalImage = previousImage;
                }
            }
            else if (req.ImageUrl is not null)
            {
                var candidate = req.ImageUrl.Trim();
                if (candidate.Length > 0 && !IsSafeImageUrl(candidate))
                {
                    return Result<AdResModel>.Error(
                        JsonResource.Validation,
                        "ImageUrl must be a /uploads/... path or an https:// URL.");
                }

                ad.ImageUrl = candidate;
            }

            ad.Title = req.Title.Trim();
            ad.TargetUrl = targetUrl;
            ad.Placement = parsedPlacement.ToDbString();
            ad.ArticleCategoryId = categoryId;
            ad.StartDate = req.StartDate;
            ad.EndDate = req.EndDate;
            if (req.IsActive.HasValue)
            {
                ad.IsActive = req.IsActive.Value;
            }
            ad.UpdatedAt = _timeProvider.GetUtcNow();

            await _db.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(supersededLocalImage))
            {
                await _fileStorage.DeletePhotoAsync(supersededLocalImage, CancellationToken.None);
            }

            return Result<AdResModel>.Success(MapAd(ad));
        }
        catch (Exception ex)
        {
            await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            return Result<AdResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error updating ad '{AdId}'", req.AdId));
        }
    }

    public async Task<Result<AdResModel>> ChangeStatusAsync(
        ChangeAdStatusReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var ad = await _db.TblAds.FirstOrDefaultAsync(a => a.AdId == req.AdId, ct);
            if (ad is null)
            {
                return Result<AdResModel>.Error(JsonResource.NotExist, "Ad not found.");
            }

            ad.IsActive = req.IsActive;
            ad.UpdatedAt = _timeProvider.GetUtcNow();
            await _db.SaveChangesAsync(ct);

            return Result<AdResModel>.Success(MapAd(ad));
        }
        catch (Exception ex)
        {
            return Result<AdResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error changing status for ad '{AdId}'", req.AdId));
        }
    }

    public async Task<Result<bool>> DeleteAsync(
        string actorAdminId,
        string adId,
        CancellationToken ct = default)
    {
        try
        {
            var ad = await _db.TblAds.FirstOrDefaultAsync(a => a.AdId == adId, ct);
            if (ad is null)
            {
                return Result<bool>.Error(JsonResource.NotExist, "Ad not found.");
            }

            var managedImage = IsManagedUploadPath(ad.ImageUrl) ? ad.ImageUrl : null;
            var now = _timeProvider.GetUtcNow();

            ad.IsActive = false;
            ad.IsDeleted = true;
            ad.DeletedAt = now;
            ad.DeletedByAdminId = string.IsNullOrWhiteSpace(actorAdminId) ? null : actorAdminId;
            ad.UpdatedAt = now;

            await _db.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(managedImage))
            {
                await _fileStorage.DeletePhotoAsync(managedImage, CancellationToken.None);
            }

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error deleting ad '{AdId}'", adId));
        }
    }

    private async Task<(string? CategoryId, string? Error)> ValidateCategoryAsync(string? rawCategoryId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawCategoryId))
        {
            return (null, null);
        }

        var categoryId = rawCategoryId.Trim();
        var exists = await _db.TblArticleCategories
            .AsNoTracking()
            .AnyAsync(c => c.ArticleCategoryId == categoryId, ct);

        return exists ? (categoryId, null) : (null, "Selected article category does not exist.");
    }

    private static AdResModel MapAd(TblAd ad) => new()
    {
        AdId = ad.AdId,
        Title = ad.Title,
        ImageUrl = ad.ImageUrl,
        TargetUrl = ad.TargetUrl,
        Placement = ad.Placement,
        ArticleCategoryId = ad.ArticleCategoryId,
        StartDate = ad.StartDate,
        EndDate = ad.EndDate,
        IsActive = ad.IsActive,
        ClickCount = ad.ClickCount,
        ImpressionCount = ad.ImpressionCount,
        CreatedAt = ad.CreatedAt
    };

    private static bool IsSafeHttpsUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && !string.IsNullOrWhiteSpace(uri.Host);

    private static bool IsManagedUploadPath(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)
        && !value.Contains("..", StringComparison.Ordinal);

    private static bool IsSafeImageUrl(string value) =>
        IsManagedUploadPath(value) || IsSafeHttpsUrl(value);
}
