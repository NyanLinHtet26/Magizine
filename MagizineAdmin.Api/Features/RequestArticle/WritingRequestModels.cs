namespace MagizineAdmin.Api.Features.RequestArticle;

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

    public bool WritingOpen { get; set; }

    public List<WritingPitchResModel> Pitches { get; set; } = [];
}

public sealed class OpenWritingReqModel
{
    public string ReaderId { get; set; } = null!;

    /// <summary>The pitch that becomes the first draft. Required when Decision is Open.</summary>
    public string? RequestArticleId { get; set; }

    /// <summary>Open grants writing and keeps the other pitches. Decline turns waiting pitches away.</summary>
    public string Decision { get; set; } = null!;
}
