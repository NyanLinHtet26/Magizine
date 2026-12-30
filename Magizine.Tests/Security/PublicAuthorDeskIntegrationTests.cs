extern alias PublicApi;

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
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.Reader;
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
using PublicProgram = PublicApi::Program;

namespace Magizine.Tests.Security;

internal sealed class PublicDeskInMemoryDapperService(MagizineDbContext db) : DapperService
{
    public override async Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
    {
        if (query == "fn_get_request_article_by_id" && typeof(T) == typeof(RequestArticleResModel))
        {
            var reqId = parameters?.GetType().GetProperty("p_request_id")?.GetValue(parameters)?.ToString();
            var authorId = parameters?.GetType().GetProperty("p_author_id")?.GetValue(parameters)?.ToString();

            var item = await db.TblRequestArticles
                .AsNoTracking()
                .Where(r => r.RequestArticleId == reqId && (authorId == null || r.AuthorId == authorId))
                .Select(r => new RequestArticleResModel
                {
                    RequestArticleId = r.RequestArticleId,
                    Title = r.Title,
                    Slug = r.Slug,
                    Body = r.Body,
                    ArticleCategoryId = r.ArticleCategoryId,
                    CategoryName = "Essays",
                    AuthorId = r.AuthorId,
                    AuthorName = "Author",
                    Status = r.Status,
                    CreatedAt = r.CreatedAt
                })
                .FirstOrDefaultAsync();
            return (T?)(object?)item;
        }

        return default;
    }

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());

    public override async Task<(T1?, List<T2>)> GetMultipleListAsync<T1, T2>(
        string query,
        object? parameters = null)
        where T1 : default
    {
        if (query == "fn_get_request_article_list" && typeof(T2) == typeof(RequestArticleSummaryResModel))
        {
            var authorId = parameters?.GetType().GetProperty("p_author_id")?.GetValue(parameters)?.ToString();
            var rows = await db.TblRequestArticles
                .AsNoTracking()
                .Where(r => authorId == null || r.AuthorId == authorId)
                .Select(r => new RequestArticleSummaryResModel
                {
                    RequestArticleId = r.RequestArticleId,
                    Title = r.Title,
                    Slug = r.Slug,
                    ArticleCategoryId = r.ArticleCategoryId,
                    CategoryName = "Essays",
                    AuthorId = r.AuthorId,
                    AuthorName = "Author",
                    Status = r.Status,
                    CreatedAt = r.CreatedAt
                })
                .ToListAsync();

            return ((T1?)(object)(long)rows.Count, rows.Cast<T2>().ToList());
        }

        return (default, []);
    }

    public override async Task<PagedResult<T>> GetPagedListAsync<T>(
        string query,
        object? parameters,
        string splitOn,
        PageRequest pageReq)
    {
        if (query == "fn_get_request_article_list" && typeof(T) == typeof(RequestArticleResModel))
        {
            var authorId = parameters?.GetType().GetProperty("p_author_id")?.GetValue(parameters)?.ToString();
            var rows = await db.TblRequestArticles
                .AsNoTracking()
                .Where(r => authorId == null || r.AuthorId == authorId)
                .Select(r => new RequestArticleResModel
                {
                    RequestArticleId = r.RequestArticleId,
                    Title = r.Title,
                    Slug = r.Slug,
                    Body = r.Body,
                    ArticleCategoryId = r.ArticleCategoryId,
                    CategoryName = "Essays",
                    AuthorId = r.AuthorId,
                    AuthorName = "Author",
                    Status = r.Status,
                    CreatedAt = r.CreatedAt
                })
                .ToListAsync();

            return PagedResult<T>.Create(rows.Cast<T>().ToList(), rows.Count, pageReq);
        }

        return PagedResult<T>.Empty(pageReq.Page, pageReq.PageSize);
    }
}

public sealed class PublicAuthorDeskIntegrationTests : IDisposable
{
    private const string TestJwtKey = "public_desk_test_signing_key_must_be_at_least_32_bytes_long!";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private const string ReaderOnlyId = "01JREADER00000000000000001";
    private const string AuthorReaderId = "01JREADER00000000000000002";
    private const string AuthorAId = "01JAUTHORA0000000000000001";
    private const string AuthorBId = "01JAUTHORB0000000000000002";

    private readonly WebApplicationFactory<PublicProgram> _factory;
    private readonly string _readerOnlyToken;
    private readonly string _authorReaderToken;
    private readonly string _authorBDraftId = "01JDRAFTB00000000000000001";

    public PublicAuthorDeskIntegrationTests()
    {
        var dbName = $"PublicAuthorDeskDb_{Guid.NewGuid():N}";

        _factory = new WebApplicationFactory<PublicProgram>().WithWebHostBuilder(builder =>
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
                    ["Jwt:AccessTokenExpiryMinutes"] = "30",
                    ["RateLimiting:AuthStrictPermitLimit"] = "3"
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

                services.AddScoped<DapperService, PublicDeskInMemoryDapperService>();
            });
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();

        var readerOnlyIssued = jwt.Generate(ReaderOnlyId, "reader.only", MagizineClaims.ReaderRole);
        var authorReaderIssued = jwt.Generate(AuthorReaderId, "writer.one", MagizineClaims.ReaderRole);
        _readerOnlyToken = readerOnlyIssued.Token;
        _authorReaderToken = authorReaderIssued.Token;

        db.TblReaders.AddRange(
            new TblReader
            {
                ReaderId = ReaderOnlyId,
                FirstName = "Reader",
                LastName = "Only",
                Username = "reader.only",
                Email = "reader.only@example.test",
                PasswordHash = hasher.Hash("Password123!"),
                IsActive = true,
                ActiveSessionId = readerOnlyIssued.SessionId,
                RefreshTokenHash = "refresh-hash-reader-only",
                RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(7)
            },
            new TblReader
            {
                ReaderId = AuthorReaderId,
                FirstName = "Writer",
                LastName = "One",
                Username = "writer.one",
                Email = "writer.one@example.test",
                PasswordHash = hasher.Hash("Password123!"),
                IsActive = true,
                ActiveSessionId = authorReaderIssued.SessionId,
                RefreshTokenHash = "refresh-hash-author-reader",
                RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(7)
            });

        db.TblArticleCategories.Add(new TblArticleCategory
        {
            ArticleCategoryId = "01JCAT00000000000000000001",
            Name = "Essays",
            Slug = "essays",
            SortOrder = 1
        });

        db.TblAuthors.AddRange(
            new TblAuthor
            {
                AuthorId = AuthorAId,
                ReaderId = AuthorReaderId,
                FirstName = "Writer",
                LastName = "One",
                Email = "writer.one@example.test",
                PasswordHash = "unused",
                Slug = "writer-one",
                IsApproved = true,
                IsActive = true
            },
            new TblAuthor
            {
                AuthorId = AuthorBId,
                FirstName = "Other",
                LastName = "Writer",
                Email = "other@example.test",
                PasswordHash = "unused",
                Slug = "other-writer",
                IsApproved = true,
                IsActive = true
            });

        db.TblRequestArticles.AddRange(
            new TblRequestArticle
            {
                RequestArticleId = "01JDRAFTA00000000000000001",
                Title = "Author A Draft",
                Slug = "author-a-draft",
                Body = "<p>Draft A</p>",
                ArticleCategoryId = "01JCAT00000000000000000001",
                AuthorId = AuthorAId,
                Status = EnumRequestArticleStatus.Draft.ToDbString(),
                CreatedAt = DateTimeOffset.UtcNow
            },
            new TblRequestArticle
            {
                RequestArticleId = _authorBDraftId,
                Title = "Author B Private Draft",
                Slug = "author-b-private-draft",
                Body = "<p>Secret B</p>",
                ArticleCategoryId = "01JCAT00000000000000000001",
                AuthorId = AuthorBId,
                Status = EnumRequestArticleStatus.Draft.ToDbString(),
                CreatedAt = DateTimeOffset.UtcNow
            });

        db.SaveChanges();
    }

    [Fact]
    public async Task ReaderWithoutDesk_CanUseBookmarks_Gets403OnAuthorDesk()
    {
        using var client = CreateClientWithToken(_readerOnlyToken);

        var bookmarks = await client.GetAsync("/api/public/bookmark/list");
        bookmarks.StatusCode.Should().Be(HttpStatusCode.OK);

        var authorList = await client.PostAsJsonAsync(
            "/api/public/author/article/List",
            new RequestArticleListReqModel { Page = 1, PageSize = 10 });
        authorList.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var envelope = await authorList.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        envelope.Should().NotBeNull();
        envelope!.RespCode.Should().Be(JsonResource.Forbidden);
    }

    [Fact]
    public async Task ReaderWithOpenDesk_CanUseBookmarksAndAuthorDesk_WithCrossAuthorIsolation()
    {
        using var client = CreateClientWithToken(_authorReaderToken);

        // Unified account keeps ReaderId as sub for bookmarks AND resolves AuthorId for AuthorDesk.
        var bookmarks = await client.GetAsync("/api/public/bookmark/list");
        bookmarks.StatusCode.Should().Be(HttpStatusCode.OK);

        var authorList = await client.PostAsJsonAsync(
            "/api/public/author/article/List",
            new RequestArticleListReqModel { Page = 1, PageSize = 10 });
        authorList.StatusCode.Should().Be(HttpStatusCode.OK);
        var listResult = await authorList.Content.ReadFromJsonAsync<Result<PagedResult<RequestArticleResModel>>>(JsonOptions);
        listResult!.IsSuccess.Should().BeTrue();
        listResult.Data!.Items.Should().ContainSingle(item => item.Title == "Author A Draft");

        // Cross-author isolation: Author A cannot read Author B's draft.
        var foreignDetail = await client.PostAsJsonAsync(
            "/api/public/author/article/Detail",
            new RequestArticleDetailReqModel { RequestArticleId = _authorBDraftId });
        foreignDetail.StatusCode.Should().Be(HttpStatusCode.OK);
        var foreignResult = await foreignDetail.Content.ReadFromJsonAsync<Result<RequestArticleResModel>>(JsonOptions);
        foreignResult!.IsSuccess.Should().BeFalse();
        foreignResult.RespCode.Should().Be(JsonResource.NotExist);
    }

    [Fact]
    public async Task Logout_ImmediatelyRevokesAccessToken_Returning401()
    {
        using var client = CreateClientWithToken(_readerOnlyToken);

        var beforeLogout = await client.GetAsync("/api/public/auth/Me");
        beforeLogout.StatusCode.Should().Be(HttpStatusCode.OK);

        var logout = await client.PostAsync("/api/public/auth/Logout", content: null);
        logout.StatusCode.Should().Be(HttpStatusCode.OK);

        var afterLogout = await client.GetAsync("/api/public/auth/Me");
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var envelope = await afterLogout.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        envelope.Should().NotBeNull();
        envelope!.RespCode.Should().Be(JsonResource.Unauthorized);
    }

    [Fact]
    public async Task RateLimiter_Returns429WithRetryAfterAndME429Envelope()
    {
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var payload = new ReaderLoginReqModel { UsernameOrEmail = "nobody@example.test", Password = "wrong-password" };

        // Limit configured to 3 per minute for test determinism.
        for (var i = 0; i < 3; i++)
        {
            var okAttempt = await anonClient.PostAsJsonAsync("/api/public/auth/Login", payload);
            okAttempt.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var throttled = await anonClient.PostAsJsonAsync("/api/public/auth/Login", payload);
        throttled.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        throttled.Headers.TryGetValues("Retry-After", out var retryAfter).Should().BeTrue();
        retryAfter.Should().NotBeEmpty();

        var envelope = await throttled.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        envelope.Should().NotBeNull();
        envelope!.RespCode.Should().Be(JsonResource.TooManyRequests);
        envelope.RespType.Should().Be(EnumRespType.Error);
    }

    [Fact]
    public async Task GetMe_ReturnsDerivedPublicRoleAsStringEnum_ForReaderAndAuthor()
    {
        using var readerClient = CreateClientWithToken(_readerOnlyToken);
        var readerResponse = await readerClient.GetAsync("/api/public/auth/Me");
        readerResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var readerRaw = await readerResponse.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(readerRaw))
        {
            var data = doc.RootElement.GetProperty("Data");
            data.GetProperty("Role").GetString().Should().Be("Reader");
            data.GetProperty("AuthorDeskOpen").GetBoolean().Should().BeFalse();
        }
        var readerProfile = JsonSerializer.Deserialize<Result<ReaderProfileResModel>>(readerRaw, JsonOptions);
        readerProfile!.Data!.Role.Should().Be(EnumPublicRole.Reader);

        using var authorClient = CreateClientWithToken(_authorReaderToken);
        var authorResponse = await authorClient.GetAsync("/api/public/auth/Me");
        authorResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var authorRaw = await authorResponse.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(authorRaw))
        {
            var data = doc.RootElement.GetProperty("Data");
            data.GetProperty("Role").GetString().Should().Be("Author");
            data.GetProperty("AuthorDeskOpen").GetBoolean().Should().BeTrue();
        }
        var authorProfile = JsonSerializer.Deserialize<Result<ReaderProfileResModel>>(authorRaw, JsonOptions);
        authorProfile!.Data!.Role.Should().Be(EnumPublicRole.Author);
    }

    [Fact]
    public async Task AuthorDeskStatusChange_ImmediatelyUpdatesRoleAndEnforces403WithoutRelogin()
    {
        // 1. Instant revocation: pause Author A in DB -> same JWT immediately loses Author role & gets 403 ME#403,
        //    while retaining Reader bookmark access.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var authorA = await db.TblAuthors.SingleAsync(a => a.AuthorId == AuthorAId);
            authorA.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var revokedAuthorClient = CreateClientWithToken(_authorReaderToken);
        var revokedMe = await revokedAuthorClient.GetFromJsonAsync<Result<ReaderProfileResModel>>("/api/public/auth/Me", JsonOptions);
        revokedMe!.IsSuccess.Should().BeTrue();
        revokedMe.Data!.Role.Should().Be(EnumPublicRole.Reader);
        revokedMe.Data.AuthorDeskOpen.Should().BeFalse();

        var revokedDesk = await revokedAuthorClient.PostAsJsonAsync(
            "/api/public/author/article/List",
            new RequestArticleListReqModel { Page = 1, PageSize = 10 });
        revokedDesk.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var forbiddenEnvelope = await revokedDesk.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        forbiddenEnvelope!.RespCode.Should().Be(JsonResource.Forbidden);

        var stillReaderBookmarks = await revokedAuthorClient.GetAsync("/api/public/bookmark/list");
        stillReaderBookmarks.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Instant grant: link an approved, active Author profile to ReaderOnly -> same JWT immediately gains
        //    Role == Author and AuthorDesk access without re-login.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            db.TblAuthors.Add(new TblAuthor
            {
                AuthorId = "01JAUTHORC0000000000000003",
                ReaderId = ReaderOnlyId,
                FirstName = "Reader",
                LastName = "Only",
                Email = "reader.only@example.test",
                PasswordHash = "unused",
                Slug = "reader-only-granted",
                IsApproved = true,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        using var grantedReaderClient = CreateClientWithToken(_readerOnlyToken);
        var grantedMe = await grantedReaderClient.GetFromJsonAsync<Result<ReaderProfileResModel>>("/api/public/auth/Me", JsonOptions);
        grantedMe!.IsSuccess.Should().BeTrue();
        grantedMe.Data!.Role.Should().Be(EnumPublicRole.Author);
        grantedMe.Data.AuthorDeskOpen.Should().BeTrue();

        var grantedDesk = await grantedReaderClient.PostAsJsonAsync(
            "/api/public/author/article/List",
            new RequestArticleListReqModel { Page = 1, PageSize = 10 });
        grantedDesk.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private HttpClient CreateClientWithToken(string token)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public void Dispose() => _factory.Dispose();
}
