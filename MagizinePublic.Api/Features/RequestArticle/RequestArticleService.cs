using System.Text;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace MagizinePublic.Api.Features.RequestArticle;

public sealed class RequestArticleService
{
    private const string LettersDeskSlug = "letters-desk";
    private const string LettersDeskEmail = "letters-desk@room252.invalid";

    private readonly MagizineDbContext _db;
    private readonly PasswordHasher _passwordHasher;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<RequestArticleService> _logger;

    private string? AuthorizedReaderId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public RequestArticleService(
        MagizineDbContext db,
        PasswordHasher passwordHasher,
        IHttpContextAccessor httpContextAccessor,
        ILogger<RequestArticleService> logger)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    public async Task<Result<string>> SubmitPitchAsync(SubmitPitchReqModel req, CancellationToken ct = default)
    {
        try
        {
            var reader = await CurrentReaderAsync(ct);
            if (reader is null)
            {
                return Result<string>.Error(JsonResource.Unauthorized, "Sign in before you send a pitch.");
            }

            if (await WritingIsOpenAsync(reader.Email, ct))
            {
                return Result<string>.Error("ME#400", "Writing is already open on this account. Draft from your desk.");
            }

            var title = req.ProposedTitle?.Trim() ?? "";
            var body = req.PitchBody?.Trim() ?? "";

            if (title.Length is < 1 or > 200)
            {
                return Result<string>.Error("ME#400", "Enter a title.");
            }

            if (body.Length is < 1 or > 5000)
            {
                return Result<string>.Error("ME#400", "Describe the story you want to write.");
            }

            var categoryId = await ResolveCategoryIdAsync(req.ArticleCategoryId, ct);
            if (categoryId is null)
            {
                return Result<string>.Error("ME#400", "Choose a section the magazine still publishes.");
            }

            var authorId = await EnsureLettersDeskAsync(ct);
            var now = DateTimeOffset.UtcNow;
            var requestArticleId = Ulid.NewUlid().ToString();
            var slug = await UniqueSlugAsync(Slugify(title), ct);

            _db.TblRequestArticles.Add(new TblRequestArticle
            {
                RequestArticleId = requestArticleId,
                Title = title,
                SubTitle = $"{reader.FirstName} {reader.LastName}".Trim(),
                Slug = slug,
                Body = body,
                ArticleCategoryId = categoryId,
                AuthorId = authorId,
                ReaderId = reader.ReaderId,
                Status = EnumRequestArticleStatus.Pitched.ToDbString(),
                SubmittedAt = now,
                CreatedAt = now,
                IsDeleted = false
            });

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success(requestArticleId);
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, "ME#999", e => _logger.LogError(e, "Error saving a public pitch"));
        }
    }

    public async Task<Result<List<MyPitchResModel>>> ListMineAsync(CancellationToken ct = default)
    {
        try
        {
            var readerId = AuthorizedReaderId;
            if (string.IsNullOrWhiteSpace(readerId))
            {
                return Result<List<MyPitchResModel>>.Error(JsonResource.Unauthorized, "Sign in to see your pitches.");
            }

            var pitches = await _db.TblRequestArticles
                .AsNoTracking()
                .Where(pitch => pitch.ReaderId == readerId)
                .OrderByDescending(pitch => pitch.CreatedAt)
                .Select(pitch => new MyPitchResModel
                {
                    RequestArticleId = pitch.RequestArticleId,
                    Title = pitch.Title,
                    Status = pitch.Status,
                    CreatedAt = pitch.CreatedAt
                })
                .ToListAsync(ct);

            return Result<List<MyPitchResModel>>.Success(pitches);
        }
        catch (Exception ex)
        {
            return Result<List<MyPitchResModel>>.Error(ex, "ME#999", e => _logger.LogError(e, "Error listing pitches"));
        }
    }

    private async Task<TblReader?> CurrentReaderAsync(CancellationToken ct)
    {
        var readerId = AuthorizedReaderId;
        if (string.IsNullOrWhiteSpace(readerId))
        {
            return null;
        }

        return await _db.TblReaders.FirstOrDefaultAsync(
            reader => reader.ReaderId == readerId && reader.IsActive,
            ct);
    }

    private Task<bool> WritingIsOpenAsync(string email, CancellationToken ct)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return _db.TblAuthors.AsNoTracking().AnyAsync(
            author => author.Email == normalized && author.IsApproved && author.IsActive,
            ct);
    }

    private async Task<string?> ResolveCategoryIdAsync(string? requestedId, CancellationToken ct)
    {
        var trimmed = requestedId?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            var exists = await _db.TblArticleCategories
                .AnyAsync(category => category.ArticleCategoryId == trimmed && !category.IsDeleted, ct);
            return exists ? trimmed : null;
        }

        return await _db.TblArticleCategories
            .Where(category => !category.IsDeleted)
            .OrderBy(category => category.SortOrder)
            .Select(category => category.ArticleCategoryId)
            .FirstOrDefaultAsync(ct);
    }

    private async Task<string> EnsureLettersDeskAsync(CancellationToken ct)
    {
        var existingId = await _db.TblAuthors
            .Where(author => author.Slug == LettersDeskSlug && !author.IsDeleted)
            .Select(author => author.AuthorId)
            .FirstOrDefaultAsync(ct);

        if (!string.IsNullOrEmpty(existingId))
        {
            return existingId;
        }

        var author = new TblAuthor
        {
            AuthorId = Ulid.NewUlid().ToString(),
            FirstName = "Letters",
            LastName = "Desk",
            Email = LettersDeskEmail,
            PasswordHash = _passwordHasher.Hash(Guid.NewGuid().ToString("N")),
            Slug = LettersDeskSlug,
            Title = "Public pitches",
            IsApproved = false,
            IsActive = false,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.TblAuthors.Add(author);
        await _db.SaveChangesAsync(ct);
        return author.AuthorId;
    }

    private async Task<string> UniqueSlugAsync(string slug, CancellationToken ct)
    {
        var taken = await _db.TblRequestArticles.AnyAsync(
            article => article.Slug == slug && !article.IsDeleted,
            ct);
        if (!taken)
        {
            return slug;
        }

        return $"{slug}-{Ulid.NewUlid().ToString()[^5..].ToLowerInvariant()}";
    }

    private static string Slugify(string input)
    {
        var result = new StringBuilder(input.Length);
        var previousWasHyphen = true;

        foreach (var character in input.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character))
            {
                result.Append(character);
                previousWasHyphen = false;
            }
            else if (!previousWasHyphen)
            {
                result.Append('-');
                previousWasHyphen = true;
            }
        }

        while (result.Length > 0 && result[^1] == '-')
        {
            result.Remove(result.Length - 1, 1);
        }

        return result.Length == 0 ? "pitch" : result.ToString();
    }
}
