using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Office;

public sealed class SetTrendingReqModel
{
    [Required(ErrorMessage = "ArticleId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string ArticleId { get; set; } = null!;

    public DateTimeOffset? EndsAt { get; set; }
}

public sealed class TrendingScoreResModel
{
    public string ArticleId { get; set; } = null!;
    public string Title { get; set; } = null!;
    public int Score { get; set; }
    public int ViewCount { get; set; }
    public int SaveCount { get; set; }
}

public sealed class TrendingDetailResModel
{
    public string? ArticleId { get; set; }
    public string? Title { get; set; }
    public string? Slug { get; set; }
    public bool IsAutomatic { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public List<TrendingScoreResModel> Scores { get; set; } = [];
}
