using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Magizine.DataBase;
using Magizine.Shared.Models;
using Magizine.Shared.Models.ArticleCategory;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Magizine.Tests.Features.ArticleCategory;

public class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new[]
        {
            new Claim(MagizineClaims.Subject, "01JADMIN000000000000000001"),
            new Claim(MagizineClaims.Role, MagizineClaims.AdminRole)
        };
        var identity = new ClaimsIdentity(claims, "Test", MagizineClaims.Subject, MagizineClaims.Role);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "TestScheme");

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

internal sealed class InMemoryCategoryDapperService(MagizineDbContext db) : DapperService
{
    public override async Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
    {
        if (query == "fn_get_article_category_by_id" && typeof(T) == typeof(ArticleCategoryResModel))
        {
            var id = parameters?.GetType().GetProperty("p_category_id")?.GetValue(parameters)?.ToString();
            var item = await db.TblArticleCategories
                .AsNoTracking()
                .Where(c => c.ArticleCategoryId == id)
                .Select(c => new ArticleCategoryResModel
                {
                    ArticleCategoryId = c.ArticleCategoryId,
                    Name = c.Name,
                    Slug = c.Slug,
                    Description = c.Description,
                    SortOrder = c.SortOrder,
                    CreatedAt = c.CreatedAt,
                    UpdatedAt = c.UpdatedAt
                })
                .FirstOrDefaultAsync();
            return (T?)(object?)item;
        }

        return default;
    }

    public override async Task<PagedResult<T>> GetPagedListAsync<T>(
        string query,
        object? parameters,
        string splitOn,
        PageRequest pageReq)
    {
        if (query == "fn_get_article_category_list" && typeof(T) == typeof(ArticleCategoryResModel))
        {
            var total = await db.TblArticleCategories.CountAsync();
            var items = await db.TblArticleCategories
                .AsNoTracking()
                .OrderBy(c => c.SortOrder)
                .Skip(pageReq.Offset)
                .Take(pageReq.PageSize)
                .Select(c => new ArticleCategoryResModel
                {
                    ArticleCategoryId = c.ArticleCategoryId,
                    Name = c.Name,
                    Slug = c.Slug,
                    Description = c.Description,
                    SortOrder = c.SortOrder,
                    CreatedAt = c.CreatedAt,
                    UpdatedAt = c.UpdatedAt
                })
                .ToListAsync();

            return PagedResult<T>.Create(items.Cast<T>().ToList(), total, pageReq);
        }

        return PagedResult<T>.Empty(pageReq.Page, pageReq.PageSize);
    }
}

public class ArticleCategoryIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly System.Text.Json.JsonSerializerOptions _jsonOptions = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    public ArticleCategoryIntegrationTests(WebApplicationFactory<Program> factory)
    {
        var dbName = $"IntegrationDb_{Guid.NewGuid():N}";
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                var descriptors = services
                    .Where(d =>
                        d.ServiceType == typeof(DbContextOptions<MagizineDbContext>) ||
                        d.ServiceType == typeof(DbContextOptions) ||
                        d.ServiceType == typeof(DapperService))
                    .ToList();
                foreach (var d in descriptors)
                {
                    services.Remove(d);
                }

                var connectionDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(System.Data.Common.DbConnection));
                if (connectionDescriptor != null) services.Remove(connectionDescriptor);

                var provider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();

                services.AddDbContext<MagizineDbContext>(options =>
                {
                    options.UseInMemoryDatabase(dbName);
                    options.UseInternalServiceProvider(provider);
                });

                services.AddScoped<DapperService, InMemoryCategoryDapperService>();

                services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = "TestScheme";
                        options.DefaultChallengeScheme = "TestScheme";
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("TestScheme", _ => { });
            });
        });

        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        _client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("TestScheme");
    }

    [Fact]
    public async Task Create_ShouldReturnSuccess()
    {
        var req = new CreateArticleCategoryReqModel
        {
            Name = "Integration Test",
            Description = "Integration Test Desc",
            SortOrder = 1
        };

        var response = await _client.PostAsJsonAsync("/api/admin/article-category/Create", req);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<Result<ArticleCategoryResModel>>(_jsonOptions);
        Assert.NotNull(result);
        Assert.True(result.IsSuccess, $"Failed with: {result.RespCode} - {result.RespDesp}");
        Assert.Equal("Integration Test", result.Data!.Name);
        Assert.Equal("integration-test", result.Data.Slug);
    }

    [Fact]
    public async Task List_ShouldReturnPagedResults()
    {
        var req = new CreateArticleCategoryReqModel { Name = "List Test", SortOrder = 2 };
        await _client.PostAsJsonAsync("/api/admin/article-category/Create", req);

        var pageReq = new PageRequest { Page = 1, PageSize = 10 };
        var response = await _client.PostAsJsonAsync("/api/admin/article-category/List", pageReq);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<Result<PagedResult<ArticleCategoryResModel>>>(_jsonOptions);
        Assert.NotNull(result);
        Assert.True(result.IsSuccess, $"Failed with: {result.RespCode} - {result.RespDesp}");
        Assert.NotEmpty(result.Data!.Items);
    }

    [Fact]
    public async Task Detail_ShouldReturnCorrectData()
    {
        var req = new CreateArticleCategoryReqModel { Name = "Detail Test", SortOrder = 3 };
        var createResponse = await _client.PostAsJsonAsync("/api/admin/article-category/Create", req);
        var createResult = await createResponse.Content.ReadFromJsonAsync<Result<ArticleCategoryResModel>>(_jsonOptions);
        Assert.True(createResult!.IsSuccess, $"Create failed: {createResult.RespCode} - {createResult.RespDesp}");

        var detailReq = new ArticleCategoryDetailReqModel { ArticleCategoryId = createResult.Data!.ArticleCategoryId };
        var response = await _client.PostAsJsonAsync("/api/admin/article-category/Detail", detailReq);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<Result<ArticleCategoryResModel>>(_jsonOptions);
        Assert.NotNull(result);
        Assert.True(result.IsSuccess, $"Failed with: {result.RespCode} - {result.RespDesp}");
        Assert.Equal(createResult.Data.ArticleCategoryId, result.Data!.ArticleCategoryId);
    }
}
