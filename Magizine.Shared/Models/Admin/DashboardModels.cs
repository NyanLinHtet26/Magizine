namespace Magizine.Shared.Models.Admin;

public sealed class DashboardSummaryReqModel
{
    public int? Year { get; set; }
    public int? Month { get; set; }
}

public sealed class DashboardMonthCount
{
    public int Year { get; set; }
    public int Month { get; set; }
    public int PublishedCount { get; set; }
    public int SubmittedCount { get; set; }
    public int RejectedCount { get; set; }
}

public sealed class DashboardCategoryCount
{
    public string ArticleCategoryId { get; set; } = null!;
    public string CategoryName { get; set; } = null!;
    public int PublishedCount { get; set; }
}

public sealed class DashboardAuthorCount
{
    public string AuthorId { get; set; } = null!;
    public string AuthorName { get; set; } = null!;
    public int PublishedCount { get; set; }
    public DateTimeOffset? LastPublishedAt { get; set; }
}

public sealed class DashboardSummaryResModel
{
    public string TimeZone { get; set; } = "Asia/Yangon";
    public int Year { get; set; }
    public int Month { get; set; }
    public int PublishedThisMonth { get; set; }
    public int PublishedThisYear { get; set; }
    public int WaitingReviewCount { get; set; }
    public int ReturnedCount { get; set; }
    public int OpenPitchCount { get; set; }
    public string? WorkflowHistoryFrom { get; set; }
    public List<int> Years { get; set; } = [];
    public List<DashboardMonthCount> Months { get; set; } = [];
    public List<DashboardCategoryCount> Categories { get; set; } = [];
    public List<DashboardAuthorCount> Authors { get; set; } = [];
}
