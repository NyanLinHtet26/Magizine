using System.ComponentModel.DataAnnotations;
using Magizine.Shared.Models.Paging;

namespace MagizineAdmin.Api.Features.RequestArticle;

public sealed class WritingPitchesReqModel
{
    public int Page { get; set; } = PageRequest.DefaultPage;

    public int PageSize { get; set; } = 20;
}

public sealed class WritingPitchResModel
{
    public string RequestArticleId { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string? Body { get; set; }

    public string? CategoryName { get; set; }

    public string Status { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class WritingAccountResModel
{
    public string ReaderId { get; set; } = null!;

    public string ReaderName { get; set; } = null!;

    public string Email { get; set; } = null!;

    public bool IsEmailVerified { get; set; }

    public bool WritingOpen { get; set; }

    public int PendingPitchCount { get; set; }

    public List<WritingPitchResModel> Pitches { get; set; } = [];
}

public sealed class OpenWritingReqModel
{
    [Required]
    [StringLength(26)]
    public string ReaderId { get; set; } = null!;

    /// <summary>The specific pending pitch selected for either Open or Decline.</summary>
    [Required]
    [StringLength(26)]
    public string RequestArticleId { get; set; } = null!;

    /// <summary>Open grants writing and keeps other pending pitches. Decline declines only the selected pitch.</summary>
    [Required]
    [StringLength(20)]
    public string Decision { get; set; } = null!;
}
