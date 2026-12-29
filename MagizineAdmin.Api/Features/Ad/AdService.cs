using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Paging;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Ad;

public sealed class AdService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AdService> _logger;

    public AdService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<AdService> logger)
    {
        _db = db;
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

    public async Task<Result<AdResModel>> CreateAsync(
        CreateAdReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            if (!req.Placement.TryToEnum(out EnumAdPlacement parsedPlacement))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    $"Invalid ad placement '{req.Placement}'.");
            }

            var targetUrl = req.TargetUrl.Trim();
            if (!IsSafeExternalHttpUrl(targetUrl))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "TargetUrl must be an absolute http:// or https:// URL.");
            }

            var imageUrl = string.IsNullOrWhiteSpace(req.ImageUrl) ? string.Empty : req.ImageUrl.Trim();
            if (imageUrl.Length > 0 && !IsSafeImageUrl(imageUrl))
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "ImageUrl must be a /uploads/... path or an http:// or https:// URL.");
            }

            if (req.StartDate.HasValue && req.EndDate.HasValue && req.EndDate.Value <= req.StartDate.Value)
            {
                return Result<AdResModel>.Error(
                    JsonResource.Validation,
                    "EndDate must be later than StartDate.");
            }

            string? categoryId = null;
            if (!string.IsNullOrWhiteSpace(req.ArticleCategoryId))
            {
                categoryId = req.ArticleCategoryId.Trim();
                var categoryExists = await _db.TblArticleCategories
                    .AsNoTracking()
                    .AnyAsync(c => c.ArticleCategoryId == categoryId, ct);

                if (!categoryExists)
                {
                    return Result<AdResModel>.Error(
                        JsonResource.Validation,
                        "Selected article category does not exist.");
                }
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

            return Result<AdResModel>.Success(new AdResModel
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
            });
        }
        catch (Exception ex)
        {
            return Result<AdResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error creating ad '{Title}'", req.Title));
        }
    }

    private static bool IsSafeExternalHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrWhiteSpace(uri.Host);

    private static bool IsSafeImageUrl(string value)
    {
        if (value.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)
            && !value.Contains("..", StringComparison.Ordinal))
        {
            return true;
        }

        return IsSafeExternalHttpUrl(value);
    }
}
