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

    public async Task<Result<PagedResult<RequestArticleSummaryResModel>>> GetRequestArticleList(RequestArticleListReqModel req, CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);

            // Drafts and pitch lifecycle states are excluded from the Admin editorial manuscript review queue.
            if (!string.IsNullOrWhiteSpace(req.Status) && HiddenFromAdminReviewQueue.Contains(req.Status.Trim()))
            {
                return Result<PagedResult<RequestArticleSummaryResModel>>.Success(
                    PagedResult<RequestArticleSummaryResModel>.Create([], 0, pageReq));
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

            var (totalCount, items) = await _dapperService.GetMultipleListAsync<long, RequestArticleSummaryResModel>(
                "fn_get_request_article_list",
                parameters);

            var paged = PagedResult<RequestArticleSummaryResModel>.Create(items, totalCount, pageReq);

            return Result<PagedResult<RequestArticleSummaryResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<RequestArticleSummaryResModel>>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error retrieving request article list via Dapper"));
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

            var expectedVersion = req.ReviewVersion?.Trim();
            if (string.IsNullOrWhiteSpace(expectedVersion))
            {
                return Result<RequestArticleResModel>.Error(
                    JsonResource.Validation,
                    "ReviewVersion is required. Reload the story before deciding.");
            }

            if (!string.Equals(request.ReviewVersion, expectedVersion, StringComparison.Ordinal))
            {
                return Result<RequestArticleResModel>.Error(
                    JsonResource.Conflict,
                    "This story changed while you were reading it. Open it again before deciding.");
            }

            var now = _timeProvider.GetUtcNow();
            var nextReviewVersion = Ulid.NewUlid().ToString();
            var isAdmin = string.Equals(AuthorizedAdminRole, MagizineClaims.AdminRole, StringComparison.OrdinalIgnoreCase);
            var isFeatured = isAdmin && req.IsFeatured;
            var isSpotlight = isAdmin && req.IsSpotlight;

            // Pin the expected concurrency token so the SQL UPDATE executes WHERE ReviewVersion = @expectedVersion atomically.
            _db.Entry(request).Property(r => r.ReviewVersion).OriginalValue = expectedVersion;

            var useTransaction = _db.Database.IsRelational()
                && !string.Equals(_db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal);

            if (normalizedDecision == EnumRequestArticleStatus.Approved.ToDbString())
            {
                var sanitizedBody = _htmlSanitizer.Sanitize(request.Body);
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
                request.ReviewVersion = nextReviewVersion;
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
                catch (DbUpdateConcurrencyException)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(ct);
                    }
                    return Result<RequestArticleResModel>.Error(
                        JsonResource.Conflict,
                        "This story changed while you were reading it. Open it again before deciding.");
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
                await using var transaction = useTransaction
                    ? await _db.Database.BeginTransactionAsync(ct)
                    : null;

                // Rejected
                request.Status = EnumRequestArticleStatus.Rejected.ToDbString();
                request.AdminNotes = req.AdminNotes?.Trim();
                request.ReviewedAt = now;
                request.ReviewedByAdminId = AuthorizedAdminId;
                request.ReviewVersion = nextReviewVersion;
                request.UpdatedAt = now;

                _db.TblRequestArticleWorkflowEvents.Add(new TblRequestArticleWorkflowEvent
                {
                    WorkflowEventId = Ulid.NewUlid().ToString(),
                    RequestArticleId = request.RequestArticleId,
                    EventType = EnumRequestArticleStatus.Rejected.ToDbString(),
                    ActorId = AuthorizedAdminId,
                    OccurredAt = now
                });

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

                try
                {
                    await _db.SaveChangesAsync(ct);
                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(ct);
                    }
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(ct);
                    }
                    return Result<RequestArticleResModel>.Error(
                        JsonResource.Conflict,
                        "This story changed while you were reading it. Open it again before deciding.");
                }
            }

            return await GetRequestArticleById(new RequestArticleDetailReqModel { RequestArticleId = request.RequestArticleId }, ct);
        }
        catch (Exception ex)
        {
            return Result<RequestArticleResModel>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "Error reviewing request article"));
        }
    }

    public async Task<Result<PagedResult<WritingAccountResModel>>> ListWritingAccountsAsync(
        WritingPitchesReqModel? req = null,
        CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req?.Page ?? PageRequest.DefaultPage, req?.PageSize ?? 20);
            var pitchedStatus = EnumRequestArticleStatus.Pitched.ToDbString();

            var readerSummaries = await _db.TblRequestArticles
                .AsNoTracking()
                .Where(pitch => pitch.ReaderId != null)
                .GroupBy(pitch => pitch.ReaderId!)
                .Select(g => new
                {
                    ReaderId = g.Key,
                    LatestPitchAt = g.Max(p => p.CreatedAt)
                })
                .ToListAsync(ct);

            var activeReaderIds = readerSummaries.Count == 0
                ? new HashSet<string>(StringComparer.Ordinal)
                : (await _db.TblReaders
                    .AsNoTracking()
                    .Where(r => readerSummaries.Select(s => s.ReaderId).Contains(r.ReaderId))
                    .Select(r => r.ReaderId)
                    .ToListAsync(ct))
                    .ToHashSet(StringComparer.Ordinal);

            var orderedSummaries = readerSummaries
                .Where(s => activeReaderIds.Contains(s.ReaderId))
                .OrderByDescending(s => s.LatestPitchAt)
                .ThenBy(s => s.ReaderId, StringComparer.Ordinal)
                .ToList();

            var totalCount = orderedSummaries.Count;
            var pageReaderIds = orderedSummaries
                .Skip(pageReq.Offset)
                .Take(pageReq.PageSize)
                .Select(s => s.ReaderId)
                .ToList();

            if (pageReaderIds.Count == 0)
            {
                return Result<PagedResult<WritingAccountResModel>>.Success(
                    PagedResult<WritingAccountResModel>.Create([], totalCount, pageReq));
            }

            var readers = await _db.TblReaders
                .AsNoTracking()
                .Where(reader => pageReaderIds.Contains(reader.ReaderId))
                .ToDictionaryAsync(r => r.ReaderId, StringComparer.Ordinal, ct);

            var openReaderIds = (await _db.TblAuthors
                .AsNoTracking()
                .Where(author => author.ReaderId != null && pageReaderIds.Contains(author.ReaderId) &&
                                 author.IsApproved && author.IsActive)
                .Select(author => author.ReaderId!)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);

            var pitches = await _db.TblRequestArticles
                .AsNoTracking()
                .Where(pitch => pitch.ReaderId != null && pageReaderIds.Contains(pitch.ReaderId))
                .OrderByDescending(pitch => pitch.CreatedAt)
                .ThenByDescending(pitch => pitch.RequestArticleId)
                .Select(pitch => new
                {
                    ReaderId = pitch.ReaderId!,
                    pitch.RequestArticleId,
                    pitch.Title,
                    pitch.Body,
                    pitch.Status,
                    pitch.CreatedAt,
                    CategoryName = pitch.ArticleCategory.Name
                })
                .ToListAsync(ct);

            var pitchesByReader = pitches
                .GroupBy(p => p.ReaderId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            var items = new List<WritingAccountResModel>(pageReaderIds.Count);
            foreach (var readerId in pageReaderIds)
            {
                if (!readers.TryGetValue(readerId, out var reader))
                {
                    continue;
                }

                var readerPitches = pitchesByReader.GetValueOrDefault(readerId, []);
                var pendingCount = readerPitches.Count(p =>
                    string.Equals(p.Status, pitchedStatus, StringComparison.OrdinalIgnoreCase));

                items.Add(new WritingAccountResModel
                {
                    ReaderId = reader.ReaderId,
                    ReaderName = $"{reader.FirstName} {reader.LastName}".Trim(),
                    Email = reader.Email,
                    IsEmailVerified = reader.EmailVerifiedAt.HasValue,
                    WritingOpen = reader.IsActive && openReaderIds.Contains(reader.ReaderId),
                    PendingPitchCount = pendingCount,
                    Pitches = readerPitches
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
                });
            }

            return Result<PagedResult<WritingAccountResModel>>.Success(
                PagedResult<WritingAccountResModel>.Create(items, totalCount, pageReq));
        }
        catch (Exception ex)
        {
            return Result<PagedResult<WritingAccountResModel>>.Error(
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

            var requestedPitchId = req.RequestArticleId?.Trim();
            if (string.IsNullOrWhiteSpace(requestedPitchId))
            {
                return Result<string>.Error(JsonResource.Validation, "Choose one of this account's pitches.");
            }

            var reader = await _db.TblReaders
                .FirstOrDefaultAsync(item => item.ReaderId == req.ReaderId && item.IsActive, ct);
            if (reader is null)
            {
                return Result<string>.Error(JsonResource.Validation, "That magazine account could not be found.");
            }

            var pitchedStatus = EnumRequestArticleStatus.Pitched.ToDbString();
            var now = _timeProvider.GetUtcNow();

            if (decline)
            {
                var targetPitch = await _db.TblRequestArticles
                    .FirstOrDefaultAsync(
                        pitch => pitch.RequestArticleId == requestedPitchId && pitch.ReaderId == reader.ReaderId,
                        ct);

                if (targetPitch is null)
                {
                    return Result<string>.Error(JsonResource.Validation, "Choose one of this account's pitches.");
                }

                if (!string.Equals(targetPitch.Status, pitchedStatus, StringComparison.Ordinal))
                {
                    return Result<string>.Error(
                        JsonResource.Conflict,
                        "This pitch is no longer pending. Refresh the pitches list.");
                }

                var originalVersion = targetPitch.ReviewVersion;
                _db.Entry(targetPitch).Property(p => p.ReviewVersion).OriginalValue = originalVersion;

                targetPitch.Status = EnumRequestArticleStatus.Declined.ToDbString();
                targetPitch.AdminNotes = "The desk declined this request to write.";
                targetPitch.ReviewedAt = now;
                targetPitch.ReviewedByAdminId = AuthorizedAdminId;
                targetPitch.ReviewVersion = Ulid.NewUlid().ToString();
                targetPitch.UpdatedAt = now;

                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateConcurrencyException)
                {
                    return Result<string>.Error(
                        JsonResource.Conflict,
                        "This pitch is no longer pending. Refresh the pitches list.");
                }

                if (_emailSender is not null && !string.IsNullOrWhiteSpace(reader.Email))
                {
                    try
                    {
                        await _emailSender.SendAsync(
                            EditorialEmailTemplateBuilder.BuildPitchDeclined(reader.Email, [targetPitch.Title]),
                            ct);
                    }
                    catch (Exception emailEx)
                    {
                        _logger.LogWarning(emailEx, "Failed to send pitch declined email to '{Email}'", reader.Email);
                    }
                }

                return Result<string>.Success("The request to write was declined.");
            }

            var waiting = await _db.TblRequestArticles
                .Where(pitch => pitch.ReaderId == reader.ReaderId && pitch.Status == pitchedStatus)
                .ToListAsync(ct);

            if (waiting.Count == 0)
            {
                return Result<string>.Error(
                    JsonResource.Conflict,
                    "This pitch is no longer pending. Refresh the pitches list.");
            }

            if (!reader.EmailVerifiedAt.HasValue)
            {
                return Result<string>.Error(
                    JsonResource.Validation,
                    "This reader must verify their email address before writing can be opened.");
            }

            var chosen = waiting.FirstOrDefault(pitch => pitch.RequestArticleId == requestedPitchId);
            if (chosen is null)
            {
                var belongsToReader = await _db.TblRequestArticles
                    .AsNoTracking()
                    .AnyAsync(p => p.RequestArticleId == requestedPitchId && p.ReaderId == reader.ReaderId, ct);
                return belongsToReader
                    ? Result<string>.Error(JsonResource.Conflict, "This pitch is no longer pending. Refresh the pitches list.")
                    : Result<string>.Error(JsonResource.Validation, "Choose one of this account's pitches.");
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
            chosen.ReviewVersion = Ulid.NewUlid().ToString();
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
                pitch.ReviewVersion = Ulid.NewUlid().ToString();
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
