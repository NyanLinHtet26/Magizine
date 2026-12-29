extern alias PublicApi;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PublicProgram = PublicApi::Program;

namespace Magizine.Tests.Features.PublicForms;

internal sealed class PublicFormsNoOpDapperService : DapperService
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

public sealed class PublicNewsletterContactTests : IDisposable
{
    private const string TestJwtKey = "public_forms_test_signing_key_must_be_at_least_32_bytes_long!";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly WebApplicationFactory<PublicProgram> _factory;

    public PublicNewsletterContactTests()
    {
        var dbName = $"PublicFormsDb_{Guid.NewGuid():N}";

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
                    ["RateLimiting:PitchSubmitPermitLimit"] = "20",
                    ["Email:Provider"] = "DevLog"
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

                services.AddScoped<DapperService, PublicFormsNoOpDapperService>();
            });
        });
    }

    [Fact]
    public async Task AnonymousVisitor_CanSubscribeToNewsletterIdempotently_AndSubmitContactMessage()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. Newsletter subscribe + duplicate idempotency
        var sub1 = await client.PostAsJsonAsync(
            "/api/public/newsletter/subscribe",
            new PublicNewsletterSubscribeReqModel { Email = "Reader@Example.Test", FullName = "Reader One" });
        sub1.StatusCode.Should().Be(HttpStatusCode.OK);
        var sub1Res = await sub1.Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        sub1Res!.IsSuccess.Should().BeTrue();

        var sub2 = await client.PostAsJsonAsync(
            "/api/public/newsletter/subscribe",
            new PublicNewsletterSubscribeReqModel { Email = "reader@example.test" });
        sub2.StatusCode.Should().Be(HttpStatusCode.OK);
        var sub2Res = await sub2.Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        sub2Res!.IsSuccess.Should().BeTrue();

        // 2. Invalid email returns 400 ErrorEnvelope
        var badEmail = await client.PostAsJsonAsync(
            "/api/public/newsletter/subscribe",
            new PublicNewsletterSubscribeReqModel { Email = "not-an-email" });
        badEmail.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Public Contact submit persists row with ULID
        var contactRes = await client.PostAsJsonAsync(
            "/api/public/contact/submit",
            new PublicContactSubmitReqModel
            {
                SenderName = "Min Ko",
                SenderEmail = "minko@example.test",
                Subject = "Editorial note",
                MessageBody = "Loved the winter print issue."
            });
        contactRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var contactBody = await contactRes.Content.ReadFromJsonAsync<Result<string>>(JsonOptions);
        contactBody!.IsSuccess.Should().BeTrue();
        contactBody.Data.Should().HaveLength(26);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
        (await db.TblNewsletters.CountAsync()).Should().Be(1);
        (await db.TblContactMessages.CountAsync(m => m.ContactMessageId == contactBody.Data)).Should().Be(1);
    }

    public void Dispose() => _factory.Dispose();
}
