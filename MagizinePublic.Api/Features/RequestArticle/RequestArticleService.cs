using System.Text;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Notifications;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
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
    private readonly TimeProvider _timeProvider;

    private string? AuthorizedReaderId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public RequestArticleService(
        MagizineDbContext db,
        PasswordHasher passwordHasher,
        IHttpContextAccessor httpContextAccessor,
        ILogger<RequestArticleService> logger,
        TimeProvider? timeProvider = null)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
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

            if (await WritingIsOpenAsync(reader.ReaderId, ct))
            {
                return Result<string>.Error(JsonResource.Validation, "Writing is already open on this account. Draft from your desk.");
            }

            var title = req.ProposedTitle?.Trim() ?? "";
            var body = req.PitchBody?.Trim() ?? "";

            if (title.Length is < 1 or > 200)
            {
                return Result<string>.Error(JsonResource.Validation, "Enter a title.");
            }

            if (body.Length is < 1 or > 5000)
            {
                return Result<string>.Error(JsonResource.Validation, "Describe the story you want to write.");
            }

            var categoryId = await ResolveCategoryIdAsync(req.ArticleCategoryId, ct);
            if (categoryId is null)
            {
                return Result<string>.Error(JsonResource.Validation, "Choose a section the magazine still publishes.");
            }

            var authorId = await EnsureLettersDeskAsync(ct);
            var now = _timeProvider.GetUtcNow();
            var requestArticleId = Ulid.NewUlid().ToString();
            var slug = await UniqueSlugAsync(ArticleSlugHelper.EnsureNotReserved(Slugify(title)), ct);

            var readerName = $"{reader.FirstName} {reader.LastName}".Trim();

            _db.TblRequestArticles.Add(new TblRequestArticle
            {
                RequestArticleId = requestArticleId,
                Title = title,
                SubTitle = readerName,
                Slug = slug,
                Body = body,
                ArticleCategoryId = categoryId,
                AuthorId = authorId,
                ReaderId = reader.ReaderId,
                Status = EnumRequestArticleStatus.Pitched.ToDbString(),
                SubmittedAt = now,
                ReviewVersion = Ulid.NewUlid().ToString(),
                CreatedAt = now,
                IsDeleted = false
            });

            await NotificationWriter.StageForActiveStaffAsync(
                _db,
                _timeProvider,
                "New pitch received",
                $"{(string.IsNullOrWhiteSpace(readerName) ? "A reader" : readerName)} pitched \"{title}\".",
                EnumNotificationType.RequestArticle,
                EnumRelatedEntityType.RequestArticle,
                requestArticleId,
                ct);

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success(requestArticleId);
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error saving a public pitch"));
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
            return Result<List<MyPitchResModel>>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error listing pitches"));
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

    private Task<bool> WritingIsOpenAsync(string readerId, CancellationToken ct)
    {
        return _db.TblAuthors.AsNoTracking().AnyAsync(
            author => author.ReaderId == readerId && author.IsApproved && author.IsActive,
            ct);
    }

    private async Task<string?> ResolveCategoryIdAsync(string? requestedId, CancellationToken ct)
    {
        var trimmed = requestedId?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            var exists = await _db.TblArticleCategories
                .AnyAsync(category => category.ArticleCategoryId == trimmed, ct);
            return exists ? trimmed : null;
        }

        return await _db.TblArticleCategories
            .OrderBy(category => category.SortOrder)
            .Select(category => category.ArticleCategoryId)
            .FirstOrDefaultAsync(ct);
    }

    private async Task<string> EnsureLettersDeskAsync(CancellationToken ct)
    {
        var existingId = await _db.TblAuthors
            .AsNoTracking()
            .Where(author => author.Slug == LettersDeskSlug)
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
            CreatedAt = _timeProvider.GetUtcNow()
        };

        _db.TblAuthors.Add(author);
        try
        {
            await _db.SaveChangesAsync(ct);
            return author.AuthorId;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            _db.Entry(author).State = EntityState.Detached;
            var racedId = await _db.TblAuthors
                .AsNoTracking()
                .Where(existing => existing.Slug == LettersDeskSlug)
                .Select(existing => existing.AuthorId)
                .FirstOrDefaultAsync(ct);

            if (!string.IsNullOrEmpty(racedId))
            {
                return racedId;
            }

            throw;
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
        => (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
           || (ex.InnerException?.Message.Contains("UNIQUE KEY", StringComparison.OrdinalIgnoreCase) == true)
           || (ex.InnerException?.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) == true);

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
