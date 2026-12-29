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
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Author;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PublicProgram = PublicApi::Program;

namespace Magizine.Tests.Features.Author;

internal sealed class Wave1InMemoryDapperService(MagizineDbContext db) : DapperService
{
    public override Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
        => Task.FromResult<T?>(default);

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());

    public override async Task<(TReturn1?, List<TReturn2>)> GetMultipleListAsync<TReturn1, TReturn2>(
        string query,
        object? parameters = null) where TReturn1 : default
    {
        if (query == "fn_get_article_list" && typeof(TReturn1) == typeof(long) && typeof(TReturn2) == typeof(ArticleCardResModel))
        {
            var hasCover = (bool?)parameters?.GetType().GetProperty("p_has_cover")?.GetValue(parameters);
            var excludeId = parameters?.GetType().GetProperty("p_exclude_article_id")?.GetValue(parameters)?.ToString();
            var page = (int)(parameters?.GetType().GetProperty("p_page")?.GetValue(parameters) ?? 1);
            var pageSize = (int)(parameters?.GetType().GetProperty("p_page_size")?.GetValue(parameters) ?? 10);

            var q = db.TblArticles
                .AsNoTracking()
                .Where(a => a.Status == EnumArticleStatus.Published.ToDbString());

            if (hasCover.HasValue)
            {
                q = hasCover.Value
                    ? q.Where(a => a.PhotoUrl != null && a.PhotoUrl != "")
                    : q.Where(a => a.PhotoUrl == null || a.PhotoUrl == "");
            }

            if (!string.IsNullOrWhiteSpace(excludeId))
            {
                q = q.Where(a => a.ArticleId != excludeId);
            }

            var total = await q.LongCountAsync();
            var rows = await q
                .OrderByDescending(a => a.PublishedAt ?? a.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(a => new ArticleCardResModel
                {
                    ArticleId = a.ArticleId,
                    Title = a.Title,
                    SubTitle = a.SubTitle,
                    Slug = a.Slug,
                    PhotoUrl = a.PhotoUrl,
                    ArticleCategoryId = a.ArticleCategoryId,
                    CategoryName = "Culture",
                    AuthorId = a.AuthorId,
                    AuthorName = "Hana Mori",
                    AuthorSlug = "hana-mori",
                    Status = a.Status,
                    PublishedAt = a.PublishedAt,
                    ReadMinutes = a.ReadMinutes,
                    CreatedAt = a.CreatedAt
                })
                .ToListAsync();

            return ((TReturn1?)(object?)total, rows.Cast<TReturn2>().ToList());
        }

        return (default, new List<TReturn2>());
    }
}

internal sealed class StubFileStorageService : IFileStorageService
{
    public List<string> DeletedPaths { get; } = [];

    public Task<Result<string>> SavePhotoAsync(IFormFile file, string folder, CancellationToken ct = default)
        => Task.FromResult(Result<string>.Success($"/uploads/{folder}/01JPORTRAIT000000000000001.webp"));

    public Task DeletePhotoAsync(string? relativeUrl, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(relativeUrl))
        {
            DeletedPaths.Add(relativeUrl);
        }
        return Task.CompletedTask;
    }

    public Task DeletePhotosAsync(IEnumerable<string?> relativeUrls, CancellationToken ct = default)
    {
        foreach (var path in relativeUrls)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                DeletedPaths.Add(path);
            }
        }
        return Task.CompletedTask;
    }
}

public sealed class PublicAuthorProfileIntegrationTests : IDisposable
{
    private const string TestJwtKey = "wave1_author_test_signing_key_must_be_at_least_32_bytes_long!";
    private const string ReaderOnlyId = "01JW1READER000000000000001";
    private const string AuthorReaderId = "01JW1READER000000000000002";
    private const string AuthorId = "01JW1AUTHOR000000000000001";
    private const string CategoryId = "01JW1CAT000000000000000001";
    private const string CoverArticleId = "01JW1ART000000000000000001";
    private const string TextArticleId = "01JW1ART000000000000000002";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly WebApplicationFactory<PublicProgram> _factory;
    private readonly StubFileStorageService _fileStorage = new();
    private readonly string _readerOnlyToken;
    private readonly string _authorReaderToken;

    public PublicAuthorProfileIntegrationTests()
    {
        var dbName = $"Wave1Db_{Guid.NewGuid():N}";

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
                    ["Jwt:AccessTokenExpiryMinutes"] = "15"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                var toRemove = services
                    .Where(d =>
                        d.ServiceType == typeof(DbContextOptions<MagizineDbContext>) ||
                        d.ServiceType == typeof(DbContextOptions) ||
                        d.ServiceType == typeof(DapperService) ||
                        d.ServiceType == typeof(IFileStorageService))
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

                services.AddScoped<DapperService, Wave1InMemoryDapperService>();
                services.AddSingleton<IFileStorageService>(_fileStorage);
            });
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();

        var readerOnlyIssued = jwt.Generate(ReaderOnlyId, "reader.only", MagizineClaims.ReaderRole);
        var authorReaderIssued = jwt.Generate(AuthorReaderId, "hana.mori", MagizineClaims.ReaderRole);
        _readerOnlyToken = readerOnlyIssued.Token;
        _authorReaderToken = authorReaderIssued.Token;

        var now = DateTimeOffset.UtcNow;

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
                RefreshTokenHash = "hash-reader-only",
                RefreshTokenExpiresAt = now.AddDays(7),
                CreatedAt = now
            },
            new TblReader
            {
                ReaderId = AuthorReaderId,
                FirstName = "Hana",
                LastName = "Mori",
                Username = "hana.mori",
                Email = "hana@example.test",
                PasswordHash = hasher.Hash("Password123!"),
                IsActive = true,
                ActiveSessionId = authorReaderIssued.SessionId,
                RefreshTokenHash = "hash-author-reader",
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
            ReaderId = AuthorReaderId,
            FirstName = "Hana",
            LastName = "Mori",
            Email = "hana.private@example.test",
            PasswordHash = "unused",
            Title = "Architecture writer",
            Bio = "Writes about quiet rooms.",
            Slug = "hana-mori",
            IsApproved = true,
            IsActive = true,
            CreatedAt = now
        });

        db.TblArticles.AddRange(
            new TblArticle
            {
                ArticleId = CoverArticleId,
                Title = "With Cover",
                Slug = "with-cover",
                Body = "<p>Long body HTML that must not appear in list cards.</p>",
                PhotoUrl = "/uploads/articles/cover.webp",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now,
                ReadMinutes = 4,
                CreatedAt = now
            },
            new TblArticle
            {
                ArticleId = TextArticleId,
                Title = "Quick Read Only",
                Slug = "quick-read-only",
                Body = "<p>Short text story.</p>",
                PhotoUrl = null,
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now.AddHours(-1),
                ReadMinutes = 1,
                CreatedAt = now.AddHours(-1)
            });

        db.TblReaderAuthorSubscriptions.Add(new TblReaderAuthorSubscription
        {
            ReaderAuthorSubscriptionId = "01JW1SUB000000000000000001",
            ReaderId = ReaderOnlyId,
            AuthorId = AuthorId,
            CreatedAt = now
        });

        db.SaveChanges();
    }

    [Fact]
    public async Task PublicAuthorBySlug_OmitsEmail_ReturnsRealProfileAndIsFollowing()
    {
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var anonRes = await anonClient.GetAsync("/api/public/author/hana-mori");
        anonRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await anonRes.Content.ReadAsStringAsync();
        raw.Should().NotContain("hana.private@example.test");
        raw.Should().NotContain("\"Email\"");

        var anonBody = JsonSerializer.Deserialize<Result<PublicAuthorResModel>>(raw, JsonOptions);
        anonBody!.IsSuccess.Should().BeTrue();
        anonBody.Data!.Title.Should().Be("Architecture writer");
        anonBody.Data.StoryCount.Should().Be(2);
        anonBody.Data.IsFollowing.Should().BeFalse();

        using var readerClient = CreateClientWithToken(_readerOnlyToken);
        var readerBody = await readerClient.GetFromJsonAsync<Result<PublicAuthorResModel>>("/api/public/author/hana-mori", JsonOptions);
        readerBody!.IsSuccess.Should().BeTrue();
        readerBody.Data!.IsFollowing.Should().BeTrue();
    }

    [Fact]
    public async Task AuthorProfileUpdate_RequiresAuthorDesk_SupportsPortraitUploadAndRemoval()
    {
        // Reader without open desk gets 403 ME#403
        using var readerClient = CreateClientWithToken(_readerOnlyToken);
        var denied = await readerClient.PostAsJsonAsync("/api/public/author/profile/Detail", new { });
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var deniedErr = await denied.Content.ReadFromJsonAsync<ErrorEnvelope>(JsonOptions);
        deniedErr!.RespCode.Should().Be(JsonResource.Forbidden);

        // Author with open desk can upload portrait & update bio, then remove portrait
        using var authorClient = CreateClientWithToken(_authorReaderToken);
        using var uploadForm = new MultipartFormDataContent();
        uploadForm.Add(new StringContent("Senior Essayist"), "Title");
        uploadForm.Add(new StringContent("Updated bio text."), "Bio");
        var imgBytes = new ByteArrayContent([0x52, 0x49, 0x46, 0x46]);
        imgBytes.Headers.ContentType = new MediaTypeHeaderValue("image/webp");
        uploadForm.Add(imgBytes, "Photo", "portrait.webp");

        var updateRes = await authorClient.PostAsync("/api/public/author/profile/Update", uploadForm);
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateRes.Content.ReadFromJsonAsync<Result<AuthorProfileDetailResModel>>(JsonOptions);
        updated!.IsSuccess.Should().BeTrue();
        updated.Data!.Title.Should().Be("Senior Essayist");
        updated.Data.PhotoUrl.Should().Be("/uploads/authors/01JPORTRAIT000000000000001.webp");

        using var removeForm = new MultipartFormDataContent();
        removeForm.Add(new StringContent("true"), "RemovePhoto");
        var removeRes = await authorClient.PostAsync("/api/public/author/profile/Update", removeForm);
        removeRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var removed = await removeRes.Content.ReadFromJsonAsync<Result<AuthorProfileDetailResModel>>(JsonOptions);
        removed!.IsSuccess.Should().BeTrue();
        removed.Data!.PhotoUrl.Should().BeNull();
        _fileStorage.DeletedPaths.Should().Contain("/uploads/authors/01JPORTRAIT000000000000001.webp");
    }

    [Fact]
    public async Task PublicArticleList_SupportsHasCoverAndExclude_OmitsBody_AndKeepsTotalCountPastLastPage()
    {
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // HasCover=true returns cover story only, with ReadMinutes & AuthorSlug, and NO Body field.
        var coverRes = await anonClient.GetAsync("/api/public/article/list?HasCover=true&Page=1&PageSize=10");
        coverRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var coverRaw = await coverRes.Content.ReadAsStringAsync();
        coverRaw.Should().NotContain("\"Body\"");
        var coverPaged = JsonSerializer.Deserialize<Result<PagedResult<ArticleCardResModel>>>(coverRaw, JsonOptions);
        coverPaged!.Data!.TotalCount.Should().Be(1);
        coverPaged.Data.Items.Should().ContainSingle(x => x.ArticleId == CoverArticleId && x.ReadMinutes == 4 && x.AuthorSlug == "hana-mori");

        // HasCover=false returns text-only story.
        var textPaged = await anonClient.GetFromJsonAsync<Result<PagedResult<ArticleCardResModel>>>(
            "/api/public/article/list?HasCover=false&Page=1&PageSize=10",
            JsonOptions);
        textPaged!.Data!.Items.Should().ContainSingle(x => x.ArticleId == TextArticleId && x.ReadMinutes == 1);

        // ExcludeArticleId leaves out cover story.
        var excludedPaged = await anonClient.GetFromJsonAsync<Result<PagedResult<ArticleCardResModel>>>(
            $"/api/public/article/list?ExcludeArticleId={CoverArticleId}&Page=1&PageSize=10",
            JsonOptions);
        excludedPaged!.Data!.Items.Should().ContainSingle(x => x.ArticleId == TextArticleId);

        // Empty page past end still preserves real TotalCount = 2.
        var pastEnd = await anonClient.GetFromJsonAsync<Result<PagedResult<ArticleCardResModel>>>(
            "/api/public/article/list?Page=5&PageSize=10",
            JsonOptions);
        pastEnd!.Data!.Items.Should().BeEmpty();
        pastEnd.Data.TotalCount.Should().Be(2);
    }

    private HttpClient CreateClientWithToken(string token)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public void Dispose() => _factory.Dispose();
}
