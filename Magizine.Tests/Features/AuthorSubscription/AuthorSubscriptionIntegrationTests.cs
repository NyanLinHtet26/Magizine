extern alias PublicApi;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Exceptions;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Models.Reader;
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

namespace Magizine.Tests.Features.AuthorSubscription;

internal sealed class AuthorSubscriptionNoOpDapperService : DapperService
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

public sealed class AuthorSubscriptionIntegrationTests : IDisposable
{
    private const string TestJwtKey = "author_sub_test_signing_key_must_be_at_least_32_bytes_long!";
    private const string ReaderId = "01JSUBREADER00000000000001";
    private const string ActiveAuthorId = "01JSUBAUTHOR00000000000001";
    private const string UnapprovedAuthorId = "01JSUBAUTHOR00000000000002";
    private const string InactiveAuthorId = "01JSUBAUTHOR00000000000003";
    private const string DeletedAuthorId = "01JSUBAUTHOR00000000000004";
    private const string MissingAuthorId = "01JSUBAUTHOR00000000000099";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly WebApplicationFactory<PublicProgram> _factory;
    private readonly string _readerToken;

    public AuthorSubscriptionIntegrationTests()
    {
        var dbName = $"AuthorSubDb_{Guid.NewGuid():N}";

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
                    ["Jwt:AccessTokenExpiryMinutes"] = "30"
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

                services.AddScoped<DapperService, AuthorSubscriptionNoOpDapperService>();
            });
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();

        var issued = jwt.Generate(ReaderId, "sub.reader", MagizineClaims.ReaderRole);
        _readerToken = issued.Token;

        db.TblReaders.Add(new TblReader
        {
            ReaderId = ReaderId,
            FirstName = "Sub",
            LastName = "Reader",
            Username = "sub.reader",
            Email = "sub.reader@example.test",
            PasswordHash = hasher.Hash("Password123!"),
            IsActive = true,
            ActiveSessionId = issued.SessionId,
            RefreshTokenHash = "refresh-hash-sub-reader",
            RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(7)
        });

        db.TblAuthors.AddRange(
            new TblAuthor
            {
                AuthorId = ActiveAuthorId,
                FirstName = "Hana",
                LastName = "Mori",
                Email = "hana@example.test",
                PasswordHash = "unused",
                Slug = "hana-mori",
                IsApproved = true,
                IsActive = true,
                IsDeleted = false
            },
            new TblAuthor
            {
                AuthorId = UnapprovedAuthorId,
                FirstName = "Pending",
                LastName = "Writer",
                Email = "pending@example.test",
                PasswordHash = "unused",
                Slug = "pending-writer",
                IsApproved = false,
                IsActive = true,
                IsDeleted = false
            },
            new TblAuthor
            {
                AuthorId = InactiveAuthorId,
                FirstName = "Paused",
                LastName = "Writer",
                Email = "paused@example.test",
                PasswordHash = "unused",
                Slug = "paused-writer",
                IsApproved = true,
                IsActive = false,
                IsDeleted = false
            },
            new TblAuthor
            {
                AuthorId = DeletedAuthorId,
                FirstName = "Deleted",
                LastName = "Writer",
                Email = "deleted@example.test",
                PasswordHash = "unused",
                Slug = "deleted-writer",
                IsApproved = true,
                IsActive = true,
                IsDeleted = true
            });

        db.SaveChanges();
    }

    [Fact]
    public async Task AnonymousCaller_Gets401OnSubscriptions_And200OnPublicArticleAndCategoryReads()
    {
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Explicit [AllowAnonymous] public read endpoints must succeed without a bearer token.
        var articlesRes = await anonClient.GetAsync("/api/public/article/list");
        articlesRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var categoriesRes = await anonClient.GetAsync("/api/public/article-category/list");
        categoriesRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Subscription endpoints require ReaderPolicy (401 ME#401 when anonymous).
        var listRes = await anonClient.PostAsJsonAsync(
            "/api/public/author-subscription/list",
            new AuthorSubscriptionListReqModel { Page = 1, PageSize = 10 });
        listRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var listErr = await listRes.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        listErr!.RespCode.Should().Be(JsonResource.Unauthorized);

        var subRes = await anonClient.PostAsJsonAsync(
            "/api/public/author-subscription/subscribe",
            new AuthorSubscriptionReqModel { AuthorId = ActiveAuthorId });
        subRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var unsubRes = await anonClient.PostAsJsonAsync(
            "/api/public/author-subscription/unsubscribe",
            new AuthorSubscriptionReqModel { AuthorId = ActiveAuthorId });
        unsubRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AuthenticatedReader_CanSubscribeListAndUnsubscribe_Idempotently()
    {
        using var client = CreateClientWithToken(_readerToken);

        // 1. Subscribe
        var sub1 = await client.PostAsJsonAsync(
            "/api/public/author-subscription/subscribe",
            new AuthorSubscriptionReqModel { AuthorId = ActiveAuthorId });
        sub1.StatusCode.Should().Be(HttpStatusCode.OK);
        var sub1Result = await sub1.Content.ReadFromJsonAsync<Result<AuthorSubscriptionResModel>>(JsonOptions);
        sub1Result!.IsSuccess.Should().BeTrue();
        sub1Result.Data!.IsSubscribed.Should().BeTrue();
        sub1Result.Data.SubscriberCount.Should().Be(1);

        // 2. Duplicate subscribe is idempotent
        var sub2 = await client.PostAsJsonAsync(
            "/api/public/author-subscription/subscribe",
            new AuthorSubscriptionReqModel { AuthorId = ActiveAuthorId });
        sub2.StatusCode.Should().Be(HttpStatusCode.OK);
        var sub2Result = await sub2.Content.ReadFromJsonAsync<Result<AuthorSubscriptionResModel>>(JsonOptions);
        sub2Result!.IsSuccess.Should().BeTrue();
        sub2Result.Data!.SubscriberCount.Should().Be(1);

        // 3. List returns expected PascalCase fields (AuthorId, FirstName, LastName)
        var list = await client.PostAsJsonAsync(
            "/api/public/author-subscription/list",
            new AuthorSubscriptionListReqModel { Page = 1, PageSize = 10 });
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var listResult = await list.Content.ReadFromJsonAsync<Result<PagedResult<FollowedAuthorResModel>>>(JsonOptions);
        listResult!.IsSuccess.Should().BeTrue();
        listResult.Data!.TotalCount.Should().Be(1);
        listResult.Data.Items.Should().ContainSingle(item =>
            item.AuthorId == ActiveAuthorId
            && item.FirstName == "Hana"
            && item.LastName == "Mori");

        // 4. Unsubscribe removes the author and is idempotent on repeat
        var unsub1 = await client.PostAsJsonAsync(
            "/api/public/author-subscription/unsubscribe",
            new AuthorSubscriptionReqModel { AuthorId = ActiveAuthorId });
        unsub1.StatusCode.Should().Be(HttpStatusCode.OK);
        var unsub1Result = await unsub1.Content.ReadFromJsonAsync<Result<AuthorSubscriptionResModel>>(JsonOptions);
        unsub1Result!.IsSuccess.Should().BeTrue();
        unsub1Result.Data!.IsSubscribed.Should().BeFalse();
        unsub1Result.Data.SubscriberCount.Should().Be(0);

        var unsub2 = await client.PostAsJsonAsync(
            "/api/public/author-subscription/unsubscribe",
            new AuthorSubscriptionReqModel { AuthorId = ActiveAuthorId });
        unsub2.StatusCode.Should().Be(HttpStatusCode.OK);

        var listAfter = await client.PostAsJsonAsync(
            "/api/public/author-subscription/list",
            new AuthorSubscriptionListReqModel { Page = 1, PageSize = 10 });
        var listAfterResult = await listAfter.Content.ReadFromJsonAsync<Result<PagedResult<FollowedAuthorResModel>>>(JsonOptions);
        listAfterResult!.Data!.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData(UnapprovedAuthorId)]
    [InlineData(InactiveAuthorId)]
    [InlineData(DeletedAuthorId)]
    [InlineData(MissingAuthorId)]
    public async Task Subscribe_ToUnavailableAuthor_ReturnsValidationError(string authorId)
    {
        using var client = CreateClientWithToken(_readerToken);

        var response = await client.PostAsJsonAsync(
            "/api/public/author-subscription/subscribe",
            new AuthorSubscriptionReqModel { AuthorId = authorId });
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<Result<AuthorSubscriptionResModel>>(JsonOptions);
        result!.IsSuccess.Should().BeFalse();
        result.RespCode.Should().Be(JsonResource.Validation);
        result.RespDesp.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task List_ExcludesSoftDeletedAuthorAutomatically()
    {
        using var client = CreateClientWithToken(_readerToken);

        var sub = await client.PostAsJsonAsync(
            "/api/public/author-subscription/subscribe",
            new AuthorSubscriptionReqModel { AuthorId = ActiveAuthorId });
        sub.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var author = await db.TblAuthors.SingleAsync(a => a.AuthorId == ActiveAuthorId);
            author.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var list = await client.PostAsJsonAsync(
            "/api/public/author-subscription/list",
            new AuthorSubscriptionListReqModel { Page = 1, PageSize = 10 });
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var listResult = await list.Content.ReadFromJsonAsync<Result<PagedResult<FollowedAuthorResModel>>>(JsonOptions);
        listResult!.IsSuccess.Should().BeTrue();
        listResult.Data!.Items.Should().BeEmpty();
    }

    private HttpClient CreateClientWithToken(string token)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public void Dispose() => _factory.Dispose();
}
