extern alias PublicApi;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Services;
using MagizineAdmin.Api.Features.Activity;
using MagizineAdmin.Api.Features.Trending;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using PublicProgram = PublicApi::Program;

namespace Magizine.Tests.Features.Trending;

internal sealed class TrendingNoOpDapperService : DapperService
{
    public override Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
        => Task.FromResult<T?>(default);

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());
}

public sealed class TrendingIntegrationTests : IDisposable
{
    private const string TestJwtKey = "trending_test_signing_key_must_be_at_least_32_bytes_long!";
    private const string AdminId = "01JTRNADMIN000000000000001";
    private const string CategoryId = "01JTRNCAT00000000000000001";
    private const string AuthorId = "01JTRNAUT00000000000000001";
    private const string Reader1Id = "01JTRNRDR00000000000000001";
    private const string Reader2Id = "01JTRNRDR00000000000000002";
    private const string ArticleOldHighId = "01JTRNART00000000000000001";
    private const string ArticleWinnerId = "01JTRNART00000000000000002";
    private const string ArticleNewestCoverId = "01JTRNART00000000000000003";
    private const string ArticleNoCoverId = "01JTRNART00000000000000004";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly string _dbName = $"TrendingDb_{Guid.NewGuid():N}";
    private readonly WebApplicationFactory<PublicProgram> _publicFactory;

    public TrendingIntegrationTests()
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
                    ["Jwt:AccessTokenExpiryMinutes"] = "15",
                    ["Trending:CacheMinutes"] = "0",
                    ["RateLimiting:ArticleViewPermitLimit"] = "100"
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
                services.AddScoped<DapperService, TrendingNoOpDapperService>();
            });
        });

        SeedBaseData();
    }

    private (IServiceScope Scope, MagizineDbContext Db) OpenDbScope()
    {
        var scope = _publicFactory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        return (scope, db);
    }

    private void SeedBaseData()
    {
        var (scope, db) = OpenDbScope();
        using var _ = scope;
        var now = DateTimeOffset.UtcNow;

        db.TblAdmins.Add(new TblAdmin
        {
            AdminId = AdminId,
            Username = "chief",
            Email = "chief@example.test",
            PasswordHash = "hash",
            Role = EnumAdminRole.Admin.ToDbString(),
            IsActive = true,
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
            PasswordHash = "hash",
            Slug = "hana-mori",
            IsApproved = true,
            IsActive = true,
            CreatedAt = now
        });

        db.TblReaders.AddRange(
            new TblReader
            {
                ReaderId = Reader1Id,
                FirstName = "Reader",
                LastName = "One",
                Username = "reader1",
                Email = "r1@example.test",
                PasswordHash = "hash",
                IsActive = true,
                CreatedAt = now
            },
            new TblReader
            {
                ReaderId = Reader2Id,
                FirstName = "Reader",
                LastName = "Two",
                Username = "reader2",
                Email = "r2@example.test",
                PasswordHash = "hash",
                IsActive = true,
                CreatedAt = now
            });

        db.TblArticles.AddRange(
            new TblArticle
            {
                ArticleId = ArticleOldHighId,
                Title = "Old Popular Essay",
                Slug = "old-popular-essay",
                Body = "<p>Old essay</p>",
                PhotoUrl = "/uploads/articles/old.webp",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now.AddDays(-20),
                ReadMinutes = 3,
                CreatedAt = now.AddDays(-20)
            },
            new TblArticle
            {
                ArticleId = ArticleWinnerId,
                Title = "Current 7-Day Winner",
                Slug = "current-7-day-winner",
                Body = "<p>Winner essay</p>",
                PhotoUrl = "/uploads/articles/winner.webp",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now.AddDays(-3),
                ReadMinutes = 4,
                CreatedAt = now.AddDays(-3)
            },
            new TblArticle
            {
                ArticleId = ArticleNewestCoverId,
                Title = "Newest Cover Story",
                Slug = "newest-cover-story",
                Body = "<p>Newest cover</p>",
                PhotoUrl = "/uploads/articles/newest.webp",
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now.AddHours(-1),
                ReadMinutes = 2,
                CreatedAt = now.AddHours(-1)
            },
            new TblArticle
            {
                ArticleId = ArticleNoCoverId,
                Title = "Text Only High Traffic",
                Slug = "text-only-high-traffic",
                Body = "<p>No cover</p>",
                PhotoUrl = null,
                ArticleCategoryId = CategoryId,
                AuthorId = AuthorId,
                Status = EnumArticleStatus.Published.ToDbString(),
                PublishedAt = now,
                ReadMinutes = 2,
                CreatedAt = now
            });

        db.SaveChanges();
    }

    [Fact]
    public void ArticleSlugHelper_ReservesTrendingAndListRoutes()
    {
        ArticleSlugHelper.IsReserved("trending").Should().BeTrue();
        ArticleSlugHelper.IsReserved("TRENDING").Should().BeTrue();
        ArticleSlugHelper.IsReserved("list").Should().BeTrue();
        ArticleSlugHelper.EnsureNotReserved("trending").Should().Be("trending-story");
        ArticleSlugHelper.EnsureNotReserved("morning-coffee").Should().Be("morning-coffee");
    }

    [Fact]
    public async Task Trending_HandlesNoActivity_7DayScoring_ViewRecording_Override_Expiry_AndUnpublishFallback()
    {
        using var publicClient = _publicFactory.CreateClient();

        // 1. Zero activity -> newest published story WITH cover wins (text-only story excluded).
        var zeroActivityRes = await publicClient.GetAsync("/api/public/article/trending");
        zeroActivityRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var zeroActivity = await zeroActivityRes.Content.ReadFromJsonAsync<Result<ArticleCardResModel?>>(JsonOptions);
        zeroActivity!.IsSuccess.Should().BeTrue();
        zeroActivity.Data!.ArticleId.Should().Be(ArticleNewestCoverId);

        // 2. Seed old activity (>7 days) on ArticleOldHigh + huge views on no-cover article + 7-day saves on ArticleWinner.
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var now = DateTimeOffset.UtcNow;
            var oldDate = DateOnly.FromDateTime(now.AddDays(-14).UtcDateTime);
            var today = DateOnly.FromDateTime(now.UtcDateTime);

            db.TblArticleViewDailies.AddRange(
                new TblArticleViewDaily { ArticleId = ArticleOldHighId, ViewDate = oldDate, ViewCount = 500 },
                new TblArticleViewDaily { ArticleId = ArticleNoCoverId, ViewDate = today, ViewCount = 999 });

            // 2 saves in last 7 days = 10 points for ArticleWinner
            db.TblReaderBookmarks.AddRange(
                new TblReaderBookmark
                {
                    ReaderBookmarkId = Ulid.NewUlid().ToString(),
                    ReaderId = Reader1Id,
                    ArticleId = ArticleWinnerId,
                    CreatedAt = now.AddDays(-1)
                },
                new TblReaderBookmark
                {
                    ReaderBookmarkId = Ulid.NewUlid().ToString(),
                    ReaderId = Reader2Id,
                    ArticleId = ArticleWinnerId,
                    CreatedAt = now.AddHours(-3)
                });
            await db.SaveChangesAsync();
        }

        // Record 3 live views via POST /api/public/article/{slug}/view
        for (var i = 0; i < 3; i++)
        {
            var viewRes = await publicClient.PostAsync("/api/public/article/current-7-day-winner/view", null);
            viewRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var viewBody = await viewRes.Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
            viewBody!.IsSuccess.Should().BeTrue();
        }

        // Verify daily view + total ViewCount updated
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var winner = await db.TblArticles.FirstAsync(a => a.ArticleId == ArticleWinnerId);
            winner.ViewCount.Should().Be(3);

            var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
            var daily = await db.TblArticleViewDailies.FirstAsync(v => v.ArticleId == ArticleWinnerId && v.ViewDate == today);
            daily.ViewCount.Should().Be(3);
        }

        // Automatic trending now selects ArticleWinner (score = 3 + 2*5 = 13)
        var autoPublic = await (await publicClient.GetAsync("/api/public/article/trending"))
            .Content.ReadFromJsonAsync<Result<ArticleCardResModel?>>(JsonOptions);
        autoPublic!.Data!.ArticleId.Should().Be(ArticleWinnerId);

        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var adminTrending = CreateAdminTrendingService(db);
            var detail = await adminTrending.GetDetailAsync();
            detail.IsSuccess.Should().BeTrue();
            detail.Data!.IsAutomatic.Should().BeTrue();
            detail.Data.ArticleId.Should().Be(ArticleWinnerId);
            detail.Data.Scores.First().Score.Should().Be(13);
            detail.Data.Scores.First().ViewCount.Should().Be(3);
            detail.Data.Scores.First().SaveCount.Should().Be(2);

            // 3. Admin manual override wins on both Admin & Public (and rejects coverless article).
            var coverlessFail = await adminTrending.SetAsync(AdminId, "chief", "Admin", new SetTrendingReqModel
            {
                ArticleId = ArticleNoCoverId
            });
            coverlessFail.IsError.Should().BeTrue();
            coverlessFail.RespCode.Should().Be(JsonResource.Validation);

            var setRes = await adminTrending.SetAsync(AdminId, "chief", "Admin", new SetTrendingReqModel
            {
                ArticleId = ArticleOldHighId,
                EndsAt = DateTimeOffset.UtcNow.AddDays(3)
            });
            setRes.IsSuccess.Should().BeTrue();
            setRes.Data!.IsAutomatic.Should().BeFalse();
            setRes.Data.ArticleId.Should().Be(ArticleOldHighId);
        }

        var overridePublic = await (await publicClient.GetAsync("/api/public/article/trending"))
            .Content.ReadFromJsonAsync<Result<ArticleCardResModel?>>(JsonOptions);
        overridePublic!.Data!.ArticleId.Should().Be(ArticleOldHighId);

        // 4. Unpublished override target falls back automatically to ArticleWinner.
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var target = await db.TblArticles.FirstAsync(a => a.ArticleId == ArticleOldHighId);
            target.Status = EnumArticleStatus.Archived.ToDbString();
            await db.SaveChangesAsync();
        }

        var unpubFallback = await (await publicClient.GetAsync("/api/public/article/trending"))
            .Content.ReadFromJsonAsync<Result<ArticleCardResModel?>>(JsonOptions);
        unpubFallback!.Data!.ArticleId.Should().Be(ArticleWinnerId);

        // 5. Re-publish override target and expire EndsAt -> falls back automatically.
        {
            var (scope, db) = OpenDbScope();
            using var _ = scope;
            var target = await db.TblArticles.FirstAsync(a => a.ArticleId == ArticleOldHighId);
            target.Status = EnumArticleStatus.Published.ToDbString();
            var ov = await db.TblTrendingOverrides.FirstAsync(o => o.RemovedAt == null);
            ov.EndsAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }

        var expiredFallback = await (await publicClient.GetAsync("/api/public/article/trending"))
            .Content.ReadFromJsonAsync<Result<ArticleCardResModel?>>(JsonOptions);
        expiredFallback!.Data!.ArticleId.Should().Be(ArticleWinnerId);
    }

    private static TrendingService CreateAdminTrendingService(MagizineDbContext db)
    {
        var activityLogger = new StaffActivityLogger(db, TimeProvider.System, NullLogger<StaffActivityLogger>.Instance);
        return new TrendingService(db, TimeProvider.System, activityLogger, NullLogger<TrendingService>.Instance);
    }

    public void Dispose()
    {
        _publicFactory.Dispose();
    }
}
