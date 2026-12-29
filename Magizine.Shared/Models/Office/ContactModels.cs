using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Office;

public sealed class ContactListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public bool? IsRead { get; set; }
}

public sealed class ContactIdReqModel
{
    [Required(ErrorMessage = "ContactMessageId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string ContactMessageId { get; set; } = null!;
}

public sealed class ContactMessageResModel
{
    public string ContactMessageId { get; set; } = null!;
    public string SenderName { get; set; } = null!;
    public string SenderEmail { get; set; } = null!;
    public string? Subject { get; set; }
    public string MessageBody { get; set; } = null!;
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PublicContactSubmitReqModel
{
    [Required(ErrorMessage = "Sender name is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Sender name must be between 2 and 100 characters.")]
    public string SenderName { get; set; } = null!;

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [StringLength(100)]
    public string SenderEmail { get; set; } = null!;

    [StringLength(200)]
    public string? Subject { get; set; }

    [Required(ErrorMessage = "Message is required.")]
    [StringLength(5000, MinimumLength = 5, ErrorMessage = "Message must be between 5 and 5000 characters.")]
    public string MessageBody { get; set; } = null!;

    /// <summary>Hidden honeypot field for bots. Real visitors leave this blank.</summary>
    [StringLength(200)]
    public string? Website { get; set; }
}
