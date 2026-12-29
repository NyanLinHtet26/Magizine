using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.Exceptions;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Magizine.Tests.Features.AdminOffice;

internal sealed class AdminOfficeNoOpDapperService : DapperService
{
    public override Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
        => Task.FromResult<T?>(default);

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());

    public override Task<PagedResult<T>> GetPagedListAsync<T>(
        string query,
        object? parameters,
        string splitOn,
        PageRequest pageReq)
        => Task.FromResult(PagedResult<T>.Empty(pageReq.Page, pageReq.PageSize));
}

public sealed class AdminOfficeIntegrationTests : IDisposable
{
    private const string TestJwtKey = "admin_office_test_signing_key_must_be_at_least_32_bytes_long!";
    private const string SoleAdminId = "01JOFFADMIN000000000000001";
    private const string EditorId = "01JOFFEDIT0000000000000001";
    private const string CategoryId = "01JOFFCAT00000000000000001";
    private const string AuthorId = "01JOFFAUT00000000000000001";
    private const string Article1Id = "01JOFFART00000000000000001";
    private const string Article2Id = "01JOFFART00000000000000002";
    private const string NotifId = "01JOFFNTF00000000000000001";
    private const string ContactId = "01JOFFCNT00000000000000001";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _adminToken;
    private readonly string _editorToken;

    public AdminOfficeIntegrationTests()
    {
        var dbName = $"AdminOfficeDb_{Guid.NewGuid():N}";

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
                    ["Jwt:AccessTokenExpiryMinutes"] = "30",
                    ["RateLimiting:AuthStrictPermitLimit"] = "100"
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
                {
                    options.UseInMemoryDatabase(dbName);
                    options.UseInternalServiceProvider(provider);
                });

                services.AddScoped<DapperService, AdminOfficeNoOpDapperService>();
            });
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();

        var adminIssued = jwt.Generate(SoleAdminId, "chief.admin", MagizineClaims.AdminRole);
        var editorIssued = jwt.Generate(EditorId, "desk.editor", MagizineClaims.EditorRole);
        _adminToken = adminIssued.Token;
        _editorToken = editorIssued.Token;

        var now = DateTimeOffset.UtcNow;

        db.TblAdmins.AddRange(
            new TblAdmin
            {
                AdminId = SoleAdminId,
                Username = "chief.admin",
                Email = "chief@example.test",
                PasswordHash = "hash",
                Role = MagizineClaims.AdminRole,
                IsActive = true,
                ActiveSessionId = adminIssued.SessionId,
                RefreshTokenHash = "active-refresh-admin",
                RefreshTokenExpiresAt = now.AddDays(7),
                CreatedAt = now
            },
            new TblAdmin
            {
                AdminId = EditorId,
                Username = "desk.editor",
                Email = "editor@example.test",
                PasswordHash = "hash",
                Role = MagizineClaims.EditorRole,
                IsActive = true,
                ActiveSessionId = editorIssued.SessionId,
                RefreshTokenHash = "active-refresh-editor",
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
            FirstName = "Hana",
            LastName = "Mori",
            Email = "hana@example.test",
            PasswordHash = "unused",
            Slug = "hana-mori",
            IsApproved = true,
            IsActive = true,
            CreatedAt = now
        });

        db.TblArticles.AddRange(
            new TblArticle
            {
                ArticleId = Article1Id,
                Title = "Lead Cover Essay",
                Slug = "lead-cover-essay",
                Body = "<p>Essay 1</p>",
                PhotoUrl = "/uploads/articles/lead.webp",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now,
                ViewCount = 50,
                CreatedAt = now
            },
            new TblArticle
            {
                ArticleId = Article2Id,
                Title = "Second Feature Story",
                Slug = "second-feature-story",
                Body = "<p>Essay 2</p>",
                PhotoUrl = "/uploads/articles/second.webp",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now.AddHours(-2),
                ViewCount = 10,
                CreatedAt = now.AddHours(-2)
            });

        db.TblRequestArticles.Add(new TblRequestArticle
        {
            RequestArticleId = "01JOFFREQ00000000000000001",
            Title = "Pending Pitch",
            Slug = "pending-pitch",
            Body = "Pitch body",
            ArticleCategoryId = CategoryId,
            AuthorId = AuthorId,
            Status = EnumRequestArticleStatus.Pitched.ToDbString(),
            SubmittedAt = now,
            CreatedAt = now
        });

        db.TblNotifications.Add(new TblNotification
        {
            NotificationId = NotifId,
            RecipientAdminId = EditorId,
            Title = "New submission",
            Message = "A draft awaits review.",
            Type = EnumNotificationType.RequestArticle.ToDbString(),
            IsRead = false,
            CreatedAt = now
        });

        db.TblNewsletters.Add(new TblNewsletter
        {
            NewsletterId = "01JOFFNWS00000000000000001",
            Email = "reader@example.test",
            FullName = "Sophia Reader",
            SubscribedAt = now,
            IsActive = true,
            CreatedAt = now
        });

        db.TblContactMessages.Add(new TblContactMessage
        {
            ContactMessageId = ContactId,
            SenderName = "Lina",
            SenderEmail = "lina@example.test",
            Subject = "Print inquiry",
            MessageBody = "Where can I find issue 12?",
            IsRead = false,
            CreatedAt = now
        });

        db.TblStaffActivities.AddRange(
            new TblStaffActivity
            {
                ActivityId = "01JOFFACT00000000000000001",
                ActorAdminId = SoleAdminId,
                ActorName = "chief.admin",
                ActorRole = MagizineClaims.AdminRole,
                Action = EnumStaffActivityAction.Publish.ToDbString(),
                EntityType = EnumRelatedEntityType.Article.ToDbString(),
                EntityId = Article1Id,
                Summary = "Published Lead Cover Essay.",
                CreatedAt = now
            },
            new TblStaffActivity
            {
                ActivityId = "01JOFFACT00000000000000002",
                ActorAdminId = EditorId,
                ActorName = "desk.editor",
                ActorRole = MagizineClaims.EditorRole,
                Action = EnumStaffActivityAction.Login.ToDbString(),
                EntityType = EnumRelatedEntityType.Admin.ToDbString(),
                EntityId = EditorId,
                Summary = "Editor signed in.",
                CreatedAt = now.AddMinutes(-5)
            });

        db.SaveChanges();
    }

    [Fact]
    public async Task StaffCrud_EnforcesAdminOnly_LastAdminGuard_AndRevokesSessionOnPause()
    {
        using var editorClient = CreateClientWithToken(_editorToken);
        var editorStaffList = await editorClient.PostAsJsonAsync("/api/admin/staff/List", new StaffListReqModel());
        await AssertForbiddenAsync(editorStaffList);

        using var adminClient = CreateClientWithToken(_adminToken);

        // Cannot demote or pause the sole active administrator.
        var demoteLast = await adminClient.PostAsJsonAsync(
            "/api/admin/staff/ChangeRole",
            new ChangeStaffRoleReqModel { AdminId = SoleAdminId, Role = "Editor" });
        var demoteRes = await demoteLast.Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        demoteRes!.IsSuccess.Should().BeFalse();
        demoteRes.RespCode.Should().Be(JsonResource.Validation);

        var pauseLast = await adminClient.PostAsJsonAsync(
            "/api/admin/staff/ChangeStatus",
            new ChangeStaffStatusReqModel { AdminId = SoleAdminId, IsActive = false });
        var pauseRes = await pauseLast.Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        pauseRes!.IsSuccess.Should().BeFalse();
        pauseRes.RespCode.Should().Be(JsonResource.Validation);

        // Create a new Editor account, promote to Admin, then pause EditorId (revoking EditorId token immediately).
        var created = await adminClient.PostAsJsonAsync(
            "/api/admin/staff/Create",
            new CreateStaffReqModel
            {
                Username = "new.editor",
                Email = "new.editor@example.test",
                TemporaryPassword = "TempPassword123!",
                Role = "Editor"
            });
        created.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdRes = await created.Content.ReadFromJsonAsync<Result<StaffAccountResModel>>(JsonOptions);
        createdRes!.IsSuccess.Should().BeTrue();
        createdRes.Data!.Role.Should().Be("Editor");

        var pauseEditor = await adminClient.PostAsJsonAsync(
            "/api/admin/staff/ChangeStatus",
            new ChangeStaffStatusReqModel { AdminId = EditorId, IsActive = false });
        var pauseEditorRes = await pauseEditor.Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        pauseEditorRes!.IsSuccess.Should().BeTrue();

        // Paused editor's existing bearer token must immediately be rejected with 401.
        var editorMeAfterPause = await editorClient.GetAsync("/api/admin/auth/Me");
        editorMeAfterPause.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DashboardAndActivity_AllowStaff_AndScopeEditorActivityToSelf()
    {
        using var editorClient = CreateClientWithToken(_editorToken);
        var dashRes = await editorClient.PostAsJsonAsync("/api/admin/dashboard/Summary", new DashboardSummaryReqModel());
        dashRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var dash = await dashRes.Content.ReadFromJsonAsync<Result<DashboardSummaryResModel>>(JsonOptions);
        dash!.IsSuccess.Should().BeTrue();
        dash.Data!.TimeZone.Should().Be("Asia/Yangon");
        dash.Data.PublishedThisYear.Should().Be(2);
        dash.Data.OpenPitchCount.Should().Be(1);

        var editorActRes = await editorClient.PostAsJsonAsync("/api/admin/activity/List", new StaffActivityListReqModel { Page = 1, PageSize = 10 });
        var editorAct = await editorActRes.Content.ReadFromJsonAsync<Result<PagedResult<StaffActivityResModel>>>(JsonOptions);
        editorAct!.Data!.Items.Should().ContainSingle(x => x.ActorAdminId == EditorId);

        using var adminClient = CreateClientWithToken(_adminToken);
        var adminActRes = await adminClient.PostAsJsonAsync("/api/admin/activity/List", new StaffActivityListReqModel { Page = 1, PageSize = 10 });
        var adminAct = await adminActRes.Content.ReadFromJsonAsync<Result<PagedResult<StaffActivityResModel>>>(JsonOptions);
        adminAct!.Data!.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task OfficeEndpoints_EnforceRbac_AndPersistNotificationsTrendingNewsletterContactAndAds()
    {
        using var editorClient = CreateClientWithToken(_editorToken);

        // Editor CAN read/mark notifications (StaffPolicy)
        var unreadBefore = await editorClient.PostAsJsonAsync("/api/admin/notification/UnreadCount", new { });
        var unreadBeforeRes = await unreadBefore.Content.ReadFromJsonAsync<Result<int>>(JsonOptions);
        unreadBeforeRes!.Data.Should().Be(1);

        var markRead = await editorClient.PostAsJsonAsync("/api/admin/notification/MarkRead", new NotificationIdReqModel { NotificationId = NotifId });
        markRead.StatusCode.Should().Be(HttpStatusCode.OK);

        var unreadAfter = await editorClient.PostAsJsonAsync("/api/admin/notification/UnreadCount", new { });
        var unreadAfterRes = await unreadAfter.Content.ReadFromJsonAsync<Result<int>>(JsonOptions);
        unreadAfterRes!.Data.Should().Be(0);

        // Editor CANNOT access AdminOnly office endpoints
        await AssertForbiddenAsync(await editorClient.PostAsJsonAsync("/api/admin/trending/Detail", new { }));
        await AssertForbiddenAsync(await editorClient.PostAsJsonAsync("/api/admin/newsletter/List", new NewsletterListReqModel()));
        await AssertForbiddenAsync(await editorClient.PostAsJsonAsync("/api/admin/contact/List", new ContactListReqModel()));
        await AssertForbiddenAsync(await editorClient.PostAsJsonAsync("/api/admin/ad/List", new AdListReqModel()));

        using var adminClient = CreateClientWithToken(_adminToken);

        // Trending automatic -> manual Set -> Clear
        var autoTrend = await (await adminClient.PostAsJsonAsync("/api/admin/trending/Detail", new { }))
            .Content.ReadFromJsonAsync<Result<TrendingDetailResModel>>(JsonOptions);
        autoTrend!.Data!.IsAutomatic.Should().BeTrue();
        autoTrend.Data.ArticleId.Should().Be(Article1Id);

        var setTrend = await (await adminClient.PostAsJsonAsync(
                "/api/admin/trending/Set",
                new SetTrendingReqModel { ArticleId = Article2Id, EndsAt = DateTimeOffset.UtcNow.AddDays(2) }))
            .Content.ReadFromJsonAsync<Result<TrendingDetailResModel>>(JsonOptions);
        setTrend!.IsSuccess.Should().BeTrue();
        setTrend.Data!.IsAutomatic.Should().BeFalse();
        setTrend.Data.ArticleId.Should().Be(Article2Id);

        var clearTrend = await (await adminClient.PostAsJsonAsync("/api/admin/trending/Clear", new { }))
            .Content.ReadFromJsonAsync<Result<TrendingDetailResModel>>(JsonOptions);
        clearTrend!.Data!.IsAutomatic.Should().BeTrue();
        clearTrend.Data.ArticleId.Should().Be(Article1Id);

        // Newsletter List
        var nlList = await (await adminClient.PostAsJsonAsync("/api/admin/newsletter/List", new NewsletterListReqModel { Page = 1, PageSize = 10 }))
            .Content.ReadFromJsonAsync<Result<PagedResult<NewsletterSubscriberResModel>>>(JsonOptions);
        nlList!.Data!.Items.Should().ContainSingle(x => x.Email == "reader@example.test");

        // Contact Detail -> MarkRead -> Delete (soft-delete)
        var contactDetail = await (await adminClient.PostAsJsonAsync("/api/admin/contact/Detail", new ContactIdReqModel { ContactMessageId = ContactId }))
            .Content.ReadFromJsonAsync<Result<ContactMessageResModel>>(JsonOptions);
        contactDetail!.Data!.SenderName.Should().Be("Lina");

        await adminClient.PostAsJsonAsync("/api/admin/contact/MarkRead", new ContactIdReqModel { ContactMessageId = ContactId });
        await adminClient.PostAsJsonAsync("/api/admin/contact/Delete", new ContactIdReqModel { ContactMessageId = ContactId });

        var contactListAfterDelete = await (await adminClient.PostAsJsonAsync("/api/admin/contact/List", new ContactListReqModel { Page = 1, PageSize = 10 }))
            .Content.ReadFromJsonAsync<Result<PagedResult<ContactMessageResModel>>>(JsonOptions);
        contactListAfterDelete!.Data!.Items.Should().BeEmpty();

        // Ads Create (multipart: reject javascript: URL, accept valid https URL)
        using var badForm = new MultipartFormDataContent
        {
            { new StringContent("Bad"), "Title" },
            { new StringContent("javascript:alert(1)"), "TargetUrl" },
            { new StringContent("Sidebar"), "Placement" }
        };
        var badAd = await (await adminClient.PostAsync("/api/admin/ad/Create", badForm))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        badAd!.IsSuccess.Should().BeFalse();
        badAd.RespCode.Should().Be(JsonResource.Validation);

        using var goodForm = new MultipartFormDataContent
        {
            { new StringContent("Autumn Print"), "Title" },
            { new StringContent("https://room252.example/print"), "TargetUrl" },
            { new StringContent("Sidebar"), "Placement" }
        };
        var goodAd = await (await adminClient.PostAsync("/api/admin/ad/Create", goodForm))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        goodAd!.IsSuccess.Should().BeTrue();
        goodAd.Data!.Placement.Should().Be("Sidebar");
    }

    private HttpClient CreateClientWithToken(string token)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task AssertForbiddenAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var envelope = await response.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        envelope.Should().NotBeNull();
        envelope!.RespCode.Should().Be(JsonResource.Forbidden);
    }

    public void Dispose() => _factory.Dispose();
}
