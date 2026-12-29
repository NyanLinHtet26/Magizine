using Magizine.DataBase;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Dashboard;

public sealed class DashboardService
{
    private const string YangonTimeZoneId = "Asia/Yangon";
    private static readonly TimeSpan YangonOffset = new(6, 30, 0);

    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DashboardService> _logger;

    public DashboardService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<DashboardService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<DashboardSummaryResModel>> GetSummaryAsync(
        DashboardSummaryReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var nowYangon = _timeProvider.GetUtcNow().ToOffset(YangonOffset);
            var selectedYear = req.Year is >= 2000 and <= 2100 ? req.Year.Value : nowYangon.Year;
            var selectedMonth = req.Month is >= 1 and <= 12 ? req.Month.Value : nowYangon.Month;

            var publishedStatus = EnumArticleStatus.Published.ToDbString();
            var submittedStatus = EnumRequestArticleStatus.Submitted.ToDbString();
            var rejectedStatus = EnumRequestArticleStatus.Rejected.ToDbString();
            var pitchedStatus = EnumRequestArticleStatus.Pitched.ToDbString();

            var publishedArticles = await _db.TblArticles
                .AsNoTracking()
                .Where(a => a.Status == publishedStatus)
                .Select(a => new
                {
                    a.ArticleCategoryId,
                    CategoryName = a.ArticleCategory.Name,
                    a.AuthorId,
                    AuthorFirstName = a.Author.FirstName,
                    AuthorLastName = a.Author.LastName,
                    PublishedAt = a.PublishedAt ?? a.CreatedAt
                })
                .ToListAsync(ct);

            var requests = await _db.TblRequestArticles
                .AsNoTracking()
                .Select(r => new
                {
                    r.Status,
                    EventAt = r.ReviewedAt ?? r.SubmittedAt ?? r.CreatedAt
                })
                .ToListAsync(ct);

            var yearsSet = new HashSet<int> { nowYangon.Year, selectedYear };
            foreach (var item in publishedArticles)
            {
                yearsSet.Add(item.PublishedAt.ToOffset(YangonOffset).Year);
            }

            var publishedInYear = publishedArticles
                .Where(a => a.PublishedAt.ToOffset(YangonOffset).Year == selectedYear)
                .ToList();

            var publishedThisMonth = publishedInYear
                .Count(a => a.PublishedAt.ToOffset(YangonOffset).Month == selectedMonth);

            var months = new List<DashboardMonthCount>(12);
            for (var month = 1; month <= 12; month++)
            {
                var monthPublished = publishedInYear
                    .Count(a => a.PublishedAt.ToOffset(YangonOffset).Month == month);
                var monthSubmitted = requests.Count(r =>
                    r.Status == submittedStatus
                    && r.EventAt.ToOffset(YangonOffset).Year == selectedYear
                    && r.EventAt.ToOffset(YangonOffset).Month == month);
                var monthRejected = requests.Count(r =>
                    r.Status == rejectedStatus
                    && r.EventAt.ToOffset(YangonOffset).Year == selectedYear
                    && r.EventAt.ToOffset(YangonOffset).Month == month);

                months.Add(new DashboardMonthCount
                {
                    Year = selectedYear,
                    Month = month,
                    PublishedCount = monthPublished,
                    SubmittedCount = monthSubmitted,
                    RejectedCount = monthRejected
                });
            }

            var categories = publishedInYear
                .GroupBy(a => new { a.ArticleCategoryId, a.CategoryName })
                .Select(g => new DashboardCategoryCount
                {
                    ArticleCategoryId = g.Key.ArticleCategoryId,
                    CategoryName = g.Key.CategoryName,
                    PublishedCount = g.Count()
                })
                .OrderByDescending(c => c.PublishedCount)
                .ThenBy(c => c.CategoryName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var authors = publishedInYear
                .GroupBy(a => new { a.AuthorId, a.AuthorFirstName, a.AuthorLastName })
                .Select(g => new DashboardAuthorCount
                {
                    AuthorId = g.Key.AuthorId,
                    AuthorName = $"{g.Key.AuthorFirstName} {g.Key.AuthorLastName}".Trim(),
                    PublishedCount = g.Count(),
                    LastPublishedAt = g.Max(x => (DateTimeOffset?)x.PublishedAt)
                })
                .OrderByDescending(a => a.PublishedCount)
                .ThenByDescending(a => a.LastPublishedAt)
                .ToList();

            return Result<DashboardSummaryResModel>.Success(new DashboardSummaryResModel
            {
                TimeZone = YangonTimeZoneId,
                Year = selectedYear,
                Month = selectedMonth,
                PublishedThisMonth = publishedThisMonth,
                PublishedThisYear = publishedInYear.Count,
                WaitingReviewCount = requests.Count(r => r.Status == submittedStatus),
                ReturnedCount = requests.Count(r => r.Status == rejectedStatus),
                OpenPitchCount = requests.Count(r => r.Status == pitchedStatus),
                Years = yearsSet.OrderByDescending(y => y).ToList(),
                Months = months,
                Categories = categories,
                Authors = authors
            });
        }
        catch (Exception ex)
        {
            return Result<DashboardSummaryResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error computing admin dashboard summary"));
        }
    }
}
