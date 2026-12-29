using Magizine.DataBase;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Author;
using Magizine.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.Author;

public sealed class AuthorProfileService
{
    private readonly MagizineDbContext _db;
    private readonly IFileStorageService _fileStorage;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AuthorProfileService> _logger;

    public AuthorProfileService(
        MagizineDbContext db,
        IFileStorageService fileStorage,
        TimeProvider timeProvider,
        ILogger<AuthorProfileService> logger)
    {
        _db = db;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<PublicAuthorResModel>> GetPublicBySlugAsync(
        string slug,
        string? callerReaderId,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedSlug = slug?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(normalizedSlug))
            {
                return Result<PublicAuthorResModel>.Error(JsonResource.NotExist, "Author not found.");
            }

            var author = await _db.TblAuthors
                .AsNoTracking()
                .Where(a => a.Slug.ToLower() == normalizedSlug && a.IsApproved && a.IsActive)
                .Select(a => new
                {
                    a.AuthorId,
                    a.FirstName,
                    a.LastName,
                    a.Slug,
                    a.Title,
                    a.Bio,
                    a.PhotoUrl,
                    a.InstagramUrl,
                    a.TwitterUrl,
                    a.WebsiteUrl
                })
                .FirstOrDefaultAsync(ct);

            if (author is null)
            {
                return Result<PublicAuthorResModel>.Error(JsonResource.NotExist, "Author not found.");
            }

            var publishedStatus = EnumArticleStatus.Published.ToDbString();
            var storyCount = await _db.TblArticles
                .AsNoTracking()
                .CountAsync(a => a.AuthorId == author.AuthorId && a.Status == publishedStatus, ct);

            var isFollowing = false;
            if (!string.IsNullOrWhiteSpace(callerReaderId))
            {
                isFollowing = await _db.TblReaderAuthorSubscriptions
                    .AsNoTracking()
                    .AnyAsync(s => s.ReaderId == callerReaderId && s.AuthorId == author.AuthorId, ct);
            }

            return Result<PublicAuthorResModel>.Success(new PublicAuthorResModel
            {
                AuthorId = author.AuthorId,
                FirstName = author.FirstName,
                LastName = author.LastName,
                Slug = author.Slug,
                Title = author.Title,
                Bio = author.Bio,
                PhotoUrl = author.PhotoUrl,
                InstagramUrl = author.InstagramUrl,
                TwitterUrl = author.TwitterUrl,
                WebsiteUrl = author.WebsiteUrl,
                StoryCount = storyCount,
                IsFollowing = isFollowing
            });
        }
        catch (Exception ex)
        {
            return Result<PublicAuthorResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error loading public author profile for slug '{Slug}'", slug));
        }
    }

    public async Task<Result<AuthorProfileDetailResModel>> GetOwnProfileAsync(
        string authorId,
        CancellationToken ct = default)
    {
        try
        {
            var author = await _db.TblAuthors
                .AsNoTracking()
                .Where(a => a.AuthorId == authorId)
                .Select(a => new AuthorProfileDetailResModel
                {
                    AuthorId = a.AuthorId,
                    FirstName = a.FirstName,
                    LastName = a.LastName,
                    Slug = a.Slug,
                    Title = a.Title,
                    Bio = a.Bio,
                    PhotoUrl = a.PhotoUrl,
                    InstagramUrl = a.InstagramUrl,
                    TwitterUrl = a.TwitterUrl,
                    WebsiteUrl = a.WebsiteUrl
                })
                .FirstOrDefaultAsync(ct);

            if (author is null)
            {
                return Result<AuthorProfileDetailResModel>.Error(JsonResource.NotExist, "Author profile not found.");
            }

            return Result<AuthorProfileDetailResModel>.Success(author);
        }
        catch (Exception ex)
        {
            return Result<AuthorProfileDetailResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error loading own author profile '{AuthorId}'", authorId));
        }
    }

    public async Task<Result<AuthorProfileDetailResModel>> UpdateOwnProfileAsync(
        string authorId,
        UpdateAuthorDeskProfileReqModel req,
        CancellationToken ct = default)
    {
        var newlySavedFiles = new List<string>();
        try
        {
            var author = await _db.TblAuthors
                .FirstOrDefaultAsync(a => a.AuthorId == authorId && a.IsApproved && a.IsActive, ct);

            if (author is null)
            {
                return Result<AuthorProfileDetailResModel>.Error(JsonResource.NotExist, "Author profile not found.");
            }

            if (!IsOptionalSafeUrl(req.InstagramUrl)
                || !IsOptionalSafeUrl(req.TwitterUrl)
                || !IsOptionalSafeUrl(req.WebsiteUrl))
            {
                return Result<AuthorProfileDetailResModel>.Error(
                    JsonResource.Validation,
                    "Social and website links must be valid http:// or https:// URLs.");
            }

            string? supersededLocalPhoto = null;
            var previousPhotoUrl = author.PhotoUrl;

            if (req.Photo is not null)
            {
                var photoUpload = await _fileStorage.SavePhotoAsync(req.Photo, "authors", ct);
                if (photoUpload.IsError || string.IsNullOrWhiteSpace(photoUpload.Data))
                {
                    return Result<AuthorProfileDetailResModel>.Error(
                        photoUpload.RespCode,
                        photoUpload.RespDesp ?? "Portrait upload failed.");
                }

                newlySavedFiles.Add(photoUpload.Data);
                author.PhotoUrl = photoUpload.Data;

                if (IsManagedUploadPath(previousPhotoUrl))
                {
                    supersededLocalPhoto = previousPhotoUrl;
                }
            }
            else if (req.RemovePhoto)
            {
                author.PhotoUrl = null;
                if (IsManagedUploadPath(previousPhotoUrl))
                {
                    supersededLocalPhoto = previousPhotoUrl;
                }
            }

            if (req.Title is not null)
            {
                author.Title = string.IsNullOrWhiteSpace(req.Title) ? null : req.Title.Trim();
            }

            if (req.Bio is not null)
            {
                author.Bio = string.IsNullOrWhiteSpace(req.Bio) ? null : req.Bio.Trim();
            }

            if (req.InstagramUrl is not null)
            {
                author.InstagramUrl = string.IsNullOrWhiteSpace(req.InstagramUrl) ? null : req.InstagramUrl.Trim();
            }

            if (req.TwitterUrl is not null)
            {
                author.TwitterUrl = string.IsNullOrWhiteSpace(req.TwitterUrl) ? null : req.TwitterUrl.Trim();
            }

            if (req.WebsiteUrl is not null)
            {
                author.WebsiteUrl = string.IsNullOrWhiteSpace(req.WebsiteUrl) ? null : req.WebsiteUrl.Trim();
            }

            author.UpdatedAt = _timeProvider.GetUtcNow();
            await _db.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(supersededLocalPhoto))
            {
                await _fileStorage.DeletePhotoAsync(supersededLocalPhoto, CancellationToken.None);
            }

            return Result<AuthorProfileDetailResModel>.Success(new AuthorProfileDetailResModel
            {
                AuthorId = author.AuthorId,
                FirstName = author.FirstName,
                LastName = author.LastName,
                Slug = author.Slug,
                Title = author.Title,
                Bio = author.Bio,
                PhotoUrl = author.PhotoUrl,
                InstagramUrl = author.InstagramUrl,
                TwitterUrl = author.TwitterUrl,
                WebsiteUrl = author.WebsiteUrl
            });
        }
        catch (Exception ex)
        {
            await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None);
            return Result<AuthorProfileDetailResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error updating author profile '{AuthorId}'", authorId));
        }
    }

    private static bool IsOptionalSafeUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        return Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !string.IsNullOrWhiteSpace(uri.Host);
    }

    private static bool IsManagedUploadPath(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)
        && !value.Contains("..", StringComparison.Ordinal);
}
