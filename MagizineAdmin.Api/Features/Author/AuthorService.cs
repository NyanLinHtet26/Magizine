using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Paging;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Author;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Author;

public sealed class AuthorService
{
    private readonly MagizineDbContext _db;
    private readonly DapperService _dapperService;
    private readonly PasswordHasher _passwordHasher;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<AuthorService> _logger;
    private readonly TimeProvider _timeProvider;

    private string? AuthorizedAdminId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public AuthorService(
        MagizineDbContext db,
        DapperService dapperService,
        PasswordHasher passwordHasher,
        IHttpContextAccessor httpContextAccessor,
        ILogger<AuthorService> logger,
        TimeProvider? timeProvider = null)
    {
        _db = db;
        _dapperService = dapperService;
        _passwordHasher = passwordHasher;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<Result<PagedResult<AuthorResModel>>> GetAuthorList(AuthorListReqModel req, CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            var parameters = new
            {
                p_search_keyword = req.SearchKeyword,
                p_is_approved = req.IsApproved,
                p_is_active = req.IsActive,
                p_page = pageReq.Page,
                p_page_size = pageReq.PageSize
            };

            var (totalCount, items) = await _dapperService.GetMultipleListAsync<long, AuthorResModel>(
                "fn_get_author_list",
                parameters);

            var paged = PagedResult<AuthorResModel>.Create(items, totalCount, pageReq);

            return Result<PagedResult<AuthorResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<AuthorResModel>>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving author list via Dapper"));
        }
    }

    public async Task<Result<AuthorResModel>> GetAuthorById(AuthorDetailReqModel req, CancellationToken ct = default)
    {
        try
        {
            var author = await _dapperService.GetFirstOrDefaultAsync<AuthorResModel>(
                "fn_get_author_by_id",
                new { p_author_id = req.AuthorId });

            if (author == null)
            {
                return Result<AuthorResModel>.Error(JsonResource.NotExist, "Author not found.");
            }

            return Result<AuthorResModel>.Success(author);
        }
        catch (Exception ex)
        {
            return Result<AuthorResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving author via Dapper"));
        }
    }

    public async Task<Result<AuthorResModel>> CreateAuthor(CreateAuthorReqModel req, CancellationToken ct = default)
    {
        try
        {
            var email = req.Email.Trim().ToLowerInvariant();
            var isEmailTaken = await _db.TblAuthors.AnyAsync(a => a.Email == email, ct);
            if (isEmailTaken)
            {
                return Result<AuthorResModel>.Error(JsonResource.Validation, "Email is already in use.");
            }

            string? linkedReaderId = null;
            if (!string.IsNullOrWhiteSpace(req.ReaderId))
            {
                var requestedReaderId = req.ReaderId.Trim();
                var reader = await _db.TblReaders
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.ReaderId == requestedReaderId && r.IsActive, ct);
                if (reader is null)
                {
                    return Result<AuthorResModel>.Error(
                        JsonResource.Validation,
                        "Selected reader account was not found or is inactive.");
                }

                if (!reader.EmailVerifiedAt.HasValue)
                {
                    return Result<AuthorResModel>.Error(
                        JsonResource.Validation,
                        "Selected reader must verify their email address before writing access can be linked.");
                }

                var readerAlreadyLinked = await _db.TblAuthors
                    .AnyAsync(a => a.ReaderId == requestedReaderId, ct);
                if (readerAlreadyLinked)
                {
                    return Result<AuthorResModel>.Error(
                        JsonResource.Conflict,
                        "That magazine account is already linked to another author.");
                }

                linkedReaderId = requestedReaderId;
            }

            var slug = Slugify($"{req.FirstName} {req.LastName}");
            var isSlugTaken = await _db.TblAuthors.AnyAsync(a => a.Slug == slug, ct);
            if (isSlugTaken)
            {
                slug = $"{slug}-{Guid.NewGuid().ToString()[..5]}";
            }

            // Authors sign in via their linked Reader account; keep a non-usable random hash
            // for the temporary legacy PasswordHash NOT NULL column until schema cleanup removes it.
            var placeholderSecret = $"!desk-{Guid.NewGuid():N}{Guid.NewGuid():N}"[..48];

            var author = new TblAuthor
            {
                AuthorId = Ulid.NewUlid().ToString(),
                ReaderId = linkedReaderId,
                FirstName = req.FirstName.Trim(),
                LastName = req.LastName.Trim(),
                Email = email,
                PasswordHash = _passwordHasher.Hash(placeholderSecret),
                Title = req.Title?.Trim(),
                Bio = req.Bio?.Trim(),
                PhotoUrl = req.PhotoUrl?.Trim(),
                InstagramUrl = req.InstagramUrl?.Trim(),
                TwitterUrl = req.TwitterUrl?.Trim(),
                WebsiteUrl = req.WebsiteUrl?.Trim(),
                Slug = slug,
                IsApproved = true, // Auto-approve if created by admin
                IsActive = true,
                CreatedAt = _timeProvider.GetUtcNow()
            };

            _db.TblAuthors.Add(author);
            await _db.SaveChangesAsync(ct);

            var created = await GetAuthorById(new AuthorDetailReqModel { AuthorId = author.AuthorId }, ct);
            if (created.IsSuccess)
            {
                return created;
            }

            // Fallback mapping when Dapper is mocked in unit tests without a stored-procedure readback.
            return Result<AuthorResModel>.Success(new AuthorResModel
            {
                AuthorId = author.AuthorId,
                ReaderId = author.ReaderId,
                WritingOpen = author.ReaderId is not null && author.IsApproved && author.IsActive,
                FirstName = author.FirstName,
                LastName = author.LastName,
                Email = author.Email,
                Title = author.Title,
                Bio = author.Bio,
                PhotoUrl = author.PhotoUrl,
                InstagramUrl = author.InstagramUrl,
                TwitterUrl = author.TwitterUrl,
                WebsiteUrl = author.WebsiteUrl,
                Slug = author.Slug,
                IsApproved = author.IsApproved,
                IsActive = author.IsActive,
                LastLoginAt = author.LastLoginAt,
                CreatedAt = author.CreatedAt,
                UpdatedAt = author.UpdatedAt
            });
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return Result<AuthorResModel>.Error(JsonResource.Validation, "An author with this email, slug, or linked account already exists.");
        }
        catch (Exception ex)
        {
            return Result<AuthorResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error creating author"));
        }
    }

    public async Task<Result<AuthorResModel>> UpdateAuthor(UpdateAuthorReqModel req, CancellationToken ct = default)
    {
        try
        {
            var author = await _db.TblAuthors
                .FirstOrDefaultAsync(a => a.AuthorId == req.AuthorId, ct);

            if (author == null)
            {
                return Result<AuthorResModel>.Error(JsonResource.NotExist, "Author not found.");
            }

            var email = req.Email.Trim().ToLowerInvariant();
            if (!string.Equals(author.Email, email, StringComparison.OrdinalIgnoreCase))
            {
                var isEmailTaken = await _db.TblAuthors
                    .AnyAsync(a => a.AuthorId != author.AuthorId && a.Email == email, ct);
                if (isEmailTaken)
                {
                    return Result<AuthorResModel>.Error(JsonResource.Validation, "Email is already in use.");
                }
            }

            author.FirstName = req.FirstName.Trim();
            author.LastName = req.LastName.Trim();
            author.Email = email;
            author.Title = req.Title?.Trim();
            author.Bio = req.Bio?.Trim();
            author.PhotoUrl = req.PhotoUrl?.Trim();
            author.InstagramUrl = req.InstagramUrl?.Trim();
            author.TwitterUrl = req.TwitterUrl?.Trim();
            author.WebsiteUrl = req.WebsiteUrl?.Trim();
            author.UpdatedAt = _timeProvider.GetUtcNow();

            await _db.SaveChangesAsync(ct);

            return await GetAuthorById(new AuthorDetailReqModel { AuthorId = author.AuthorId }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return Result<AuthorResModel>.Error(JsonResource.Validation, "Email or Slug unique constraint violation.");
        }
        catch (Exception ex)
        {
            return Result<AuthorResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error updating author"));
        }
    }

    public async Task<Result<string>> ChangeAuthorStatus(ChangeAuthorStatusReqModel req, CancellationToken ct = default)
    {
        try
        {
            var author = await _db.TblAuthors
                .FirstOrDefaultAsync(a => a.AuthorId == req.AuthorId, ct);

            if (author == null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Author not found.");
            }

            author.IsApproved = req.IsApproved;
            author.IsActive = req.IsActive;
            if (!req.IsActive || !req.IsApproved)
            {
                author.RefreshTokenHash = null;
                author.RefreshTokenExpiresAt = null;
                author.PreviousRefreshTokenHash = null;
                author.PreviousRefreshTokenExpiresAt = null;
            }
            author.UpdatedAt = _timeProvider.GetUtcNow();

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Author status updated successfully.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error updating author status"));
        }
    }

    public async Task<Result<string>> LinkReaderAsync(LinkAuthorReaderReqModel req, CancellationToken ct = default)
    {
        try
        {
            var authorId = req.AuthorId.Trim();
            var readerId = req.ReaderId.Trim();

            var author = await _db.TblAuthors
                .FirstOrDefaultAsync(a => a.AuthorId == authorId, ct);
            if (author is null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Author not found.");
            }

            var reader = await _db.TblReaders
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.ReaderId == readerId && r.IsActive, ct);
            if (reader is null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Active magazine account not found.");
            }

            if (!reader.EmailVerifiedAt.HasValue)
            {
                return Result<string>.Error(
                    JsonResource.Validation,
                    "This reader must verify their email address before writing access can be linked.");
            }

            if (string.Equals(author.ReaderId, reader.ReaderId, StringComparison.Ordinal))
            {
                return Result<string>.Success("Author profile is already linked to this magazine account.");
            }

            if (!string.IsNullOrWhiteSpace(author.ReaderId))
            {
                return Result<string>.Error(
                    JsonResource.Conflict,
                    "This author profile is already linked to another magazine account.");
            }

            var readerLinkedElsewhere = await _db.TblAuthors
                .AnyAsync(a => a.AuthorId != author.AuthorId && a.ReaderId == reader.ReaderId, ct);
            if (readerLinkedElsewhere)
            {
                return Result<string>.Error(
                    JsonResource.Conflict,
                    "This magazine account is already linked to another author profile.");
            }

            author.ReaderId = reader.ReaderId;
            author.UpdatedAt = _timeProvider.GetUtcNow();

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Author profile linked to magazine account successfully.");
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return Result<string>.Error(JsonResource.Conflict, "This magazine account is already linked to another author profile.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error linking author to reader"));
        }
    }

    public async Task<Result<PagedResult<ReaderCandidateResModel>>> ListReaderCandidatesAsync(
        ReaderCandidateListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var keyword = req.SearchKeyword?.Trim();
            if (string.IsNullOrWhiteSpace(keyword))
            {
                return Result<PagedResult<ReaderCandidateResModel>>.Error(
                    JsonResource.Validation,
                    "Enter a name or email address to search magazine accounts.");
            }

            var pageReq = PageRequest.Create(req.Page, req.PageSize);
            var lower = keyword.ToLowerInvariant();

            var query = _db.TblReaders
                .AsNoTracking()
                .Where(r => r.IsActive && (
                    r.Email.ToLower().Contains(lower)
                    || r.FirstName.ToLower().Contains(lower)
                    || r.LastName.ToLower().Contains(lower)
                    || (r.FirstName + " " + r.LastName).ToLower().Contains(lower)));

            var ordered = query
                .OrderBy(r => r.FirstName)
                .ThenBy(r => r.LastName)
                .ThenBy(r => r.ReaderId);

            var paged = await ordered.ToPagedResultAsync(
                r => new ReaderCandidateResModel
                {
                    ReaderId = r.ReaderId,
                    FullName = (r.FirstName + " " + r.LastName).Trim(),
                    Email = r.Email,
                    IsEmailVerified = r.EmailVerifiedAt != null,
                    LinkedAuthorId = _db.TblAuthors
                        .Where(a => a.ReaderId == r.ReaderId)
                        .Select(a => a.AuthorId)
                        .FirstOrDefault()
                },
                pageReq,
                ct);

            return Result<PagedResult<ReaderCandidateResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<ReaderCandidateResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error searching reader candidates"));
        }
    }

    public async Task<Result<string>> DeleteAuthor(AuthorDetailReqModel req, CancellationToken ct = default)
    {
        try
        {
            var author = await _db.TblAuthors
                .FirstOrDefaultAsync(a => a.AuthorId == req.AuthorId, ct);

            if (author == null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Author not found.");
            }

            var now = _timeProvider.GetUtcNow();
            author.IsDeleted = true;
            author.DeletedAt = now;
            author.RefreshTokenHash = null;
            author.RefreshTokenExpiresAt = null;
            author.PreviousRefreshTokenHash = null;
            author.PreviousRefreshTokenExpiresAt = null;

            var adminId = AuthorizedAdminId;
            if (!string.IsNullOrWhiteSpace(adminId))
            {
                author.DeletedByAdminId = adminId;
            }

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Author deleted successfully.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error deleting author"));
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
        => (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
           || (ex.InnerException?.Message.Contains("UNIQUE KEY", StringComparison.OrdinalIgnoreCase) == true)
           || (ex.InnerException?.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) == true);

    private static string Slugify(string input)
    {
        var result = new System.Text.StringBuilder(input.Length);
        bool prevWasHyphen = true;

        foreach (var c in input.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                result.Append(c);
                prevWasHyphen = false;
            }
            else if (!prevWasHyphen)
            {
                result.Append('-');
                prevWasHyphen = true;
            }
        }

        while (result.Length > 0 && result[^1] == '-')
        {
            result.Remove(result.Length - 1, 1);
        }

        return result.Length == 0 ? "author" : result.ToString();
    }
}
