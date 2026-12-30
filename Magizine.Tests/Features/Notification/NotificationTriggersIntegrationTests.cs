extern alias PublicApi;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.Exceptions;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizineAdmin.Api.Features.Notification;
using MagizineAdmin.Api.Features.RequestArticle;
using PublicApi::MagizinePublic.Api.Features.AuthorArticle;
using PublicApi::MagizinePublic.Api.Features.Contact;
using PublicApi::MagizinePublic.Api.Features.RequestArticle;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using PublicProgram = PublicApi::Program;
using PublicRequestArticleService = PublicApi::MagizinePublic.Api.Features.RequestArticle.RequestArticleService;
using AdminRequestArticleService = MagizineAdmin.Api.Features.RequestArticle.RequestArticleService;

namespace Magizine.Tests.Features.Notification;

internal sealed class NotificationInMemoryDapperService(MagizineDbContext db) : DapperService
{
    public override async Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
    {
        if (query == "fn_get_request_article_by_id" && typeof(T) == typeof(RequestArticleResModel))
        {
            var id = parameters?.GetType().GetProperty("p_request_id")?.GetValue(parameters)?.ToString();
            if (!string.IsNullOrWhiteSpace(id))
            {
                var row = await db.TblRequestArticles.AsNoTracking().FirstOrDefaultAsync(r => r.RequestArticleId == id);
                if (row is not null)
                {
                    object mapped = new RequestArticleResModel
                    {
                        RequestArticleId = row.RequestArticleId,
                        Title = row.Title,
                        Slug = row.Slug,
                        Body = row.Body,
                        ArticleCategoryId = row.ArticleCategoryId,
                        CategoryName = "Musings",
                        AuthorId = row.AuthorId,
                        AuthorName = "Hana Mori",
                        Status = row.Status,
                        PublishedArticleId = row.PublishedArticleId,
                        CreatedAt = row.CreatedAt
                    };
                    return (T)mapped;
                }
            }
        }

        return default;
    }

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());
}

internal sealed class NotificationNoOpFileStorage : IFileStorageService
{
    public Task<Result<string>> SavePhotoAsync(IFormFile file, string folder, CancellationToken ct = default)
        => Task.FromResult(Result<string>.Success($"/uploads/{folder}/stub.webp"));

    public Task DeletePhotoAsync(string? photoUrl, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task DeletePhotosAsync(IEnumerable<string?> relativeUrls, CancellationToken ct = default)
        => Task.CompletedTask;
}

public sealed class NotificationTriggersIntegrationTests : IDisposable
{
    private const string TestJwtKey = "notif_triggers_test_signing_key_must_be_32_bytes_min!";
    private const string AdminId = "01JNTFADMIN000000000000001";
    private const string EditorId = "01JNTFEDIT0000000000000001";
    private const string InactiveAdminId = "01JNTFINAC0000000000000001";
    private const string CategoryId = "01JNTFCAT00000000000000001";
    private const string Author1Id = "01JNTFAUT00000000000000001";
    private const string Author2Id = "01JNTFAUT00000000000000002";
    private const string Author1ReaderId = "01JNTFRDR00000000000000001";
    private const string PlainReaderId = "01JNTFRDR00000000000000002";
    private const string PitchReaderId = "01JNTFRDR00000000000000003";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly string _dbName = $"NotificationTriggersDb_{Guid.NewGuid():N}";
    private readonly WebApplicationFactory<PublicProgram> _publicFactory;
    private readonly string _author1Token;
    private readonly string _plainReaderToken;

    public NotificationTriggersIntegrationTests()
    {
        _publicFactory = new WebApplicationFactory<PublicProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=UnusedInTest;",
                    ["Jwt:Issuer"] = "https://magizine-public.test",
                    ["Jwt:Audience"] = "magizine-public-api",
                    ["Jwt:Key"] = TestJwtKey,
                    ["Jwt:AccessTokenExpiryMinutes"] = "15"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                var toRemove = services
                    .Where(d =>
                        d.ServiceType == typeof(DbContextOptions<MagizineDbContext>) ||
                        d.ServiceType == typeof(DbContextOptions) ||
                        d.ServiceType == typeof(DapperService))
                    .ToList();
                foreach (var d in toRemove) services.Remove(d);

                var provider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();

                services.AddDbContext<MagizineDbContext>(options =>
                    options.UseInMemoryDatabase(_dbName).UseInternalServiceProvider(provider));
                services.AddScoped<DapperService, NotificationInMemoryDapperService>();
            });
        });

        using var scope = _publicFactory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();

        var author1Issued = jwt.Generate(Author1ReaderId, "hana", MagizineClaims.ReaderRole);
        var plainIssued = jwt.Generate(PlainReaderId, "plain", MagizineClaims.ReaderRole);

        SeedBaseData(author1Issued.SessionId, plainIssued.SessionId);

        _author1Token = author1Issued.Token;
        _plainReaderToken = plainIssued.Token;
    }

    private (IServiceScope Scope, MagizineDbContext Db) OpenDbScope()
    {
        var scope = _publicFactory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        return (scope, db);
    }

    private void SeedBaseData(string authorSessionId, string plainSessionId)
    {
        var (scope, db) = OpenDbScope();
        using var _ = scope;
        var now = DateTimeOffset.UtcNow;

        db.TblAdmins.AddRange(
            new TblAdmin
            {
                AdminId = AdminId,
                Username = "chief",
                Email = "chief@example.test",
                PasswordHash = "hash",
                Role = EnumAdminRole.Admin.ToDbString(),
                IsActive = true,
                CreatedAt = now
            },
            new TblAdmin
            {
                AdminId = EditorId,
                Username = "editor",
                Email = "editor@example.test",
                PasswordHash = "hash",
                Role = EnumAdminRole.Editor.ToDbString(),
                IsActive = true,
                CreatedAt = now
            },
            new TblAdmin
            {
                AdminId = InactiveAdminId,
                Username = "paused",
                Email = "paused@example.test",
                PasswordHash = "hash",
                Role = EnumAdminRole.Admin.ToDbString(),
                IsActive = false,
                CreatedAt = now
            });

        db.TblArticleCategories.Add(new TblArticleCategory
        {
            ArticleCategoryId = CategoryId,
            Name = "Musings",
            Slug = "musings",
            SortOrder = 1,
            CreatedAt = now
        });

        db.TblReaders.AddRange(
            new TblReader
            {
                ReaderId = Author1ReaderId,
                FirstName = "Hana",
                LastName = "Mori",
                Username = "hana",
                Email = "hana@example.test",
                PasswordHash = "hash",
                IsActive = true,
                ActiveSessionId = authorSessionId,
                RefreshTokenHash = "active-refresh-1",
                CreatedAt = now
            },
            new TblReader
            {
                ReaderId = PlainReaderId,
                FirstName = "Plain",
                LastName = "Reader",
                Username = "plain",
                Email = "plain@example.test",
                PasswordHash = "hash",
                IsActive = true,
                ActiveSessionId = plainSessionId,
                RefreshTokenHash = "active-refresh-2",
                CreatedAt = now
            },
            new TblReader
            {
                ReaderId = PitchReaderId,
                FirstName = "Mya",
                LastName = "Khin",
                Username = "mya",
                Email = "mya@example.test",
                PasswordHash = "hash",
                EmailVerifiedAt = now,
                IsActive = true,
                CreatedAt = now
            });

        db.TblAuthors.AddRange(
            new TblAuthor
            {
                AuthorId = Author1Id,
                ReaderId = Author1ReaderId,
                FirstName = "Hana",
                LastName = "Mori",
                Email = "hana@example.test",
                PasswordHash = "hash",
                Slug = "hana-mori",
                IsApproved = true,
                IsActive = true,
                CreatedAt = now
            },
            new TblAuthor
            {
                AuthorId = Author2Id,
                FirstName = "Other",
                LastName = "Author",
                Email = "other@example.test",
                PasswordHash = "hash",
                Slug = "other-author",
                IsApproved = true,
                IsActive = true,
                CreatedAt = now
            });

        db.SaveChanges();
    }

    [Fact]
    public async Task AllFiveEventTriggers_StageExpectedRecipientRows_AndSupportPerStaffReadIsolation()
    {
        var htmlSanitizer = new StoryHtmlSanitizer();
        var passwordHasher = new PasswordHasher();

        // 1. Story submitted -> active Admin + active Editor (NOT inactive Admin)
        string draftId;
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            draftId = Ulid.NewUlid().ToString();
            db.TblRequestArticles.Add(new TblRequestArticle
            {
                RequestArticleId = draftId,
                Title = "Morning Light",
                Slug = "morning-light",
                Body = "<p>A quiet essay about dawn.</p>",
                ArticleCategoryId = CategoryId,
                AuthorId = Author1Id,
                Status = EnumRequestArticleStatus.Draft.ToDbString(),
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();

            var authorArticles = new AuthorArticleService(
                db,
                new NotificationInMemoryDapperService(db),
                new NotificationNoOpFileStorage(),
                htmlSanitizer,
                NullLogger<AuthorArticleService>.Instance,
                TimeProvider.System);

            var submitRes = await authorArticles.SubmitForReviewAsync(
                Author1Id,
                new RequestArticleDetailReqModel { RequestArticleId = draftId });
            submitRes.IsSuccess.Should().BeTrue();
        }

        // Verify per-staff rows & independent read state
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var submitNotifs = await db.TblNotifications
                .Where(n => n.RelatedEntityId == draftId)
                .ToListAsync();
            submitNotifs.Select(n => n.RecipientAdminId).Should().BeEquivalentTo([AdminId, EditorId]);
            submitNotifs.Should().NotContain(n => n.RecipientAdminId == InactiveAdminId);

            var adminNotifService = new NotificationService(db, TimeProvider.System, NullLogger<NotificationService>.Instance);
            var adminRowId = submitNotifs.Single(n => n.RecipientAdminId == AdminId).NotificationId;

            (await adminNotifService.MarkReadAsync(AdminId, adminRowId)).IsSuccess.Should().BeTrue();
            (await adminNotifService.UnreadCountAsync(AdminId)).Data.Should().Be(0);
            (await adminNotifService.UnreadCountAsync(EditorId)).Data.Should().Be(1);
        }

        // 2. Story returned -> Author1 notified; resubmit -> Staff notified; publish -> Author1 notified
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var adminReqService = new AdminRequestArticleService(
                db,
                new NotificationInMemoryDapperService(db),
                passwordHasher,
                htmlSanitizer,
                CreateAdminContextAccessor(AdminId, "Admin"),
                NullLogger<AdminRequestArticleService>.Instance,
                TimeProvider.System);

            var initialVersion = (await db.TblRequestArticles.AsNoTracking().SingleAsync(r => r.RequestArticleId == draftId)).ReviewVersion;
            var returnRes = await adminReqService.ReviewRequestArticle(new ReviewRequestArticleReqModel
            {
                RequestArticleId = draftId,
                Status = "Rejected",
                AdminNotes = "Tighten the opening paragraph.",
                ReviewVersion = initialVersion
            });
            returnRes.IsSuccess.Should().BeTrue();

            var authorArticles = new AuthorArticleService(
                db,
                new NotificationInMemoryDapperService(db),
                new NotificationNoOpFileStorage(),
                htmlSanitizer,
                NullLogger<AuthorArticleService>.Instance,
                TimeProvider.System);

            var resubmitRes = await authorArticles.SubmitForReviewAsync(
                Author1Id,
                new RequestArticleDetailReqModel { RequestArticleId = draftId });
            resubmitRes.IsSuccess.Should().BeTrue();

            var resubmittedVersion = (await db.TblRequestArticles.AsNoTracking().SingleAsync(r => r.RequestArticleId == draftId)).ReviewVersion;
            var publishRes = await adminReqService.ReviewRequestArticle(new ReviewRequestArticleReqModel
            {
                RequestArticleId = draftId,
                Status = "Approved",
                ReviewVersion = resubmittedVersion
            });
            publishRes.IsSuccess.Should().BeTrue();
        }

        // 3. New Pitch -> Active Staff; Open Writing -> Newly opened Author
        string pitchId;
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var publicPitchService = new PublicRequestArticleService(
                db,
                passwordHasher,
                CreateReaderContextAccessor(PitchReaderId),
                NullLogger<PublicRequestArticleService>.Instance,
                TimeProvider.System);

            var pitchRes = await publicPitchService.SubmitPitchAsync(new SubmitPitchReqModel
            {
                ProposedTitle = "Tea Houses of Yangon",
                PitchBody = "A photo essay about morning tea shops.",
                ArticleCategoryId = CategoryId
            });
            pitchRes.IsSuccess.Should().BeTrue();
            pitchId = pitchRes.Data!;

            var pitchStaffNotifs = await db.TblNotifications
                .Where(n => n.RelatedEntityId == pitchId && n.RecipientAdminId != null)
                .ToListAsync();
            pitchStaffNotifs.Select(n => n.RecipientAdminId).Should().BeEquivalentTo([AdminId, EditorId]);

            var adminReqService = new AdminRequestArticleService(
                db,
                new NotificationInMemoryDapperService(db),
                passwordHasher,
                htmlSanitizer,
                CreateAdminContextAccessor(AdminId, "Admin"),
                NullLogger<AdminRequestArticleService>.Instance,
                TimeProvider.System);

            var openRes = await adminReqService.ResolveWritingAsync(new OpenWritingReqModel
            {
                ReaderId = PitchReaderId,
                RequestArticleId = pitchId,
                Decision = "Open"
            });
            openRes.IsSuccess.Should().BeTrue();

            var newAuthor = await db.TblAuthors.FirstAsync(a => a.ReaderId == PitchReaderId);
            var openNotif = await db.TblNotifications
                .FirstOrDefaultAsync(n => n.RecipientAuthorId == newAuthor.AuthorId && n.Type == EnumNotificationType.Author.ToDbString());
            openNotif.Should().NotBeNull();
            openNotif!.Title.Should().Contain("Writing desk opened");
        }

        // 4. New Contact Message -> Active Admins ONLY (Editor excluded)
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var contactService = new ContactService(db, TimeProvider.System, NullLogger<ContactService>.Instance);
            var contactRes = await contactService.SubmitAsync(new PublicContactSubmitReqModel
            {
                SenderName = "Lina",
                SenderEmail = "lina@example.test",
                Subject = "Press inquiry",
                MessageBody = "Hello editorial desk."
            });
            contactRes.IsSuccess.Should().BeTrue();

            var contactNotifs = await db.TblNotifications
                .Where(n => n.RelatedEntityId == contactRes.Data)
                .ToListAsync();
            contactNotifs.Select(n => n.RecipientAdminId).Should().BeEquivalentTo([AdminId]);
        }

        // 5. Author Notification HTTP endpoints + AuthorDeskPolicy + cross-author ownership isolation
        string otherAuthorNotifId;
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            otherAuthorNotifId = Ulid.NewUlid().ToString();
            db.TblNotifications.Add(new TblNotification
            {
                NotificationId = otherAuthorNotifId,
                RecipientAuthorId = Author2Id,
                Title = "Private to author 2",
                Message = "Should not be readable by author 1",
                Type = EnumNotificationType.Article.ToDbString(),
                IsRead = false,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var plainClient = CreatePublicClient(_plainReaderToken);
        var forbiddenRes = await plainClient.PostAsJsonAsync("/api/public/author/notification/UnreadCount", new { });
        forbiddenRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var forbiddenEnv = await forbiddenRes.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        forbiddenEnv!.RespCode.Should().Be(JsonResource.Forbidden);

        using var author1Client = CreatePublicClient(_author1Token);

        // Author1 should have 2 unread notifications: Return + Publish
        var unreadRes = await (await author1Client.PostAsJsonAsync("/api/public/author/notification/UnreadCount", new { }))
            .Content.ReadFromJsonAsync<Result<int>>(JsonOptions);
        unreadRes!.IsSuccess.Should().BeTrue();
        unreadRes.Data.Should().Be(2);

        var listRes = await (await author1Client.PostAsJsonAsync(
                "/api/public/author/notification/List",
                new NotificationListReqModel { Page = 1, PageSize = 10 }))
            .Content.ReadFromJsonAsync<Result<PagedResult<StaffNotificationResModel>>>(JsonOptions);
        listRes!.Data!.Items.Should().HaveCount(2);
        listRes.Data.Items.Select(i => i.Title).Should().Contain(["Story published", "Story returned for edits"]);

        // Cross-author MarkRead rejected with ME#000
        var crossMark = await (await author1Client.PostAsJsonAsync(
                "/api/public/author/notification/MarkRead",
                new NotificationIdReqModel { NotificationId = otherAuthorNotifId }))
            .Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        crossMark!.IsError.Should().BeTrue();
        crossMark.RespCode.Should().Be(JsonResource.NotExist);

        // MarkAllRead clears Author1's 2 unread notifications without touching Author2
        var markAll = await (await author1Client.PostAsJsonAsync("/api/public/author/notification/MarkAllRead", new { }))
            .Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        markAll!.IsSuccess.Should().BeTrue();

        var unreadAfter = await (await author1Client.PostAsJsonAsync("/api/public/author/notification/UnreadCount", new { }))
            .Content.ReadFromJsonAsync<Result<int>>(JsonOptions);
        unreadAfter!.Data.Should().Be(0);
    }

    private HttpClient CreatePublicClient(string token)
    {
        var client = _publicFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static IHttpContextAccessor CreateAdminContextAccessor(string adminId, string role)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(MagizineClaims.Subject, adminId),
            new Claim(MagizineClaims.Role, role)
        ], "Test");
        return new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
    }

    private static IHttpContextAccessor CreateReaderContextAccessor(string readerId)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(MagizineClaims.Subject, readerId),
            new Claim(MagizineClaims.Role, MagizineClaims.ReaderRole)
        ], "Test");
        return new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
    }

    public void Dispose()
    {
        _publicFactory.Dispose();
    }
}
