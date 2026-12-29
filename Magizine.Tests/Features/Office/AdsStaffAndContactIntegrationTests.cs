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
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Models.Office;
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

namespace Magizine.Tests.Features.Office;

internal sealed class Wave4NoOpDapperService : DapperService
{
    public override Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
        => Task.FromResult<T?>(default);

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());
}

internal sealed class Wave4StubFileStorage : IFileStorageService
{
    public List<string> DeletedPaths { get; } = [];

    public Task<Result<string>> SavePhotoAsync(IFormFile file, string folder, CancellationToken ct = default)
        => Task.FromResult(Result<string>.Success($"/uploads/{folder}/01JW4ADIMG000000000000001.webp"));

    public Task DeletePhotoAsync(string? photoUrl, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(photoUrl))
        {
            DeletedPaths.Add(photoUrl);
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

public sealed class AdsStaffAndContactIntegrationTests : IDisposable
{
    private const string TestJwtKey = "wave4_office_test_signing_key_must_be_at_least_32_bytes_long!";
    private const string SoleAdminId = "01JW4ADMIN0000000000000001";
    private const string EditorId = "01JW4EDIT00000000000000001";
    private const string CategoryId = "01JW4CAT000000000000000001";
    private const string OtherCategoryId = "01JW4CAT000000000000000002";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly string _dbName = $"Wave4OfficeDb_{Guid.NewGuid():N}";
    private readonly Wave4StubFileStorage _fileStorage = new();
    private readonly WebApplicationFactory<Program> _adminFactory;
    private readonly WebApplicationFactory<PublicProgram> _publicFactory;
    private readonly string _adminToken;

    public AdsStaffAndContactIntegrationTests()
    {
        var sharedProvider = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .BuildServiceProvider();

        _adminFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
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
                    ["Jwt:AccessTokenExpiryMinutes"] = "15"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                RemoveTestDeps(services);
                services.AddDbContext<MagizineDbContext>(options =>
                    options.UseInMemoryDatabase(_dbName).UseInternalServiceProvider(sharedProvider));
                services.AddScoped<DapperService, Wave4NoOpDapperService>();
                services.AddSingleton<IFileStorageService>(_fileStorage);
            });
        });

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
                    ["RateLimiting:ArticleViewPermitLimit"] = "100",
                    ["RateLimiting:PitchSubmitPermitLimit"] = "100"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                RemoveTestDeps(services);
                var pubProvider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();
                services.AddDbContext<MagizineDbContext>(options =>
                    options.UseInMemoryDatabase($"{_dbName}_Public").UseInternalServiceProvider(pubProvider));
                services.AddScoped<DapperService, Wave4NoOpDapperService>();
                services.AddSingleton<IFileStorageService>(_fileStorage);
            });
        });

        using var scope = _adminFactory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenGenerator>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();

        var adminIssued = jwt.Generate(SoleAdminId, "chief", MagizineClaims.AdminRole);
        _adminToken = adminIssued.Token;

        var now = DateTimeOffset.UtcNow;
        db.TblAdmins.AddRange(
            new TblAdmin
            {
                AdminId = SoleAdminId,
                Username = "chief",
                Email = "chief@example.test",
                PasswordHash = hasher.Hash("Password123!"),
                Role = EnumAdminRole.Admin.ToDbString(),
                IsActive = true,
                ActiveSessionId = adminIssued.SessionId,
                RefreshTokenHash = "active-refresh-admin",
                CreatedAt = now
            },
            new TblAdmin
            {
                AdminId = EditorId,
                Username = "editor.maya",
                Email = "maya@example.test",
                PasswordHash = hasher.Hash("Password123!"),
                Role = EnumAdminRole.Editor.ToDbString(),
                IsActive = true,
                ActiveSessionId = Ulid.NewUlid().ToString(),
                RefreshTokenHash = "active-refresh-editor",
                CreatedAt = now
            });

        db.TblArticleCategories.AddRange(
            new TblArticleCategory { ArticleCategoryId = CategoryId, Name = "Fashion", Slug = "fashion", SortOrder = 1, CreatedAt = now },
            new TblArticleCategory { ArticleCategoryId = OtherCategoryId, Name = "Beauty", Slug = "beauty", SortOrder = 2, CreatedAt = now });

        db.SaveChanges();
    }

    private static void RemoveTestDeps(IServiceCollection services)
    {
        var toRemove = services
            .Where(d =>
                d.ServiceType == typeof(DbContextOptions<MagizineDbContext>) ||
                d.ServiceType == typeof(DbContextOptions) ||
                d.ServiceType == typeof(DapperService) ||
                d.ServiceType == typeof(IFileStorageService))
            .ToList();
        foreach (var d in toRemove) services.Remove(d);
    }

    [Fact]
    public async Task AdminAds_MultipartCrud_EnforcesHttpsAndCleansUpOnDelete()
    {
        using var adminClient = CreateAdminClient();

        // Reject http:// (must be https://)
        using var httpForm = new MultipartFormDataContent
        {
            { new StringContent("Insecure Ad"), "Title" },
            { new StringContent("http://insecure.example"), "TargetUrl" },
            { new StringContent("Sidebar"), "Placement" }
        };
        var badRes = await (await adminClient.PostAsync("/api/admin/ad/Create", httpForm))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        badRes!.IsError.Should().BeTrue();
        badRes.RespCode.Should().Be(JsonResource.Validation);

        // Multipart Create with image upload
        using var createForm = new MultipartFormDataContent
        {
            { new StringContent("Winter Print Issue"), "Title" },
            { new StringContent("https://room252.example/winter"), "TargetUrl" },
            { new StringContent("InArticleBottom"), "Placement" },
            { new StringContent(CategoryId), "ArticleCategoryId" }
        };
        var fakeBytes = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47]);
        fakeBytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        createForm.Add(fakeBytes, "Image", "banner.png");

        var created = await (await adminClient.PostAsync("/api/admin/ad/Create", createForm))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        created!.IsSuccess.Should().BeTrue();
        created.Data!.ImageUrl.Should().StartWith("/uploads/ads/");
        var adId = created.Data.AdId;

        // Detail
        var detail = await (await adminClient.PostAsJsonAsync("/api/admin/ad/Detail", new AdIdReqModel { AdId = adId }))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        detail!.IsSuccess.Should().BeTrue();
        detail.Data!.Title.Should().Be("Winter Print Issue");

        // Update + ChangeStatus
        using var updateForm = new MultipartFormDataContent
        {
            { new StringContent(adId), "AdId" },
            { new StringContent("Winter Print Issue Updated"), "Title" },
            { new StringContent("https://room252.example/winter-v2"), "TargetUrl" },
            { new StringContent("Sidebar"), "Placement" }
        };
        var updated = await (await adminClient.PostAsync("/api/admin/ad/Update", updateForm))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        updated!.IsSuccess.Should().BeTrue();
        updated.Data!.Title.Should().Be("Winter Print Issue Updated");
        updated.Data.Placement.Should().Be("Sidebar");

        var paused = await (await adminClient.PostAsJsonAsync(
                "/api/admin/ad/ChangeStatus",
                new ChangeAdStatusReqModel { AdId = adId, IsActive = false }))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        paused!.Data!.IsActive.Should().BeFalse();

        // Delete soft-deletes & cleans up uploaded file
        var deleted = await (await adminClient.PostAsJsonAsync("/api/admin/ad/Delete", new AdIdReqModel { AdId = adId }))
            .Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        deleted!.IsSuccess.Should().BeTrue();
        _fileStorage.DeletedPaths.Should().Contain(created.Data.ImageUrl);

        var detailAfterDelete = await (await adminClient.PostAsJsonAsync("/api/admin/ad/Detail", new AdIdReqModel { AdId = adId }))
            .Content.ReadFromJsonAsync<Result<AdResModel>>(JsonOptions);
        detailAfterDelete!.IsError.Should().BeTrue();
        detailAfterDelete.RespCode.Should().Be(JsonResource.NotExist);
    }

    [Fact]
    public async Task PublicAds_FiltersScheduleAndCategory_OmitsTotals_AndTracksImpressionsAndClicks()
    {
        var now = DateTimeOffset.UtcNow;
        var activeGlobalId = Ulid.NewUlid().ToString();
        var activeCatId = Ulid.NewUlid().ToString();
        var expiredId = Ulid.NewUlid().ToString();
        var pausedId = Ulid.NewUlid().ToString();

        using (var scope = _publicFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            db.TblAds.AddRange(
                new TblAd
                {
                    AdId = activeGlobalId,
                    Title = "Global Ad",
                    ImageUrl = "/uploads/ads/global.webp",
                    TargetUrl = "https://room252.example/global",
                    Placement = EnumAdPlacement.InArticleBottom.ToDbString(),
                    ArticleCategoryId = null,
                    StartDate = now.AddDays(-1),
                    EndDate = now.AddDays(5),
                    IsActive = true,
                    CreatedAt = now
                },
                new TblAd
                {
                    AdId = activeCatId,
                    Title = "Fashion Ad",
                    ImageUrl = "/uploads/ads/fashion.webp",
                    TargetUrl = "https://room252.example/fashion",
                    Placement = EnumAdPlacement.InArticleBottom.ToDbString(),
                    ArticleCategoryId = CategoryId,
                    IsActive = true,
                    CreatedAt = now
                },
                new TblAd
                {
                    AdId = expiredId,
                    Title = "Expired Ad",
                    ImageUrl = "/uploads/ads/expired.webp",
                    TargetUrl = "https://room252.example/expired",
                    Placement = EnumAdPlacement.InArticleBottom.ToDbString(),
                    EndDate = now.AddMinutes(-1),
                    IsActive = true,
                    CreatedAt = now
                },
                new TblAd
                {
                    AdId = pausedId,
                    Title = "Paused Ad",
                    ImageUrl = "/uploads/ads/paused.webp",
                    TargetUrl = "https://room252.example/paused",
                    Placement = EnumAdPlacement.InArticleBottom.ToDbString(),
                    IsActive = false,
                    CreatedAt = now
                });
            await db.SaveChangesAsync();
        }

        using var publicClient = _publicFactory.CreateClient();

        // Raw JSON check: omits ClickCount & ImpressionCount
        var rawJson = await publicClient.GetStringAsync($"/api/public/ad/list?Placement=InArticleBottom&ArticleCategoryId={CategoryId}");
        rawJson.Should().NotContain("ClickCount");
        rawJson.Should().NotContain("ImpressionCount");

        var listRes = JsonSerializer.Deserialize<Result<List<PublicAdResModel>>>(rawJson, JsonOptions);
        listRes!.IsSuccess.Should().BeTrue();
        listRes.Data!.Select(a => a.AdId).Should().BeEquivalentTo([activeCatId, activeGlobalId]);

        // Different category gets only global ad
        var otherCatRes = await (await publicClient.GetAsync($"/api/public/ad/list?Placement=InArticleBottom&ArticleCategoryId={OtherCategoryId}"))
            .Content.ReadFromJsonAsync<Result<List<PublicAdResModel>>>(JsonOptions);
        otherCatRes!.Data!.Select(a => a.AdId).Should().BeEquivalentTo([activeGlobalId]);

        // Impression & Click increment
        (await publicClient.PostAsync($"/api/public/ad/{activeCatId}/impression", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await publicClient.PostAsync($"/api/public/ad/{activeCatId}/click", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _publicFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var ad = await db.TblAds.FirstAsync(a => a.AdId == activeCatId);
            ad.ImpressionCount.Should().Be(1);
            ad.ClickCount.Should().Be(1);
        }
    }

    [Fact]
    public async Task AdminStaff_DetailUpdateDelete_ProtectsLastActiveAdmin_AndClearsTokens()
    {
        using var adminClient = CreateAdminClient();

        // Detail
        var detail = await (await adminClient.PostAsJsonAsync("/api/admin/staff/Detail", new StaffIdReqModel { AdminId = EditorId }))
            .Content.ReadFromJsonAsync<Result<StaffAccountResModel>>(JsonOptions);
        detail!.IsSuccess.Should().BeTrue();
        detail.Data!.Username.Should().Be("editor.maya");

        // Update
        var updated = await (await adminClient.PostAsJsonAsync("/api/admin/staff/Update", new UpdateStaffReqModel
        {
            AdminId = EditorId,
            Username = "editor.maya.updated",
            Email = "maya.updated@example.test"
        })).Content.ReadFromJsonAsync<Result<StaffAccountResModel>>(JsonOptions);
        updated!.IsSuccess.Should().BeTrue();
        updated.Data!.Username.Should().Be("editor.maya.updated");

        // Cannot delete sole active Admin
        var soleDelete = await (await adminClient.PostAsJsonAsync("/api/admin/staff/Delete", new StaffIdReqModel { AdminId = SoleAdminId }))
            .Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        soleDelete!.IsError.Should().BeTrue();
        soleDelete.RespCode.Should().Be(JsonResource.Validation);

        // Deleting Editor succeeds & clears refresh tokens
        var editorDelete = await (await adminClient.PostAsJsonAsync("/api/admin/staff/Delete", new StaffIdReqModel { AdminId = EditorId }))
            .Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        editorDelete!.IsSuccess.Should().BeTrue();

        using var scope = _adminFactory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        var deletedEditor = await db.TblAdmins.IgnoreQueryFilters().FirstAsync(a => a.AdminId == EditorId);
        deletedEditor.IsDeleted.Should().BeTrue();
        deletedEditor.IsActive.Should().BeFalse();
        deletedEditor.RefreshTokenHash.Should().BeNull();
    }

    [Fact]
    public async Task PublicContact_HoneypotFilled_ReturnsSuccessWithoutSaving()
    {
        using var publicClient = _publicFactory.CreateClient();

        var botRes = await (await publicClient.PostAsJsonAsync("/api/public/contact/submit", new PublicContactSubmitReqModel
        {
            SenderName = "Spam Bot",
            SenderEmail = "bot@spam.test",
            Subject = "Buy now",
            MessageBody = "Spam content here.",
            Website = "https://spam.example"
        })).Content.ReadFromJsonAsync<Result<string>>(JsonOptions);

        botRes!.IsSuccess.Should().BeTrue();

        using (var scope = _publicFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            (await db.TblContactMessages.CountAsync()).Should().Be(0);
        }

        // Real visitor (empty Website) persists normally
        var humanRes = await (await publicClient.PostAsJsonAsync("/api/public/contact/submit", new PublicContactSubmitReqModel
        {
            SenderName = "Aung Kyaw",
            SenderEmail = "aung@example.test",
            Subject = "Editorial tip",
            MessageBody = "Loved the latest issue.",
            Website = ""
        })).Content.ReadFromJsonAsync<Result<string>>(JsonOptions);

        humanRes!.IsSuccess.Should().BeTrue();

        using (var scope = _publicFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            (await db.TblContactMessages.CountAsync()).Should().Be(1);
        }
    }

    private HttpClient CreateAdminClient()
    {
        var client = _adminFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _adminToken);
        return client;
    }

    public void Dispose()
    {
        _adminFactory.Dispose();
        _publicFactory.Dispose();
    }
}
