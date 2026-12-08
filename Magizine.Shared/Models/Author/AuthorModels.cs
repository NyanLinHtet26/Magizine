using Magizine.Shared.Models.Paging;

namespace Magizine.Shared.Models.Author;

public sealed class AuthorResModel
{
    public string AuthorId { get; set; } = null!;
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
    public string AuthorId { get; set; } = null!;
}

public sealed class CreateAuthorReqModel
{
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string Password { get; set; } = null!;
    public string? Title { get; set; }
    public string? Bio { get; set; }
    public string? PhotoUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public string? TwitterUrl { get; set; }
    public string? WebsiteUrl { get; set; }
}

public sealed class UpdateAuthorReqModel
{
    public string AuthorId { get; set; } = null!;
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string? Title { get; set; }
    public string? Bio { get; set; }
    public string? PhotoUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public string? TwitterUrl { get; set; }
    public string? WebsiteUrl { get; set; }
}

public sealed class ChangeAuthorStatusReqModel
{
    public string AuthorId { get; set; } = null!;
    public bool IsApproved { get; set; }
    public bool IsActive { get; set; }
}

public sealed class AuthorListReqModel
{
    public int Page { get; set; } = PageRequest.DefaultPage;
    public int PageSize { get; set; } = PageRequest.DefaultPageSize;
    public string? SearchKeyword { get; set; } // To search by Name or Email
    public bool? IsApproved { get; set; } // Optional filter
    public bool? IsActive { get; set; } // Optional filter
}
