namespace MagizinePublic.Api.Features.RequestArticle;

/// <summary>
/// Anonymous letter from the public site. The editorial desk reads it as a submitted article.
/// </summary>
public sealed class SubmitPitchReqModel
{
    public string PitcherName { get; set; } = null!;

    public string PitcherEmail { get; set; } = null!;

    public string? ProposedTitle { get; set; }

    public string PitchBody { get; set; } = null!;

    public string? ArticleCategoryId { get; set; }
}
