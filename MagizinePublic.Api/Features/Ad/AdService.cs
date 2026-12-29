using Magizine.DataBase;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.Ad;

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

    public async Task<Result<List<PublicAdResModel>>> ListActiveAsync(
        PublicAdListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var now = _timeProvider.GetUtcNow();
            var query = _db.TblAds
                .AsNoTracking()
                .Where(a => a.IsActive
                    && (a.StartDate == null || a.StartDate <= now)
                    && (a.EndDate == null || a.EndDate >= now));

            if (!string.IsNullOrWhiteSpace(req.Placement))
            {
                if (!req.Placement.TryToEnum(out EnumAdPlacement parsedPlacement))
                {
                    return Result<List<PublicAdResModel>>.Success([]);
                }

                var placementDb = parsedPlacement.ToDbString();
                query = query.Where(a => a.Placement == placementDb);
            }

            if (!string.IsNullOrWhiteSpace(req.ArticleCategoryId))
            {
                var catId = req.ArticleCategoryId.Trim();
                // Category-specific ads OR global ads (ArticleCategoryId == null) are eligible.
                query = query.Where(a => a.ArticleCategoryId == null || a.ArticleCategoryId == catId);
            }

            var items = await query
                .OrderByDescending(a => a.ArticleCategoryId != null)
                .ThenByDescending(a => a.CreatedAt)
                .Select(a => new PublicAdResModel
                {
                    AdId = a.AdId,
                    Title = a.Title,
                    ImageUrl = a.ImageUrl,
                    TargetUrl = a.TargetUrl,
                    Placement = a.Placement,
                    ArticleCategoryId = a.ArticleCategoryId
                })
                .ToListAsync(ct);

            return Result<List<PublicAdResModel>>.Success(items);
        }
        catch (Exception ex)
        {
            return Result<List<PublicAdResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing active public ads"));
        }
    }

    public Task<Result<bool>> RecordImpressionAsync(string adId, CancellationToken ct = default) =>
        IncrementCounterAsync(adId, isClick: false, ct);

    public Task<Result<bool>> RecordClickAsync(string adId, CancellationToken ct = default) =>
        IncrementCounterAsync(adId, isClick: true, ct);

    private async Task<Result<bool>> IncrementCounterAsync(string adId, bool isClick, CancellationToken ct)
    {
        try
        {
            var normalizedId = adId?.Trim();
            if (string.IsNullOrWhiteSpace(normalizedId))
            {
                return Result<bool>.Error(JsonResource.NotExist, "Ad not found.");
            }

            var now = _timeProvider.GetUtcNow();
            var isRelational = _db.Database.IsRelational()
                && !string.Equals(_db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal);

            if (isRelational)
            {
                var affected = isClick
                    ? await _db.Database.ExecuteSqlInterpolatedAsync($@"
                        UPDATE dbo.Tbl_Ads
                        SET ClickCount = ClickCount + 1
                        WHERE AdId = {normalizedId}
                          AND IsDeleted = 0
                          AND IsActive = 1
                          AND (StartDate IS NULL OR StartDate <= {now})
                          AND (EndDate IS NULL OR EndDate >= {now});", ct)
                    : await _db.Database.ExecuteSqlInterpolatedAsync($@"
                        UPDATE dbo.Tbl_Ads
                        SET ImpressionCount = ImpressionCount + 1
                        WHERE AdId = {normalizedId}
                          AND IsDeleted = 0
                          AND IsActive = 1
                          AND (StartDate IS NULL OR StartDate <= {now})
                          AND (EndDate IS NULL OR EndDate >= {now});", ct);

                if (affected == 0)
                {
                    return Result<bool>.Error(JsonResource.NotExist, "Ad not found.");
                }

                return Result<bool>.Success(true);
            }

            var ad = await _db.TblAds.FirstOrDefaultAsync(
                a => a.AdId == normalizedId
                     && a.IsActive
                     && (a.StartDate == null || a.StartDate <= now)
                     && (a.EndDate == null || a.EndDate >= now),
                ct);

            if (ad is null)
            {
                return Result<bool>.Error(JsonResource.NotExist, "Ad not found.");
            }

            if (isClick)
            {
                ad.ClickCount += 1;
            }
            else
            {
                ad.ImpressionCount += 1;
            }

            await _db.SaveChangesAsync(ct);
            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error recording ad {Kind} for '{AdId}'", isClick ? "click" : "impression", adId));
        }
    }
}
