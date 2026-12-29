using System.Net;
using System.Text.RegularExpressions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Notifications;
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
    private static readonly HashSet<string> HiddenFromAdminReviewQueue = new(StringComparer.OrdinalIgnoreCase)
    {
        EnumRequestArticleStatus.Draft.ToDbString(),
        EnumRequestArticleStatus.Pitched.ToDbString(),
        EnumRequestArticleStatus.Kept.ToDbString(),
        EnumRequestArticleStatus.Declined.ToDbString()
    };

    private readonly MagizineDbContext _db;
    private readonly DapperService _dapperService;
    private readonly PasswordHasher _passwordHasher;
    private readonly IStoryHtmlSanitizer _htmlSanitizer;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<RequestArticleService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly IEmailSender? _emailSender;

    private string? AuthorizedAdminId =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    private string? AuthorizedAdminRole =>
        _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Role)?.Value;

    public RequestArticleService(
        MagizineDbContext db,
        DapperService dapperService,
        PasswordHasher passwordHasher,
        IStoryHtmlSanitizer htmlSanitizer,
        IHttpContextAccessor httpContextAccessor,
        ILogger<RequestArticleService> logger,
        TimeProvider? timeProvider = null,
        IEmailSender? emailSender = null)
    {
        _db = db;
        _dapperService = dapperService;
        _passwordHasher = passwordHasher;
        _htmlSanitizer = htmlSanitizer;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _emailSender = emailSender;
    }

    public async Task<Result<PagedResult<RequestArticleResModel>>> GetRequestArticleList(RequestArticleListReqModel req, CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            // Drafts and pitch lifecycle states are excluded from the Admin editorial manuscript review queue.
            if (!string.IsNullOrWhiteSpace(req.Status) && HiddenFromAdminReviewQueue.Contains(req.Status.Trim()))
            {
                return Result<PagedResult<RequestArticleResModel>>.Success(
                    PagedResult<RequestArticleResModel>.Create([], 0, pageReq));
            }

            var parameters = new
            {
                p_search_keyword = req.SearchKeyword,
                p_category_id = req.ArticleCategoryId,
                p_author_id = req.AuthorId,
                p_status = req.Status,
                p_exclude_draft = true, // STRICT RULE: Hide Draft, Pitched, Kept, and Declined rows from Admin review queue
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
            return Result<PagedResult<RequestArticleResModel>>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving request article list via Dapper"));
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
                    p_exclude_draft = true // Hide Draft, Pitched, Kept, Declined from Admin review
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
            return Result<RequestArticleResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving request article via Dapper"));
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
                .FirstOrDefaultAsync(r => r.RequestArticleId == req.RequestArticleId, ct);

            if (request == null || HiddenFromAdminReviewQueue.Contains(request.Status))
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

            if (req.ExpectedUpdatedAt.HasValue && request.UpdatedAt != req.ExpectedUpdatedAt.Value)
            {
                return Result<RequestArticleResModel>.Error(
                    JsonResource.Conflict,
                    "This story changed while you were reading it. Open it again before deciding.");
            }

            var now = _timeProvider.GetUtcNow();
            var isAdmin = string.Equals(AuthorizedAdminRole, MagizineClaims.AdminRole, StringComparison.OrdinalIgnoreCase);
            var isFeatured = isAdmin && req.IsFeatured;
            var isSpotlight = isAdmin && req.IsSpotlight;

            if (normalizedDecision == EnumRequestArticleStatus.Approved.ToDbString())
            {
                var sanitizedBody = _htmlSanitizer.Sanitize(request.Body);
                var useTransaction = _db.Database.IsRelational()
                    && !string.Equals(_db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal);
                await using var transaction = useTransaction
                    ? await _db.Database.BeginTransactionAsync(ct)
                    : null;

                // 1. Ensure slug is not reserved and is unique in Tbl_Article
                var slug = ArticleSlugHelper.EnsureNotReserved(request.Slug);
                var isSlugTaken = await _db.TblArticles.AnyAsync(a => a.Slug == slug, ct);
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
                    Body = sanitizedBody,
                    ReadMinutes = ReadMinutesCalculator.Calculate(sanitizedBody),
                    PhotoUrl = request.PhotoUrl,
                    PhotoCaption = request.PhotoCaption,
                    PhotoCredit = request.PhotoCredit,
                    ArticleCategoryId = request.ArticleCategoryId,
                    AuthorId = request.AuthorId,
                    Status = EnumArticleStatus.Published.ToDbString(),
                    PublishedAt = now,
                    IsFeatured = isFeatured,
                    IsSpotlight = isSpotlight,
                    CreatedAt = now
                };

                _db.TblArticles.Add(publishedArticle);

                // 3. Link all active gallery photos from Tbl_RequestArticle to the new Tbl_Article
                var galleryPhotos = await _db.TblArticlePhotos
                    .Where(p => p.RequestArticleId == request.RequestArticleId)
                    .ToListAsync(ct);

                foreach (var photo in galleryPhotos)
                {
                    photo.ArticleId = newArticleId;
                    photo.UpdatedAt = now;
                }

                // 4. Mark Tbl_RequestArticle as Approved (Locked) and link PublishedArticleId
                request.Body = sanitizedBody;
                request.Status = EnumRequestArticleStatus.Approved.ToDbString();
                request.PublishedArticleId = newArticleId;
                request.AdminNotes = req.AdminNotes?.Trim();
                request.ReviewedAt = now;
                request.ReviewedByAdminId = AuthorizedAdminId;
                request.UpdatedAt = now;

                NotificationWriter.StageForAuthor(
                    _db,
                    _timeProvider,
                    request.AuthorId,
                    "Story published",
                    $"Your story \"{request.Title}\" has been published.",
                    EnumNotificationType.Article,
                    EnumRelatedEntityType.Article,
                    newArticleId);

                try
                {
                    await _db.SaveChangesAsync(ct);
                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(ct);
                    }
                }
                catch (DbUpdateException)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(ct);
                    }
                    return Result<RequestArticleResModel>.Error(
                        JsonResource.Conflict,
                        "This story could not be published due to a concurrent update. Please refresh and try again.");
                }
            }
            else
            {
                // Rejected
                request.Status = EnumRequestArticleStatus.Rejected.ToDbString();
                request.AdminNotes = req.AdminNotes?.Trim();
                request.ReviewedAt = now;
                request.ReviewedByAdminId = AuthorizedAdminId;
                request.UpdatedAt = now;

                var returnMessage = string.IsNullOrWhiteSpace(request.AdminNotes)
                    ? $"Your story \"{request.Title}\" was returned by the editorial desk for edits."
                    : $"Your story \"{request.Title}\" was returned for edits: {request.AdminNotes}";

                NotificationWriter.StageForAuthor(
                    _db,
                    _timeProvider,
                    request.AuthorId,
                    "Story returned for edits",
                    returnMessage,
                    EnumNotificationType.RequestArticle,
                    EnumRelatedEntityType.RequestArticle,
                    request.RequestArticleId);

                await _db.SaveChangesAsync(ct);
            }

            return await GetRequestArticleById(new RequestArticleDetailReqModel { RequestArticleId = request.RequestArticleId }, ct);
        }
        catch (Exception ex)
        {
            return Result<RequestArticleResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error reviewing request article"));
        }
    }

    public async Task<Result<List<WritingAccountResModel>>> ListWritingAccountsAsync(CancellationToken ct = default)
    {
        try
        {
            var pitchedStatus = EnumRequestArticleStatus.Pitched.ToDbString();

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
                            // Never expose private Author Draft bodies to staff before submission.
                            Body = string.Equals(pitch.Status, pitchedStatus, StringComparison.OrdinalIgnoreCase)
                                ? pitch.Body
                                : null,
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
                JsonResource.Fail,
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
                return Result<string>.Error(JsonResource.Validation, "Choose open writing or decline.");
            }

            var reader = await _db.TblReaders
                .FirstOrDefaultAsync(item => item.ReaderId == req.ReaderId && item.IsActive, ct);
            if (reader is null)
            {
                return Result<string>.Error(JsonResource.Validation, "That magazine account could not be found.");
            }

            var waiting = await _db.TblRequestArticles
                .Where(pitch =>
                    pitch.ReaderId == reader.ReaderId &&
                    pitch.Status == EnumRequestArticleStatus.Pitched.ToDbString())
                .ToListAsync(ct);

            if (waiting.Count == 0)
            {
                return Result<string>.Error(JsonResource.Validation, "This account has no pitch waiting.");
            }

            var now = _timeProvider.GetUtcNow();
            if (decline)
            {
                foreach (var pitch in waiting)
                {
                    pitch.Status = EnumRequestArticleStatus.Declined.ToDbString();
                    pitch.AdminNotes = "The desk declined this request to write.";
                    pitch.ReviewedAt = now;
                    pitch.ReviewedByAdminId = AuthorizedAdminId;
                    pitch.UpdatedAt = now;
                }

                await _db.SaveChangesAsync(ct);

                if (_emailSender is not null && !string.IsNullOrWhiteSpace(reader.Email))
                {
                    try
                    {
                        var pitchTitles = string.Join(", ", waiting.Select(p => $"\"{p.Title}\""));
                        await _emailSender.SendAsync(
                            new EmailMessage(
                                reader.Email,
                                "Update on your room252 pitch",
                                $"Thank you for pitching to room252 ({pitchTitles}). The editorial desk decided not to commission this pitch at this time."),
                            ct);
                    }
                    catch (Exception emailEx)
                    {
                        _logger.LogWarning(emailEx, "Failed to send pitch declined email to '{Email}'", reader.Email);
                    }
                }

                return Result<string>.Success("The request to write was declined.");
            }

            if (!reader.EmailVerifiedAt.HasValue)
            {
                return Result<string>.Error(
                    JsonResource.Validation,
                    "This reader must verify their email address before writing can be opened.");
            }

            var chosen = waiting.FirstOrDefault(pitch => pitch.RequestArticleId == req.RequestArticleId);
            if (chosen is null)
            {
                return Result<string>.Error(JsonResource.Validation, "Choose one of this account's pitches.");
            }

            var (author, errorCode, errorMessage) = await EnsureWritingAuthorAsync(reader, now, ct);
            if (author is null)
            {
                return Result<string>.Error(errorCode ?? JsonResource.Conflict, errorMessage ?? "Unable to open writing desk.");
            }

            chosen.AuthorId = author.AuthorId;
            chosen.Status = EnumRequestArticleStatus.Draft.ToDbString();
            chosen.SubTitle = null;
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

            NotificationWriter.StageForAuthor(
                _db,
                _timeProvider,
                author.AuthorId,
                "Writing desk opened",
                $"Your pitch \"{chosen.Title}\" has been commissioned as your first draft.",
                EnumNotificationType.Author,
                EnumRelatedEntityType.RequestArticle,
                chosen.RequestArticleId);

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success("Writing is open. The chosen pitch is their first draft.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error opening writing from a pitch"));
        }
    }

    private async Task<(TblAuthor? Author, string? ErrorCode, string? ErrorMessage)> EnsureWritingAuthorAsync(
        TblReader reader,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var email = reader.Email.Trim().ToLowerInvariant();
        var existing = await _db.TblAuthors.FirstOrDefaultAsync(author => author.ReaderId == reader.ReaderId, ct);
        if (existing is not null)
        {
            if (!existing.IsActive)
            {
                return (
                    null,
                    JsonResource.Validation,
                    "This author is paused. An Administrator must reactivate them first.");
            }

            existing.IsApproved = true;
            existing.UpdatedAt = now;
            return (existing, null, null);
        }

        if (await _db.TblAuthors.AnyAsync(author => author.Email == email, ct))
        {
            return (
                null,
                JsonResource.Conflict,
                "An author profile already uses this email. Verify both accounts before linking their IDs.");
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
            CreatedAt = now
        };
        _db.TblAuthors.Add(author);
        return (author, null, null);
    }

    private static string PlainPitch(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return "";
        }

        var withBreaks = Regex.Replace(body, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        withBreaks = Regex.Replace(withBreaks, @"</(p|div|li|h[1-6]|blockquote)>", "\n\n", RegexOptions.IgnoreCase);
        var withoutTags = Regex.Replace(withBreaks, "<[^>]+>", " ");
        var decoded = WebUtility.HtmlDecode(withoutTags)
            .Replace("\r\n", "\n")
            .Replace('\r', '\n');

        var lines = decoded
            .Split('\n')
            .Select(line => Regex.Replace(line, @"[ \t]+", " ").Trim());

        var joined = string.Join('\n', lines);
        return Regex.Replace(joined, @"\n{3,}", "\n\n").Trim();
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
