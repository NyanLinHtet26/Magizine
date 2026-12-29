using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace Magizine.Shared.Models.Author;

/// <summary>
/// Publicly visible author profile returned by <c>GET /api/public/author/{slug}</c>.
/// Deliberately omits <c>Email</c> and any authentication metadata.
/// </summary>
public sealed class PublicAuthorResModel
{
    public string AuthorId { get; set; } = null!;
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public string? Title { get; set; }
    public string? Bio { get; set; }
    public string? PhotoUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public string? TwitterUrl { get; set; }
    public string? WebsiteUrl { get; set; }
    public int StoryCount { get; set; }
    public bool IsFollowing { get; set; }
}

/// <summary>
/// Authenticated author's own desk profile returned by <c>POST /api/public/author/profile/Detail</c>
/// and <c>POST /api/public/author/profile/Update</c>.
/// </summary>
public sealed class AuthorProfileDetailResModel
{
    public string AuthorId { get; set; } = null!;
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public string? Title { get; set; }
    public string? Bio { get; set; }
    public string? PhotoUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public string? TwitterUrl { get; set; }
    public string? WebsiteUrl { get; set; }
}

public sealed class UpdateAuthorDeskProfileReqModel
{
    [StringLength(100)]
    public string? Title { get; set; }

    [StringLength(500)]
    public string? Bio { get; set; }

    [StringLength(200)]
    public string? InstagramUrl { get; set; }

    [StringLength(200)]
    public string? TwitterUrl { get; set; }

    [StringLength(200)]
    public string? WebsiteUrl { get; set; }

    /// <summary>Optional portrait image uploaded via multipart/form-data (max 5 MB, JPEG/PNG/WebP).</summary>
    public IFormFile? Photo { get; set; }

    /// <summary>When true, removes the current portrait photo.</summary>
    public bool RemovePhoto { get; set; }
}
