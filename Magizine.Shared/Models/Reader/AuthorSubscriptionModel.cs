using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Reader;

public sealed class AuthorSubscriptionReqModel
{
    [Required(ErrorMessage = "AuthorId is required.")]
    [StringLength(26, MinimumLength = 26, ErrorMessage = "AuthorId must be a valid 26-character ULID.")]
    public string AuthorId { get; set; } = null!;
}

public sealed class AuthorSubscriptionListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

public sealed class FollowedAuthorResModel
{
    public string AuthorId { get; set; } = null!;
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public string? PhotoUrl { get; set; }
    public string? Bio { get; set; }
    public DateTimeOffset SubscribedAt { get; set; }
}

public sealed class AuthorSubscriptionResModel
{
    public string AuthorId { get; set; } = null!;
    public bool IsSubscribed { get; set; }
    public int SubscriberCount { get; set; }
    public string Message { get; set; } = null!;
}
