namespace MagizinePublic.Api.Features.RequestArticle;

/// <summary>
/// A story idea from the signed-in magazine account. Name and email come from that account.
/// </summary>
public sealed class SubmitPitchReqModel
{
    public string? ProposedTitle { get; set; }

    public string PitchBody { get; set; } = null!;

    public string? ArticleCategoryId { get; set; }
}

public sealed class MyPitchResModel
{
    public string RequestArticleId { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string Status { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}
