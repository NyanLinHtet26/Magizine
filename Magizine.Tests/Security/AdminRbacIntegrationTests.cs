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
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.ArticleCategory;
using Magizine.Shared.Models.Author;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Magizine.Tests.Security;

internal sealed class AdminRbacDapperService(MagizineDbContext db) : DapperService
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
                    ArticleCategoryId = r.ArticleCategoryId,
                    CategoryName = "Culture",
                    AuthorId = r.AuthorId,
                    AuthorName = "Writer",
                    Status = r.Status,
                    PublishedArticleId = r.PublishedArticleId,
                    AdminNotes = r.AdminNotes,
                    CreatedAt = r.CreatedAt,
                    UpdatedAt = r.UpdatedAt,
                    ReviewVersion = r.ReviewVersion
                })
                .FirstOrDefaultAsync();
            return (T?)(object?)item;
        }

        return default;
    }

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());

    public override Task<PagedResult<T>> GetPagedListAsync<T>(
        string query,
        object? parameters,
        string splitOn,
        PageRequest pageReq)
        => Task.FromResult(PagedResult<T>.Empty(pageReq.Page, pageReq.PageSize));
}

public sealed class AdminRbacIntegrationTests : IDisposable
{
    private const string TestJwtKey = "admin_rbac_test_signing_key_must_be_at_least_32_bytes_long!";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _adminToken;
    private readonly string _editorToken;

    public AdminRbacIntegrationTests()
    {
        var dbName = $"AdminRbacDb_{Guid.NewGuid():N}";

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

                services.AddScoped<DapperService, AdminRbacDapperService>();
            });
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();

        var adminIssued = jwt.Generate("01JADMIN000000000000000001", "chief.admin", MagizineClaims.AdminRole);
        var editorIssued = jwt.Generate("01JEDIT0000000000000000001", "desk.editor", MagizineClaims.EditorRole);
        _adminToken = adminIssued.Token;
        _editorToken = editorIssued.Token;

        db.TblAdmins.AddRange(
            new TblAdmin
            {
                AdminId = "01JADMIN000000000000000001",
                Username = "chief.admin",
                Email = "chief@example.test",
                PasswordHash = "hash",
                Role = MagizineClaims.AdminRole,
                IsActive = true,
                ActiveSessionId = adminIssued.SessionId,
                RefreshTokenHash = "active-refresh-hash-admin",
                RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(7)
            },
            new TblAdmin
            {
                AdminId = "01JEDIT0000000000000000001",
                Username = "desk.editor",
                Email = "editor@example.test",
                PasswordHash = "hash",
                Role = MagizineClaims.EditorRole,
                IsActive = true,
                ActiveSessionId = editorIssued.SessionId,
                RefreshTokenHash = "active-refresh-hash-editor",
                RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(7)
            });

        db.TblArticleCategories.Add(new TblArticleCategory
        {
            ArticleCategoryId = "01JCAT00000000000000000001",
            Name = "Culture",
            Slug = "culture",
            SortOrder = 1
        });
        db.TblAuthors.Add(new TblAuthor
        {
            AuthorId = "01JAUT00000000000000000001",
            FirstName = "Test",
            LastName = "Author",
            Email = "author@example.test",
            PasswordHash = "hash",
            Slug = "test-author",
            IsApproved = true,
            IsActive = true
        });
        db.TblRequestArticles.AddRange(
            new TblRequestArticle
            {
                RequestArticleId = "01JREQ00000000000000000001",
                Title = "Editor Review Story",
                Slug = "editor-review-story",
                Body = "<p>Clean copy</p><script>alert('xss')</script>",
                ArticleCategoryId = "01JCAT00000000000000000001",
                AuthorId = "01JAUT00000000000000000001",
                Status = EnumRequestArticleStatus.Submitted.ToDbString(),
                SubmittedAt = DateTimeOffset.UtcNow,
                ReviewVersion = "rv-editor-01"
            },
            new TblRequestArticle
            {
                RequestArticleId = "01JREQ00000000000000000002",
                Title = "Admin Review Story",
                Slug = "admin-review-story",
                Body = "<p>Curated copy</p>",
                ArticleCategoryId = "01JCAT00000000000000000001",
                AuthorId = "01JAUT00000000000000000001",
                Status = EnumRequestArticleStatus.Submitted.ToDbString(),
                SubmittedAt = DateTimeOffset.UtcNow,
                ReviewVersion = "rv-admin-02"
            });

        db.SaveChanges();
    }

    [Fact]
    public async Task EditorRole_AllowedOnStaffEndpoints_ForbiddenWithME403OnAdminOnlyEndpoints()
    {
        using var editorClient = CreateClientWithToken(_editorToken);

        // Allowed Staff routes
        var listCategories = await editorClient.PostAsJsonAsync(
            "/api/admin/article-category/List",
            new PageRequest { Page = 1, PageSize = 10 });
        listCategories.StatusCode.Should().Be(HttpStatusCode.OK);

        var listArticles = await editorClient.PostAsJsonAsync(
            "/api/admin/article/List",
            new ArticleListReqModel { Page = 1, PageSize = 10 });
        listArticles.StatusCode.Should().Be(HttpStatusCode.OK);

        // Forbidden AdminOnly routes
        var createCategory = await editorClient.PostAsJsonAsync(
            "/api/admin/article-category/Create",
            new CreateArticleCategoryReqModel { Name = "Blocked", SortOrder = 9 });
        await AssertForbiddenEnvelopeAsync(createCategory);

        var listAuthors = await editorClient.PostAsJsonAsync(
            "/api/admin/author/List",
            new AuthorListReqModel { Page = 1, PageSize = 10 });
        await AssertForbiddenEnvelopeAsync(listAuthors);

        var changeArticleStatus = await editorClient.PostAsJsonAsync(
            "/api/admin/article/ChangeStatus",
            new ChangeArticleStatusReqModel { ArticleId = "01JART00000000000000000001", Status = "Published" });
        await AssertForbiddenEnvelopeAsync(changeArticleStatus);
    }

    [Fact]
    public async Task AdminRole_AllowedOnAdminOnlyEndpoints()
    {
        using var adminClient = CreateClientWithToken(_adminToken);

        var createCategory = await adminClient.PostAsJsonAsync(
            "/api/admin/article-category/Create",
            new CreateArticleCategoryReqModel { Name = "Cinema", SortOrder = 2 });
        createCategory.StatusCode.Should().Be(HttpStatusCode.OK);
        var created = await createCategory.Content.ReadFromJsonAsync<Result<ArticleCategoryResModel>>(JsonOptions);
        created!.IsSuccess.Should().BeTrue();

        var listAuthors = await adminClient.PostAsJsonAsync(
            "/api/admin/author/List",
            new AuthorListReqModel { Page = 1, PageSize = 10 });
        listAuthors.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReviewRequestArticle_EditorCannotSetCurationFlags_AdminCan_AndHtmlIsSanitized()
    {
        using var editorClient = CreateClientWithToken(_editorToken);
        var editorReview = await editorClient.PostAsJsonAsync(
            "/api/admin/requestarticle/Review",
            new ReviewRequestArticleReqModel
            {
                RequestArticleId = "01JREQ00000000000000000001",
                Status = "Approved",
                IsFeatured = true,
                IsSpotlight = true,
                ReviewVersion = "rv-editor-01"
            });
        editorReview.StatusCode.Should().Be(HttpStatusCode.OK);
        var editorResult = await editorReview.Content.ReadFromJsonAsync<Result<RequestArticleResModel>>(JsonOptions);
        editorResult!.IsSuccess.Should().BeTrue(editorResult.RespDesp);

        using var adminClient = CreateClientWithToken(_adminToken);
        var adminReview = await adminClient.PostAsJsonAsync(
            "/api/admin/requestarticle/Review",
            new ReviewRequestArticleReqModel
            {
                RequestArticleId = "01JREQ00000000000000000002",
                Status = "Approved",
                IsFeatured = true,
                IsSpotlight = true,
                ReviewVersion = "rv-admin-02"
            });
        adminReview.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminResult = await adminReview.Content.ReadFromJsonAsync<Result<RequestArticleResModel>>(JsonOptions);
        adminResult!.IsSuccess.Should().BeTrue(adminResult.RespDesp);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();

        var editorPublished = await db.TblArticles.SingleAsync(a => a.ArticleId == editorResult.Data!.PublishedArticleId);
        editorPublished.IsFeatured.Should().BeFalse();
        editorPublished.IsSpotlight.Should().BeFalse();
        editorPublished.Body.Should().NotContainEquivalentOf("<script");
        editorPublished.Body.Should().Contain("<p>Clean copy</p>");

        var adminPublished = await db.TblArticles.SingleAsync(a => a.ArticleId == adminResult.Data!.PublishedArticleId);
        adminPublished.IsFeatured.Should().BeTrue();
        adminPublished.IsSpotlight.Should().BeTrue();
    }

    private HttpClient CreateClientWithToken(string token)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task AssertForbiddenEnvelopeAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var envelope = await response.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        envelope.Should().NotBeNull();
        envelope!.RespCode.Should().Be(JsonResource.Forbidden);
        envelope.RespType.Should().Be(EnumRespType.Error);
    }

    public void Dispose() => _factory.Dispose();
}
