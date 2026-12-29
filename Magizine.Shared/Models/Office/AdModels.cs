using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace Magizine.Shared.Models.Office;

public sealed class AdListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

public sealed class AdIdReqModel
{
    [Required(ErrorMessage = "AdId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string AdId { get; set; } = null!;
}

public sealed class ChangeAdStatusReqModel
{
    [Required(ErrorMessage = "AdId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string AdId { get; set; } = null!;

    public bool IsActive { get; set; }
}

public sealed class PublicAdListReqModel
{
    [StringLength(50)]
    public string? Placement { get; set; }

    [StringLength(26)]
    public string? ArticleCategoryId { get; set; }
}

public sealed class CreateAdReqModel
{
    [Required(ErrorMessage = "Title is required.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Title must be between 2 and 150 characters.")]
    public string Title { get; set; } = null!;

    [StringLength(300)]
    public string? ImageUrl { get; set; }

    public IFormFile? Image { get; set; }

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

public sealed class UpdateAdReqModel
{
    [Required(ErrorMessage = "AdId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string AdId { get; set; } = null!;

    [Required(ErrorMessage = "Title is required.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Title must be between 2 and 150 characters.")]
    public string Title { get; set; } = null!;

    [StringLength(300)]
    public string? ImageUrl { get; set; }

    public IFormFile? Image { get; set; }

    public bool RemoveImage { get; set; }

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

    public bool? IsActive { get; set; }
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

/// <summary>
/// Publicly visible ad placement DTO returned by <c>GET /api/public/ad/list</c>.
/// Deliberately omits <c>ClickCount</c> and <c>ImpressionCount</c>.
/// </summary>
public sealed class PublicAdResModel
{
    public string AdId { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string ImageUrl { get; set; } = null!;
    public string? TargetUrl { get; set; }
    public string Placement { get; set; } = null!;
    public string? ArticleCategoryId { get; set; }
}
