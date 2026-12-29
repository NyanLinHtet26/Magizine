using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Office;

public sealed class AdListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

public sealed class CreateAdReqModel
{
    [Required(ErrorMessage = "Title is required.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Title must be between 2 and 150 characters.")]
    public string Title { get; set; } = null!;

    [StringLength(300)]
    public string? ImageUrl { get; set; }

    [Required(ErrorMessage = "Target URL is required.")]
    [StringLength(300)]
    public string TargetUrl { get; set; } = null!;

    [Required(ErrorMessage = "Placement is required.")]
    [StringLength(50)]
    public string Placement { get; set; } = null!;

    [StringLength(26)]
    public string? ArticleCategoryId { get; set; }

    public DateTimeOffset? StartDate { get; set; }
    public DateTimeOffset? EndDate { get; set; }
}

public sealed class AdResModel
{
    public string AdId { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string ImageUrl { get; set; } = null!;
    public string? TargetUrl { get; set; }
    public string Placement { get; set; } = null!;
    public string? ArticleCategoryId { get; set; }
    public DateTimeOffset? StartDate { get; set; }
    public DateTimeOffset? EndDate { get; set; }
    public bool IsActive { get; set; }
    public int ClickCount { get; set; }
    public int ImpressionCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
