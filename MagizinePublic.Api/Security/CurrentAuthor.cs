namespace MagizinePublic.Api.Security;

/// <summary>
/// Exposes the resolved <c>Tbl_Author.AuthorId</c> for a Public reader whose writing desk
/// has been authorized by <see cref="AuthorDeskAuthorizationHandler"/>, without mutating the
/// JWT principal's <c>sub</c> (<c>ReaderId</c>) claim.
/// </summary>
public interface ICurrentAuthor
{
    string AuthorId { get; }
}

public sealed class CurrentAuthor : ICurrentAuthor
{
    private string? _authorId;

    public string AuthorId =>
        _authorId ?? throw new InvalidOperationException("Current author desk has not been authorized for this request.");

    internal void SetAuthorId(string authorId)
    {
        _authorId = authorId;
    }
}
