using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.RequestArticle;

public sealed class RequestArticleService
{
    private readonly MagizineDbContext _db;
    private readonly DapperService _dapperService;
    private readonly PasswordHasher _passwordHasher;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<RequestArticleService> _logger;

    private string? AuthorizedAdminId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public RequestArticleService(
        MagizineDbContext db,
        DapperService dapperService,
        PasswordHasher passwordHasher,
        IHttpContextAccessor httpContextAccessor,
        ILogger<RequestArticleService> logger)
    {
        _db = db;
        _dapperService = dapperService;
        _passwordHasher = passwordHasher;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    public async Task<Result<PagedResult<RequestArticleResModel>>> GetRequestArticleList(RequestArticleListReqModel req, CancellationToken ct = default)
    {
        try
        {
            // Drafts are private to Authors and hidden from Admin
            if (string.Equals(req.Status?.Trim(), EnumRequestArticleStatus.Draft.ToDbString(), StringComparison.OrdinalIgnoreCase))
            {
                var emptyPageReq = PageRequest.Create(req.Page, req.PageSize);
                return Result<PagedResult<RequestArticleResModel>>.Success(
                    PagedResult<RequestArticleResModel>.Create([], 0, emptyPageReq));
            }

            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            var parameters = new
            {
                p_search_keyword = req.SearchKeyword,
                p_category_id = req.ArticleCategoryId,
                p_author_id = req.AuthorId,
                p_status = req.Status,
                p_exclude_draft = true, // STRICT RULE: Hide Author 'Draft' rows from Admin
                p_page = pageReq.Page,
                p_page_size = pageReq.PageSize
            };

            var paged = await _dapperService.GetPagedListAsync<RequestArticleResModel>(
                "fn_get_request_article_list",
                parameters,
                "RequestArticleId",
                pageReq);

            return Result<PagedResult<RequestArticleResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<RequestArticleResModel>>.Error(ex, "ME#999", e => _logger.LogError(e, "Error retrieving request article list via Dapper"));
        }
    }

    public async Task<Result<RequestArticleResModel>> GetRequestArticleById(RequestArticleDetailReqModel req, CancellationToken ct = default)
    {
        try
        {
            var requestArticle = await _dapperService.GetFirstOrDefaultAsync<RequestArticleResModel>(
                "fn_get_request_article_by_id",
                new
                {
                    p_request_id = req.RequestArticleId,
                    p_author_id = (string?)null,
                    p_exclude_draft = true // Hide Draft from Admin
                });

            if (requestArticle == null)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.NotExist, "Request Article not found.");
            }

            requestArticle.Photos = await _dapperService.GetListAsync<ArticlePhotoResModel>(
                "fn_get_article_photos_by_request_id",
                new { p_request_id = requestArticle.RequestArticleId });

            return Result<RequestArticleResModel>.Success(requestArticle);
        }
        catch (Exception ex)
        {
            return Result<RequestArticleResModel>.Error(ex, "ME#999", e => _logger.LogError(e, "Error retrieving request article via Dapper"));
        }
    }

    public async Task<Result<RequestArticleResModel>> ReviewRequestArticle(ReviewRequestArticleReqModel req, CancellationToken ct = default)
    {
        try
        {
            var normalizedDecision = NormalizeAdminDecision(req.Status);
            if (normalizedDecision is null)
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "Review Status must be either 'Approved' or 'Rejected'.");
            }

            var request = await _db.TblRequestArticles
                .FirstOrDefaultAsync(r => r.RequestArticleId == req.RequestArticleId && !r.IsDeleted, ct);

            if (request == null || request.Status == EnumRequestArticleStatus.Draft.ToDbString())
            {
                return Result<RequestArticleResModel>.Error(JsonResource.NotExist, "Request Article not found.");
            }

            if (request.Status == EnumRequestArticleStatus.Approved.ToDbString())
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, "This Request Article has already been approved and published.");
            }

            if (request.Status != EnumRequestArticleStatus.Submitted.ToDbString())
            {
                return Result<RequestArticleResModel>.Error(JsonResource.Validation, $"Only articles in 'Submitted' status can be reviewed (current status: '{request.Status}').");
            }

            var now = DateTimeOffset.UtcNow;

            if (normalizedDecision == EnumRequestArticleStatus.Approved.ToDbString())
            {
                // 1. Ensure slug is unique in Tbl_Article
                var slug = request.Slug;
                var isSlugTaken = await _db.TblArticles.AnyAsync(a => a.Slug == slug && !a.IsDeleted, ct);
                if (isSlugTaken)
                {
                    slug = $"{slug}-{Guid.NewGuid().ToString()[..5]}";
                }

                var newArticleId = Ulid.NewUlid().ToString();

                // 2. Create Published Article in Tbl_Article
                var publishedArticle = new TblArticle
                {
                    ArticleId = newArticleId,
                    Title = request.Title,
                    SubTitle = request.SubTitle,
                    Slug = slug,
                    Body = request.Body,
                    PhotoUrl = request.PhotoUrl,
                    PhotoCaption = request.PhotoCaption,
                    PhotoCredit = request.PhotoCredit,
                    ArticleCategoryId = request.ArticleCategoryId,
                    AuthorId = request.AuthorId,
                    Status = EnumArticleStatus.Published.ToDbString(),
                    PublishedAt = now,
                    IsFeatured = req.IsFeatured,
                    IsSpotlight = req.IsSpotlight,
                    CreatedAt = now
                };

                _db.TblArticles.Add(publishedArticle);

                // 3. Link all active gallery photos from Tbl_RequestArticle to the new Tbl_Article
                var galleryPhotos = await _db.TblArticlePhotos
                    .Where(p => p.RequestArticleId == request.RequestArticleId && !p.IsDeleted)
                    .ToListAsync(ct);

                foreach (var photo in galleryPhotos)
                {
                    photo.ArticleId = newArticleId;
                    photo.UpdatedAt = now;
                }

                // 4. Mark Tbl_RequestArticle as Approved (Locked) and link PublishedArticleId
                request.Status = EnumRequestArticleStatus.Approved.ToDbString();
                request.PublishedArticleId = newArticleId;
                request.AdminNotes = req.AdminNotes;
                request.ReviewedAt = now;
                request.ReviewedByAdminId = AuthorizedAdminId;
                request.UpdatedAt = now;
            }
            else
            {
                // Rejected
                request.Status = EnumRequestArticleStatus.Rejected.ToDbString();
                request.AdminNotes = req.AdminNotes;
                request.ReviewedAt = now;
                request.ReviewedByAdminId = AuthorizedAdminId;
                request.UpdatedAt = now;
            }

            await _db.SaveChangesAsync(ct);

            return await GetRequestArticleById(new RequestArticleDetailReqModel { RequestArticleId = request.RequestArticleId }, ct);
        }
        catch (Exception ex)
        {
            return Result<RequestArticleResModel>.Error(ex, "ME#999", e => _logger.LogError(e, "Error reviewing request article"));
        }
    }

    public async Task<Result<List<WritingAccountResModel>>> ListWritingAccountsAsync(CancellationToken ct = default)
    {
        try
        {
            var pitches = await _db.TblRequestArticles
                .AsNoTracking()
                .Where(pitch => pitch.ReaderId != null)
                .OrderByDescending(pitch => pitch.CreatedAt)
                .Select(pitch => new
                {
                    pitch.ReaderId,
                    pitch.RequestArticleId,
                    pitch.Title,
                    pitch.Body,
                    pitch.Status,
                    pitch.CreatedAt,
                    CategoryName = pitch.ArticleCategory.Name
                })
                .ToListAsync(ct);

            var readerIds = pitches.Select(pitch => pitch.ReaderId!).Distinct().ToList();
            var readers = await _db.TblReaders
                .AsNoTracking()
                .Where(reader => readerIds.Contains(reader.ReaderId))
                .ToListAsync(ct);
            var openReaderIds = await _db.TblAuthors
                .AsNoTracking()
                .Where(author => author.ReaderId != null && readerIds.Contains(author.ReaderId) &&
                                 author.IsApproved && author.IsActive)
                .Select(author => author.ReaderId!)
                .ToListAsync(ct);
            var open = openReaderIds.ToHashSet(StringComparer.Ordinal);

            var accounts = readers
                .Select(reader => new WritingAccountResModel
                {
                    ReaderId = reader.ReaderId,
                    ReaderName = $"{reader.FirstName} {reader.LastName}".Trim(),
                    Email = reader.Email,
                    WritingOpen = reader.IsActive && open.Contains(reader.ReaderId),
                    Pitches = pitches
                        .Where(pitch => pitch.ReaderId == reader.ReaderId)
                        .Select(pitch => new WritingPitchResModel
                        {
                            RequestArticleId = pitch.RequestArticleId,
                            Title = pitch.Title,
                            Body = pitch.Body,
                            CategoryName = pitch.CategoryName,
                            Status = pitch.Status,
                            CreatedAt = pitch.CreatedAt
                        })
                        .ToList()
                })
                .OrderByDescending(account => account.Pitches.Max(pitch => pitch.CreatedAt))
                .ToList();

            return Result<List<WritingAccountResModel>>.Success(accounts);
        }
        catch (Exception ex)
        {
            return Result<List<WritingAccountResModel>>.Error(
                ex,
                "ME#999",
                e => _logger.LogError(e, "Error listing writing requests"));
        }
    }

    public async Task<Result<string>> ResolveWritingAsync(OpenWritingReqModel req, CancellationToken ct = default)
    {
        try
        {
            var decision = req.Decision?.Trim();
            var open = string.Equals(decision, "Open", StringComparison.OrdinalIgnoreCase);
            var decline = string.Equals(decision, "Decline", StringComparison.OrdinalIgnoreCase);
            if (!open && !decline)
            {
                return Result<string>.Error("ME#400", "Choose open writing or decline.");
            }

            var reader = await _db.TblReaders
                .FirstOrDefaultAsync(item => item.ReaderId == req.ReaderId && item.IsActive, ct);
            if (reader is null)
            {
                return Result<string>.Error("ME#400", "That magazine account could not be found.");
            }

            var waiting = await _db.TblRequestArticles
                .Where(pitch =>
                    pitch.ReaderId == reader.ReaderId &&
                    pitch.Status == EnumRequestArticleStatus.Pitched.ToDbString())
                .ToListAsync(ct);

            if (waiting.Count == 0)
            {
                return Result<string>.Error("ME#400", "This account has no pitch waiting.");
            }

            var now = DateTimeOffset.UtcNow;
            if (decline)
            {
                foreach (var pitch in waiting)
                {
                    pitch.Status = EnumRequestArticleStatus.Rejected.ToDbString();
                    pitch.AdminNotes = "The desk declined this request to write.";
                    pitch.ReviewedAt = now;
                    pitch.ReviewedByAdminId = AuthorizedAdminId;
                    pitch.UpdatedAt = now;
                }

                await _db.SaveChangesAsync(ct);
                return Result<string>.Success("The request to write was declined.");
            }

            var chosen = waiting.FirstOrDefault(pitch => pitch.RequestArticleId == req.RequestArticleId);
            if (chosen is null)
            {
                return Result<string>.Error("ME#400", "Choose one of this account's pitches.");
            }

            var author = await EnsureWritingAuthorAsync(reader, ct);
            if (author is null)
            {
                return Result<string>.Error("ME#409",
                    "An author profile already uses this email. Verify both accounts before linking their IDs.");
            }
            chosen.AuthorId = author.AuthorId;
            chosen.Status = EnumRequestArticleStatus.Draft.ToDbString();
            chosen.Body = PlainPitch(chosen.Body);
            chosen.UpdatedAt = now;

            foreach (var pitch in waiting)
            {
                if (pitch.RequestArticleId == chosen.RequestArticleId)
                {
                    continue;
                }

                pitch.Status = EnumRequestArticleStatus.Kept.ToDbString();
                pitch.AdminNotes = "Kept with this account. Another pitch was commissioned.";
                pitch.ReviewedAt = now;
                pitch.ReviewedByAdminId = AuthorizedAdminId;
                pitch.UpdatedAt = now;
            }

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Writing is open. The chosen pitch is their first draft.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, "ME#999", e => _logger.LogError(e, "Error opening writing from a pitch"));
        }
    }

    private async Task<TblAuthor?> EnsureWritingAuthorAsync(TblReader reader, CancellationToken ct)
    {
        var email = reader.Email.Trim().ToLowerInvariant();
        var existing = await _db.TblAuthors.FirstOrDefaultAsync(author => author.ReaderId == reader.ReaderId, ct);
        if (existing is not null)
        {
            existing.IsApproved = true;
            existing.IsActive = true;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
            return existing;
        }

        if (await _db.TblAuthors.AnyAsync(author => author.Email == email, ct))
        {
            return null;
        }

        var slug = Slugify($"{reader.FirstName} {reader.LastName}");
        var slugTaken = await _db.TblAuthors.AnyAsync(author => author.Slug == slug, ct);
        if (slugTaken)
        {
            slug = $"{slug}-{Guid.NewGuid().ToString()[..5]}";
        }

        var author = new TblAuthor
        {
            AuthorId = Ulid.NewUlid().ToString(),
            ReaderId = reader.ReaderId,
            FirstName = reader.FirstName.Trim(),
            LastName = reader.LastName.Trim(),
            Email = email,
            PasswordHash = _passwordHasher.Hash($"Desk-{Guid.NewGuid():N}"),
            Slug = slug,
            IsApproved = true,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        _db.TblAuthors.Add(author);
        return author;
    }

    private static string PlainPitch(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return "";
        }

        var withoutTags = System.Text.RegularExpressions.Regex.Replace(body, "<[^>]+>", " ");
        var decoded = System.Net.WebUtility.HtmlDecode(withoutTags);
        return System.Text.RegularExpressions.Regex.Replace(decoded, @"\s+", " ").Trim();
    }

    private static string Slugify(string input)
    {
        var result = new System.Text.StringBuilder(input.Length);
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

        return result.Length == 0 ? "author" : result.ToString();
    }

    private static string? NormalizeAdminDecision(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return null;

        var trimmed = status.Trim();
        if (trimmed.Equals("Approved", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Approve", StringComparison.OrdinalIgnoreCase))
            return EnumRequestArticleStatus.Approved.ToDbString();

        if (trimmed.Equals("Rejected", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Reject", StringComparison.OrdinalIgnoreCase))
            return EnumRequestArticleStatus.Rejected.ToDbString();

        return null;
    }
}
