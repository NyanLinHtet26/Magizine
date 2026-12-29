using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Office;

public sealed class NewsletterListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;

    [StringLength(100)]
    public string? SearchKeyword { get; set; }

    public bool? IsActive { get; set; }
}

public sealed class NewsletterSubscriberResModel
{
    public string NewsletterId { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string? FullName { get; set; }
    public DateTimeOffset SubscribedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public bool IsActive { get; set; }
}

public sealed class PublicNewsletterSubscribeReqModel
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [StringLength(100)]
    public string Email { get; set; } = null!;

    [StringLength(100)]
    public string? FullName { get; set; }
}

public sealed class NewsletterTokenReqModel
{
    [Required(ErrorMessage = "Token is required.")]
    [StringLength(256)]
    public string Token { get; set; } = null!;
}
