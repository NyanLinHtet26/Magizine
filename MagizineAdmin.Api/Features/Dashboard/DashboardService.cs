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
    public const string WorkflowHistoryFromKey = "WorkflowHistoryFrom";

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

            var yearStartUtc = new DateTimeOffset(selectedYear, 1, 1, 0, 0, 0, YangonOffset).ToUniversalTime();
            var yearEndUtc = new DateTimeOffset(selectedYear + 1, 1, 1, 0, 0, 0, YangonOffset).ToUniversalTime();

            var monthStartYangon = new DateTimeOffset(selectedYear, selectedMonth, 1, 0, 0, 0, YangonOffset);
            var monthStartUtc = monthStartYangon.ToUniversalTime();
            var monthEndUtc = monthStartYangon.AddMonths(1).ToUniversalTime();

            var publishedStatus = EnumArticleStatus.Published.ToDbString();
            var submittedStatus = EnumRequestArticleStatus.Submitted.ToDbString();
            var rejectedStatus = EnumRequestArticleStatus.Rejected.ToDbString();
            var pitchedStatus = EnumRequestArticleStatus.Pitched.ToDbString();

            // 1. Publication timestamps strictly within the selected Asia/Yangon year
            var publishedYearTimestamps = await _db.TblArticles
                .AsNoTracking()
                .Where(a =>
                    a.Status == publishedStatus
                    && (a.PublishedAt ?? a.CreatedAt) >= yearStartUtc
                    && (a.PublishedAt ?? a.CreatedAt) < yearEndUtc)
                .Select(a => a.PublishedAt ?? a.CreatedAt)
                .ToListAsync(ct);

            // 2. Durable workflow events strictly within the selected Asia/Yangon year
            //    IgnoreQueryFilters preserves historical counts even if a draft was later deleted.
            var workflowYearEvents = await _db.TblRequestArticleWorkflowEvents
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.OccurredAt >= yearStartUtc && e.OccurredAt < yearEndUtc)
                .Select(e => new { e.EventType, e.OccurredAt })
                .ToListAsync(ct);

            // 3. Selected-month Categories & Authors grouped in SQL (matching PublishedThisMonth)
            var categories = await _db.TblArticles
                .AsNoTracking()
                .Where(a =>
                    a.Status == publishedStatus
                    && (a.PublishedAt ?? a.CreatedAt) >= monthStartUtc
                    && (a.PublishedAt ?? a.CreatedAt) < monthEndUtc)
                .GroupBy(a => new { a.ArticleCategoryId, CategoryName = a.ArticleCategory.Name })
                .Select(g => new DashboardCategoryCount
                {
                    ArticleCategoryId = g.Key.ArticleCategoryId,
                    CategoryName = g.Key.CategoryName,
                    PublishedCount = g.Count()
                })
                .OrderByDescending(c => c.PublishedCount)
                .ThenBy(c => c.CategoryName)
                .ToListAsync(ct);

            var authorRows = await _db.TblArticles
                .AsNoTracking()
                .Where(a =>
                    a.Status == publishedStatus
                    && (a.PublishedAt ?? a.CreatedAt) >= monthStartUtc
                    && (a.PublishedAt ?? a.CreatedAt) < monthEndUtc)
                .GroupBy(a => new
                {
                    a.AuthorId,
                    AuthorFirstName = a.Author.FirstName,
                    AuthorLastName = a.Author.LastName
                })
                .Select(g => new
                {
                    g.Key.AuthorId,
                    g.Key.AuthorFirstName,
                    g.Key.AuthorLastName,
                    PublishedCount = g.Count(),
                    LastPublishedAt = g.Max(x => (DateTimeOffset?)(x.PublishedAt ?? x.CreatedAt))
                })
                .OrderByDescending(a => a.PublishedCount)
                .ThenByDescending(a => a.LastPublishedAt)
                .ToListAsync(ct);

            var authors = authorRows
                .Select(a => new DashboardAuthorCount
                {
                    AuthorId = a.AuthorId,
                    AuthorName = $"{a.AuthorFirstName} {a.AuthorLastName}".Trim(),
                    PublishedCount = a.PublishedCount,
                    LastPublishedAt = a.LastPublishedAt
                })
                .ToList();

            // 4. Current live queue totals grouped in SQL (independent of selected month)
            var queueCounts = await _db.TblRequestArticles
                .AsNoTracking()
                .Where(r => r.Status == submittedStatus || r.Status == rejectedStatus || r.Status == pitchedStatus)
                .GroupBy(r => r.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Status, x => x.Count, StringComparer.Ordinal, ct);

            // 5. Available years from published catalog AND durable workflow events
            var yearsSet = new HashSet<int> { nowYangon.Year, selectedYear };

            var publishedBounds = await _db.TblArticles
                .AsNoTracking()
                .Where(a => a.Status == publishedStatus)
                .Select(a => a.PublishedAt ?? a.CreatedAt)
                .Distinct()
                .ToListAsync(ct);
            foreach (var ts in publishedBounds)
            {
                yearsSet.Add(ts.ToOffset(YangonOffset).Year);
            }

            var workflowTimestamps = await _db.TblRequestArticleWorkflowEvents
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Select(e => e.OccurredAt)
                .Distinct()
                .ToListAsync(ct);
            foreach (var ts in workflowTimestamps)
            {
                yearsSet.Add(ts.ToOffset(YangonOffset).Year);
            }

            // 6. WorkflowHistoryFrom coverage boundary (YYYY-MM-DD or null when full history is covered)
            var workflowHistoryFromRaw = await _db.TblAboutAndAppData
                .AsNoTracking()
                .Where(x => x.Key == WorkflowHistoryFromKey)
                .Select(x => x.Value)
                .FirstOrDefaultAsync(ct);

            var workflowHistoryFrom = string.IsNullOrWhiteSpace(workflowHistoryFromRaw)
                ? null
                : workflowHistoryFromRaw.Trim();

            var publishedByMonth = new int[13];
            foreach (var ts in publishedYearTimestamps)
            {
                var yangon = ts.ToOffset(YangonOffset);
                if (yangon.Year == selectedYear)
                {
                    publishedByMonth[yangon.Month]++;
                }
            }

            var submittedByMonth = new int[13];
            var rejectedByMonth = new int[13];
            foreach (var ev in workflowYearEvents)
            {
                var yangon = ev.OccurredAt.ToOffset(YangonOffset);
                if (yangon.Year != selectedYear)
                {
                    continue;
                }

                if (string.Equals(ev.EventType, submittedStatus, StringComparison.Ordinal))
                {
                    submittedByMonth[yangon.Month]++;
                }
                else if (string.Equals(ev.EventType, rejectedStatus, StringComparison.Ordinal))
                {
                    rejectedByMonth[yangon.Month]++;
                }
            }

            var months = new List<DashboardMonthCount>(12);
            for (var month = 1; month <= 12; month++)
            {
                months.Add(new DashboardMonthCount
                {
                    Year = selectedYear,
                    Month = month,
                    PublishedCount = publishedByMonth[month],
                    SubmittedCount = submittedByMonth[month],
                    RejectedCount = rejectedByMonth[month]
                });
            }

            return Result<DashboardSummaryResModel>.Success(new DashboardSummaryResModel
            {
                TimeZone = YangonTimeZoneId,
                Year = selectedYear,
                Month = selectedMonth,
                PublishedThisMonth = publishedByMonth[selectedMonth],
                PublishedThisYear = publishedYearTimestamps.Count,
                WaitingReviewCount = queueCounts.GetValueOrDefault(submittedStatus, 0),
                ReturnedCount = queueCounts.GetValueOrDefault(rejectedStatus, 0),
                OpenPitchCount = queueCounts.GetValueOrDefault(pitchedStatus, 0),
                WorkflowHistoryFrom = workflowHistoryFrom,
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
