using System.Net.Mail;
using System.Text;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.Models;
using Magizine.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace MagizinePublic.Api.Features.RequestArticle;

public sealed class RequestArticleService
{
    private const string LettersDeskSlug = "letters-desk";
    private const string LettersDeskEmail = "letters-desk@room252.invalid";

    private readonly MagizineDbContext _db;
    private readonly PasswordHasher _passwordHasher;
    private readonly ILogger<RequestArticleService> _logger;

    public RequestArticleService(
        MagizineDbContext db,
        PasswordHasher passwordHasher,
        ILogger<RequestArticleService> logger)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _logger = logger;
    }

    public async Task<Result<string>> SubmitPitchAsync(SubmitPitchReqModel req, CancellationToken ct = default)
    {
        try
        {
            var name = req.PitcherName?.Trim() ?? "";
            var email = req.PitcherEmail?.Trim() ?? "";
            var title = req.ProposedTitle?.Trim() ?? "";
            var body = req.PitchBody?.Trim() ?? "";

            if (name.Length is < 1 or > 100)
            {
                return Result<string>.Error("ME#400", "Enter your name.");
            }

            if (!IsEmail(email) || email.Length > 100)
            {
                return Result<string>.Error("ME#400", "Enter a valid email address.");
            }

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
                SubTitle = $"From {name} · {email}",
                Slug = slug,
                Body = $"<p>{System.Net.WebUtility.HtmlEncode(body)}</p>",
                ArticleCategoryId = categoryId,
                AuthorId = authorId,
                Status = EnumRequestArticleStatus.Submitted.ToDbString(),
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

    private static bool IsEmail(string value)
    {
        try
        {
            var address = new MailAddress(value);
            return address.Address == value;
        }
        catch (FormatException)
        {
            return false;
        }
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
