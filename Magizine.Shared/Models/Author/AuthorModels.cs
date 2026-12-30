using System.ComponentModel.DataAnnotations;
using Magizine.Shared.Models.Paging;

namespace Magizine.Shared.Models.Author;

public sealed class AuthorResModel
{
    public string AuthorId { get; set; } = null!;
    public string? ReaderId { get; set; }
    public bool WritingOpen { get; set; }
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string? Title { get; set; }
    public string? Bio { get; set; }
    public string? PhotoUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public string? TwitterUrl { get; set; }
    public string? WebsiteUrl { get; set; }
    public string Slug { get; set; } = null!;
    public bool IsApproved { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class AuthorDetailReqModel
{
    [Required]
    [StringLength(26)]
    public string AuthorId { get; set; } = null!;
}

public sealed class CreateAuthorReqModel
{
    [Required]
    [StringLength(50)]
    public string FirstName { get; set; } = null!;

    [Required]
    [StringLength(50)]
    public string LastName { get; set; } = null!;

    [Required]
    [EmailAddress]
    [StringLength(100)]
    public string Email { get; set; } = null!;

    [StringLength(100)]
    public string? Title { get; set; }

    [StringLength(500)]
    public string? Bio { get; set; }

    [StringLength(300)]
    public string? PhotoUrl { get; set; }

    [StringLength(300)]
    public string? InstagramUrl { get; set; }

    [StringLength(300)]
    public string? TwitterUrl { get; set; }

    [StringLength(300)]
    public string? WebsiteUrl { get; set; }

    /// <summary>Optional 26-char Reader ULID to explicitly link writing access on the unified Public account.</summary>
    [StringLength(26)]
    public string? ReaderId { get; set; }
}

public sealed class UpdateAuthorReqModel
{
    [Required]
    [StringLength(26)]
    public string AuthorId { get; set; } = null!;

    [Required]
    [StringLength(50)]
    public string FirstName { get; set; } = null!;

    [Required]
    [StringLength(50)]
    public string LastName { get; set; } = null!;

    [Required]
    [EmailAddress]
    [StringLength(100)]
    public string Email { get; set; } = null!;

    [StringLength(100)]
    public string? Title { get; set; }

    [StringLength(500)]
    public string? Bio { get; set; }

    [StringLength(300)]
    public string? PhotoUrl { get; set; }

    [StringLength(300)]
    public string? InstagramUrl { get; set; }

    [StringLength(300)]
    public string? TwitterUrl { get; set; }

    [StringLength(300)]
    public string? WebsiteUrl { get; set; }
}

public sealed class ChangeAuthorStatusReqModel
{
    [Required]
    [StringLength(26)]
    public string AuthorId { get; set; } = null!;

    public bool IsApproved { get; set; }
    public bool IsActive { get; set; }
}

public sealed class LinkAuthorReaderReqModel
{
    [Required]
    [StringLength(26)]
    public string AuthorId { get; set; } = null!;

    [Required]
    [StringLength(26)]
    public string ReaderId { get; set; } = null!;
}

public sealed class AuthorListReqModel
{
    public int Page { get; set; } = PageRequest.DefaultPage;
    public int PageSize { get; set; } = PageRequest.DefaultPageSize;
    public string? SearchKeyword { get; set; } // To search by Name or Email
    public bool? IsApproved { get; set; } // Optional filter
    public bool? IsActive { get; set; } // Optional filter
}

public sealed class ReaderCandidateListReqModel
{
    public int Page { get; set; } = PageRequest.DefaultPage;
    public int PageSize { get; set; } = PageRequest.DefaultPageSize;

    [Required]
    [StringLength(100)]
    public string SearchKeyword { get; set; } = null!;
}

public sealed class ReaderCandidateResModel
{
    public string ReaderId { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string Email { get; set; } = null!;
    public bool IsEmailVerified { get; set; }
    public string? LinkedAuthorId { get; set; }
}
