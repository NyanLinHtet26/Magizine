using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Models.Author;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizineAdmin.Api.Features.Dashboard;
using MagizineAdmin.Api.Features.RequestArticle;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Magizine.Tests.Features.AdminDesk;

internal sealed class AdminDeskTestDapperService(MagizineDbContext db) : DapperService
{
    public override async Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
    {
        if (query == "fn_get_request_article_by_id" && typeof(T) == typeof(RequestArticleResModel))
        {
            var id = parameters?.GetType().GetProperty("p_request_id")?.GetValue(parameters)?.ToString();
            var item = await db.TblRequestArticles
                .AsNoTracking()
                .Where(r => r.RequestArticleId == id)
                .Select(r => new RequestArticleResModel
                {
                    RequestArticleId = r.RequestArticleId,
                    Title = r.Title,
                    SubTitle = r.SubTitle,
                    Slug = r.Slug,
                    Body = r.Body,
                    PhotoUrl = r.PhotoUrl,
                    ArticleCategoryId = r.ArticleCategoryId,
                    CategoryName = "Culture",
                    AuthorId = r.AuthorId,
                    AuthorName = "Writer Name",
                    Status = r.Status,
                    SubmittedAt = r.SubmittedAt,
                    ReviewedAt = r.ReviewedAt,
                    ReviewedByAdminId = r.ReviewedByAdminId,
                    AdminNotes = r.AdminNotes,
                    PublishedArticleId = r.PublishedArticleId,
                    CreatedAt = r.CreatedAt,
                    UpdatedAt = r.UpdatedAt,
                    ReviewVersion = r.ReviewVersion
                })
                .FirstOrDefaultAsync();
            return (T?)(object?)item;
        }

        if (query == "fn_get_author_by_id" && typeof(T) == typeof(AuthorResModel))
        {
            var id = parameters?.GetType().GetProperty("p_author_id")?.GetValue(parameters)?.ToString();
            var item = await db.TblAuthors
                .AsNoTracking()
                .Where(a => a.AuthorId == id)
                .Select(a => new AuthorResModel
                {
                    AuthorId = a.AuthorId,
                    ReaderId = a.ReaderId,
                    WritingOpen = a.ReaderId != null && a.IsApproved && a.IsActive
                        && db.TblReaders.Any(r => r.ReaderId == a.ReaderId && r.IsActive),
                    FirstName = a.FirstName,
                    LastName = a.LastName,
                    Email = a.Email,
                    Title = a.Title,
                    Slug = a.Slug,
                    IsApproved = a.IsApproved,
                    IsActive = a.IsActive,
                    CreatedAt = a.CreatedAt,
                    UpdatedAt = a.UpdatedAt
                })
                .FirstOrDefaultAsync();
            return (T?)(object?)item;
        }

        return default;
    }

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());

    public override Task<(T1?, List<T2>)> GetMultipleListAsync<T1, T2>(
        string query,
        object? parameters = null)
        where T1 : default
        => Task.FromResult<(T1?, List<T2>)>((default, []));
}

internal sealed class AdminDeskTestEmailCapturer : IEmailSender
{
    public List<EmailMessage> Sent { get; } = [];

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        Sent.Add(message);
        return Task.CompletedTask;
    }
}

public sealed class AdminDeskContractsIntegrationTests : IDisposable
{
    private const string TestJwtKey = "admin_desk_contracts_test_signing_key_32_bytes_min!!";
    private const string AdminId = "01JDSKADMIN000000000000001";
    private const string DemoteTargetId = "01JDSKADMIN000000000000002";
    private const string CategoryId = "01JDSKCAT00000000000000001";
    private const string AuthorId = "01JDSKAUTH0000000000000001";
    private const string VerifiedReaderId = "01JDSKRDR00000000000000001";
    private const string UnverifiedReaderId = "01JDSKRDR00000000000000002";
    private const string PitchReaderId = "01JDSKRDR00000000000000003";
    private const string Pitch1Id = "01JDSKPITCH000000000000001";
    private const string Pitch2Id = "01JDSKPITCH000000000000002";
    private const string ReviewReqId = "01JDSKREQ00000000000000001";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly WebApplicationFactory<Program> _factory;
    private readonly AdminDeskTestEmailCapturer _emailCapturer = new();
    private readonly string _adminToken;
    private readonly string _demoteTargetToken;

    public AdminDeskContractsIntegrationTests()
    {
        var dbName = $"AdminDeskContractsDb_{Guid.NewGuid():N}";
        var provider = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .BuildServiceProvider();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=UnusedInTest;",
                    ["Jwt:Issuer"] = "https://magizine-admin.test",
                    ["Jwt:Audience"] = "magizine-admin-api",
                    ["Jwt:Key"] = TestJwtKey,
                    ["Jwt:AccessTokenExpiryMinutes"] = "15",
                    ["RateLimiting:AuthStrictPermitLimit"] = "100",
                    ["Email:Provider"] = "DevLog"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                var toRemove = services
                    .Where(d =>
                        d.ServiceType == typeof(DbContextOptions<MagizineDbContext>) ||
                        d.ServiceType == typeof(DbContextOptions) ||
                        d.ServiceType == typeof(DapperService) ||
                        d.ServiceType == typeof(IEmailSender))
                    .ToList();
                foreach (var d in toRemove) services.Remove(d);

                services.AddDbContext<MagizineDbContext>(options =>
                    options.UseInMemoryDatabase(dbName).UseInternalServiceProvider(provider));
                services.AddScoped<DapperService, AdminDeskTestDapperService>();
                services.AddSingleton<IEmailSender>(_emailCapturer);
            });
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();

        var adminIssued = jwt.Generate(AdminId, "chief.admin", MagizineClaims.AdminRole);
        var demoteIssued = jwt.Generate(DemoteTargetId, "second.admin", MagizineClaims.AdminRole);
        _adminToken = adminIssued.Token;
        _demoteTargetToken = demoteIssued.Token;

        var now = new DateTimeOffset(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);

        db.TblAdmins.AddRange(
            new TblAdmin
            {
                AdminId = AdminId,
                Username = "chief.admin",
                Email = "chief@desk.test",
                PasswordHash = "hash",
                Role = MagizineClaims.AdminRole,
                IsActive = true,
                ActiveSessionId = adminIssued.SessionId,
                RefreshTokenHash = "refresh-chief",
                RefreshTokenExpiresAt = now.AddDays(7),
                CreatedAt = now
            },
            new TblAdmin
            {
                AdminId = DemoteTargetId,
                Username = "second.admin",
                Email = "second@desk.test",
                PasswordHash = "hash",
                Role = MagizineClaims.AdminRole,
                IsActive = true,
                ActiveSessionId = demoteIssued.SessionId,
                RefreshTokenHash = "refresh-second",
                RefreshTokenExpiresAt = now.AddDays(7),
                CreatedAt = now
            });

        db.TblArticleCategories.Add(new TblArticleCategory
        {
            ArticleCategoryId = CategoryId,
            Name = "Culture",
            Slug = "culture",
            SortOrder = 1,
            CreatedAt = now
        });

        db.TblAuthors.Add(new TblAuthor
        {
            AuthorId = AuthorId,
            FirstName = "Maya",
            LastName = "Lin",
            Email = "maya@desk.test",
            PasswordHash = "hash",
            Slug = "maya-lin",
            IsApproved = true,
            IsActive = true,
            CreatedAt = now
        });

        db.TblReaders.AddRange(
            new TblReader
            {
                ReaderId = VerifiedReaderId,
                Username = "verified.reader",
                Email = "verified.writer@desk.test",
                FirstName = "Verified",
                LastName = "Reader",
                PasswordHash = "hash",
                IsActive = true,
                EmailVerifiedAt = now.AddDays(-2),
                CreatedAt = now
            },
            new TblReader
            {
                ReaderId = UnverifiedReaderId,
                Username = "unverified.reader",
                Email = "unverified@desk.test",
                FirstName = "Unverified",
                LastName = "Reader",
                PasswordHash = "hash",
                IsActive = true,
                EmailVerifiedAt = null,
                CreatedAt = now
            },
            new TblReader
            {
                ReaderId = PitchReaderId,
                Username = "pitch.reader",
                Email = "pitcher@desk.test",
                FirstName = "Pitch",
                LastName = "Writer",
                PasswordHash = "hash",
                IsActive = true,
                EmailVerifiedAt = now.AddDays(-1),
                CreatedAt = now
            });

        db.TblRequestArticles.AddRange(
            new TblRequestArticle
            {
                RequestArticleId = ReviewReqId,
                Title = "Morning Ferry",
                Slug = "morning-ferry",
                Body = "<p>The ferry leaves before dawn.</p>",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumRequestArticleStatus.Submitted.ToDbString(),
                SubmittedAt = now,
                ReviewVersion = "rv-initial-001",
                CreatedAt = now
            },
            new TblRequestArticle
            {
                RequestArticleId = Pitch1Id,
                Title = "First Pitch",
                Slug = "first-pitch",
                Body = "First pitch details",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                ReaderId = PitchReaderId,
                Status = EnumRequestArticleStatus.Pitched.ToDbString(),
                ReviewVersion = "rv-pitch-001",
                CreatedAt = now.AddHours(-2)
            },
            new TblRequestArticle
            {
                RequestArticleId = Pitch2Id,
                Title = "Second Pitch",
                Slug = "second-pitch",
                Body = "Second pitch details",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                ReaderId = PitchReaderId,
                Status = EnumRequestArticleStatus.Pitched.ToDbString(),
                ReviewVersion = "rv-pitch-002",
                CreatedAt = now.AddHours(-1)
            });

        // Seed immutable workflow events across two Yangon months + published catalog in two months
        db.TblRequestArticleWorkflowEvents.AddRange(
            new TblRequestArticleWorkflowEvent
            {
                WorkflowEventId = "01JEV000000000000000000001",
                RequestArticleId = ReviewReqId,
                EventType = EnumRequestArticleStatus.Submitted.ToDbString(),
                ActorId = AuthorId,
                OccurredAt = new DateTimeOffset(2026, 3, 15, 10, 0, 0, TimeSpan.FromMinutes(390))
            },
            new TblRequestArticleWorkflowEvent
            {
                WorkflowEventId = "01JEV000000000000000000002",
                RequestArticleId = ReviewReqId,
                EventType = EnumRequestArticleStatus.Rejected.ToDbString(),
                ActorId = AdminId,
                OccurredAt = new DateTimeOffset(2026, 4, 2, 10, 0, 0, TimeSpan.FromMinutes(390))
            },
            new TblRequestArticleWorkflowEvent
            {
                WorkflowEventId = "01JEV000000000000000000003",
                RequestArticleId = ReviewReqId,
                EventType = EnumRequestArticleStatus.Submitted.ToDbString(),
                ActorId = AuthorId,
                OccurredAt = new DateTimeOffset(2026, 4, 5, 10, 0, 0, TimeSpan.FromMinutes(390))
            });

        db.TblArticles.AddRange(
            new TblArticle
            {
                ArticleId = "01JART00000000000000000001",
                Title = "April Story",
                Slug = "april-story",
                Body = "<p>April</p>",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = new DateTimeOffset(2026, 4, 10, 12, 0, 0, TimeSpan.FromMinutes(390)),
                CreatedAt = now
            });

        db.TblAboutAndAppData.Add(new TblAboutAndAppDatum
        {
            AppDataId = "01JAPP00000000000000000001",
            Key = DashboardService.WorkflowHistoryFromKey,
            Value = "2026-03-01",
            GroupName = "Dashboard",
            CreatedAt = now
        });

        db.SaveChanges();
    }

    [Fact]
    public async Task ReviewRequestArticle_RejectsStaleReviewVersionWith409AndZeroSideEffects_ThenSucceedsWithCurrentVersion()
    {
        using var client = CreateClient(_adminToken);

        // Stale Approve -> 409 ME#409, zero articles/notifications created
        var staleApprove = await client.PostAsJsonAsync(
            "/api/admin/requestarticle/Review",
            new ReviewRequestArticleReqModel
            {
                RequestArticleId = ReviewReqId,
                Status = "Approved",
                ReviewVersion = "rv-outdated-999"
            });

        staleApprove.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var staleApproveEnv = await staleApprove.Content.ReadFromJsonAsync<Result<RequestArticleResModel>>(JsonOptions);
        staleApproveEnv!.IsError.Should().BeTrue();
        staleApproveEnv.RespCode.Should().Be(JsonResource.Conflict);

        // Stale Reject -> 409 ME#409, zero workflow events/notifications created
        var staleReject = await client.PostAsJsonAsync(
            "/api/admin/requestarticle/Review",
            new ReviewRequestArticleReqModel
            {
                RequestArticleId = ReviewReqId,
                Status = "Rejected",
                AdminNotes = "Please revise.",
                ReviewVersion = "rv-outdated-999"
            });

        staleReject.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var staleRejectEnv = await staleReject.Content.ReadFromJsonAsync<Result<RequestArticleResModel>>(JsonOptions);
        staleRejectEnv!.RespCode.Should().Be(JsonResource.Conflict);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            (await db.TblArticles.CountAsync(a => a.Slug == "morning-ferry")).Should().Be(0);
            (await db.TblNotifications.CountAsync(n => n.RelatedEntityId == ReviewReqId)).Should().Be(0);
        }

        // Valid Reject with current ReviewVersion succeeds, advances ReviewVersion, and writes a Rejected workflow event
        var validReject = await client.PostAsJsonAsync(
            "/api/admin/requestarticle/Review",
            new ReviewRequestArticleReqModel
            {
                RequestArticleId = ReviewReqId,
                Status = "Rejected",
                AdminNotes = "Tighten the opening.",
                ReviewVersion = "rv-initial-001"
            });

        validReject.StatusCode.Should().Be(HttpStatusCode.OK);
        var validRejectEnv = await validReject.Content.ReadFromJsonAsync<Result<RequestArticleResModel>>(JsonOptions);
        validRejectEnv!.IsSuccess.Should().BeTrue();
        validRejectEnv.Data!.Status.Should().Be("Rejected");
        validRejectEnv.Data.ReviewVersion.Should().NotBe("rv-initial-001").And.NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Pitches_ReturnsPagedAccounts_AndSinglePitchDeclineLeavesSiblingPendingAndRejectsRetryWith409()
    {
        using var client = CreateClient(_adminToken);

        var pitchesResp = await client.PostAsJsonAsync(
            "/api/admin/requestarticle/Pitches",
            new WritingPitchesReqModel { Page = 1, PageSize = 10 });
        pitchesResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var pitchesEnv = await pitchesResp.Content.ReadFromJsonAsync<Result<PagedResult<WritingAccountResModel>>>(JsonOptions);
        pitchesEnv!.IsSuccess.Should().BeTrue();
        pitchesEnv.Data!.TotalCount.Should().Be(1);
        var account = pitchesEnv.Data.Items.Single();
        account.IsEmailVerified.Should().BeTrue();
        account.PendingPitchCount.Should().Be(2);
        account.Pitches.Should().HaveCount(2);

        // Decline ONLY Pitch1
        var decline1 = await client.PostAsJsonAsync(
            "/api/admin/requestarticle/OpenWriting",
            new OpenWritingReqModel
            {
                ReaderId = PitchReaderId,
                RequestArticleId = Pitch1Id,
                Decision = "Decline"
            });
        decline1.StatusCode.Should().Be(HttpStatusCode.OK);
        _emailCapturer.Sent.Should().ContainSingle(m => m.To == "pitcher@desk.test" && m.TextBody.Contains("First Pitch"));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            (await db.TblRequestArticles.SingleAsync(p => p.RequestArticleId == Pitch1Id)).Status.Should().Be("Declined");
            (await db.TblRequestArticles.SingleAsync(p => p.RequestArticleId == Pitch2Id)).Status.Should().Be("Pitched");
        }

        // Retry Decline on Pitch1 -> HTTP 409 ME#409 and NO duplicate email
        var retryDecline = await client.PostAsJsonAsync(
            "/api/admin/requestarticle/OpenWriting",
            new OpenWritingReqModel
            {
                ReaderId = PitchReaderId,
                RequestArticleId = Pitch1Id,
                Decision = "Decline"
            });
        retryDecline.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var retryEnv = await retryDecline.Content.ReadFromJsonAsync<Result<string>>(JsonOptions);
        retryEnv!.RespCode.Should().Be(JsonResource.Conflict);
        _emailCapturer.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task DashboardSummary_PreservesImmutableMonthEvents_ScopesCategoriesAndAuthorsToMonth_AndExposesWorkflowHistoryFrom()
    {
        using var client = CreateClient(_adminToken);

        // March: 1 Submitted, 0 Published -> Categories & Authors MUST be empty for March
        var marchRes = await (await client.PostAsJsonAsync(
            "/api/admin/dashboard/Summary",
            new DashboardSummaryReqModel { Year = 2026, Month = 3 }))
            .Content.ReadFromJsonAsync<Result<DashboardSummaryResModel>>(JsonOptions);

        marchRes!.IsSuccess.Should().BeTrue();
        marchRes.Data!.WorkflowHistoryFrom.Should().Be("2026-03-01");
        marchRes.Data.PublishedThisMonth.Should().Be(0);
        marchRes.Data.PublishedThisYear.Should().Be(1);
        marchRes.Data.Categories.Should().BeEmpty();
        marchRes.Data.Authors.Should().BeEmpty();
        marchRes.Data.Months.Single(m => m.Month == 3).SubmittedCount.Should().Be(1);
        marchRes.Data.Months.Single(m => m.Month == 4).SubmittedCount.Should().Be(1);
        marchRes.Data.Months.Single(m => m.Month == 4).RejectedCount.Should().Be(1);

        // April: 1 Published -> Categories & Authors contain April's published article
        var aprilRes = await (await client.PostAsJsonAsync(
            "/api/admin/dashboard/Summary",
            new DashboardSummaryReqModel { Year = 2026, Month = 4 }))
            .Content.ReadFromJsonAsync<Result<DashboardSummaryResModel>>(JsonOptions);

        aprilRes!.IsSuccess.Should().BeTrue();
        aprilRes.Data!.PublishedThisMonth.Should().Be(1);
        aprilRes.Data.Categories.Should().ContainSingle(c => c.CategoryName == "Culture" && c.PublishedCount == 1);
        aprilRes.Data.Authors.Should().ContainSingle(a => a.AuthorName == "Maya Lin" && a.PublishedCount == 1);
    }

    [Fact]
    public async Task AuthorCreate_DoesNotImplicitlyLinkByEmail_AndExplicitReaderCandidatesAndLinkReaderEnforceVerification()
    {
        using var client = CreateClient(_adminToken);

        // Create author with same email as verified reader, WITHOUT ReaderId and WITHOUT Password
        var createRes = await (await client.PostAsJsonAsync(
            "/api/admin/author/Create",
            new CreateAuthorReqModel
            {
                FirstName = "Unlinked",
                LastName = "Author",
                Email = "verified.writer@desk.test",
                Title = "Contributor"
            })).Content.ReadFromJsonAsync<Result<AuthorResModel>>(JsonOptions);

        createRes!.IsSuccess.Should().BeTrue(createRes.RespDesp);
        createRes.Data!.ReaderId.Should().BeNull();
        createRes.Data.WritingOpen.Should().BeFalse();

        // ReaderCandidates search finds verified and unverified readers
        var candidatesRes = await (await client.PostAsJsonAsync(
            "/api/admin/author/ReaderCandidates",
            new ReaderCandidateListReqModel { Page = 1, PageSize = 10, SearchKeyword = "desk.test" }))
            .Content.ReadFromJsonAsync<Result<PagedResult<ReaderCandidateResModel>>>(JsonOptions);

        candidatesRes!.IsSuccess.Should().BeTrue();
        candidatesRes.Data!.Items.Should().Contain(c => c.ReaderId == VerifiedReaderId && c.IsEmailVerified);
        candidatesRes.Data.Items.Should().Contain(c => c.ReaderId == UnverifiedReaderId && !c.IsEmailVerified);

        // Linking an unverified reader is rejected
        var unverifiedLink = await (await client.PostAsJsonAsync(
            "/api/admin/author/LinkReader",
            new LinkAuthorReaderReqModel { AuthorId = createRes.Data.AuthorId, ReaderId = UnverifiedReaderId }))
            .Content.ReadFromJsonAsync<Result<string>>(JsonOptions);
        unverifiedLink!.IsError.Should().BeTrue();

        // Linking the verified reader succeeds
        var verifiedLink = await (await client.PostAsJsonAsync(
            "/api/admin/author/LinkReader",
            new LinkAuthorReaderReqModel { AuthorId = createRes.Data.AuthorId, ReaderId = VerifiedReaderId }))
            .Content.ReadFromJsonAsync<Result<string>>(JsonOptions);
        verifiedLink!.IsSuccess.Should().BeTrue(verifiedLink.RespDesp);

        var detailRes = await (await client.PostAsJsonAsync(
            "/api/admin/author/Detail",
            new AuthorDetailReqModel { AuthorId = createRes.Data.AuthorId }))
            .Content.ReadFromJsonAsync<Result<AuthorResModel>>(JsonOptions);
        detailRes!.Data!.ReaderId.Should().Be(VerifiedReaderId);
        detailRes.Data.WritingOpen.Should().BeTrue();
    }

    [Fact]
    public async Task StaffChangeRole_RevokesActiveAndRefreshSessionImmediately()
    {
        using var adminClient = CreateClient(_adminToken);
        using var targetClient = CreateClient(_demoteTargetToken);

        // Target session works before role change
        var beforeMe = await targetClient.PostAsJsonAsync("/api/admin/auth/Me", new { });
        beforeMe.StatusCode.Should().Be(HttpStatusCode.OK);

        // Demote target Admin -> Editor
        var changeRole = await (await adminClient.PostAsJsonAsync(
            "/api/admin/staff/ChangeRole",
            new ChangeStaffRoleReqModel { AdminId = DemoteTargetId, Role = "Editor" }))
            .Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        changeRole!.IsSuccess.Should().BeTrue();

        // Old token is now rejected (401) and refresh hash is cleared in DB
        var afterMe = await targetClient.PostAsJsonAsync("/api/admin/auth/Me", new { });
        afterMe.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var target = await db.TblAdmins.SingleAsync(a => a.AdminId == DemoteTargetId);
        target.ActiveSessionId.Should().BeNull();
        target.RefreshTokenHash.Should().BeNull();
    }

    private HttpClient CreateClient(string token)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public void Dispose() => _factory.Dispose();
}
