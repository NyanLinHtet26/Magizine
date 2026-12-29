extern alias PublicApi;

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PublicProgram = PublicApi::Program;

namespace Magizine.Tests.Features.Newsletter;

internal sealed class NewsletterNoOpDapperService : DapperService
{
    public override Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
        => Task.FromResult<T?>(default);

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());
}

internal sealed class NewsletterEmailCapturer : IEmailSender
{
    public List<EmailMessage> Sent { get; } = [];

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        Sent.Add(message);
        return Task.CompletedTask;
    }

    public static string ExtractToken(string textBody, string pathFragment)
    {
        var match = Regex.Match(textBody, Regex.Escape(pathFragment) + @"\?token=([A-Za-z0-9_\-]+)");
        match.Success.Should().BeTrue($"expected {pathFragment}?token=... in:\n{textBody}");
        return Uri.UnescapeDataString(match.Groups[1].Value);
    }
}

public sealed class NewsletterOptInIntegrationTests : IDisposable
{
    private const string TestJwtKey = "wave3_newsletter_test_signing_key_must_be_32_bytes_long!";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly string _dbName = $"Wave3NewsletterDb_{Guid.NewGuid():N}";
    private readonly NewsletterEmailCapturer _emailSender = new();
    private readonly WebApplicationFactory<PublicProgram> _factory;

    public NewsletterOptInIntegrationTests()
    {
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
                    ["Jwt:AccessTokenExpiryMinutes"] = "15",
                    ["RateLimiting:PitchSubmitPermitLimit"] = "100",
                    ["RateLimiting:AuthStrictPermitLimit"] = "100",
                    ["AppUrls:PublicBaseUrl"] = "http://localhost:3000",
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

                var provider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();

                services.AddDbContext<MagizineDbContext>(options =>
                    options.UseInMemoryDatabase(_dbName).UseInternalServiceProvider(provider));
                services.AddScoped<DapperService, NewsletterNoOpDapperService>();
                services.AddSingleton<IEmailSender>(_emailSender);
            });
        });
    }

    [Fact]
    public async Task Subscribe_Confirm_Unsubscribe_AndResubscribe_EnforceDoubleOptInAndNoEnumeration()
    {
        using var client = _factory.CreateClient();

        // 1. Subscribe creates a pending row (IsActive = false, ConfirmedAt = null)
        var sub1 = await (await client.PostAsJsonAsync("/api/public/newsletter/subscribe", new PublicNewsletterSubscribeReqModel
        {
            Email = "reader.letter@example.test",
            FullName = "Nadia"
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        sub1!.IsSuccess.Should().BeTrue();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var row = await db.TblNewsletters.SingleAsync(n => n.Email == "reader.letter@example.test");
            row.IsActive.Should().BeFalse();
            row.ConfirmedAt.Should().BeNull();
            row.ConfirmTokenHash.Should().NotBeNullOrWhiteSpace();
            row.UnsubscribeTokenHash.Should().NotBeNullOrWhiteSpace();
        }

        var email1 = _emailSender.Sent.Should().ContainSingle().Subject;
        var confirmToken1 = NewsletterEmailCapturer.ExtractToken(email1.TextBody, "/newsletter/confirm");
        var unsubscribeToken1 = NewsletterEmailCapturer.ExtractToken(email1.TextBody, "/newsletter/unsubscribe");

        // 2. Confirm activates subscription and consumes confirm token
        var confirmOk = await (await client.PostAsJsonAsync("/api/public/newsletter/confirm", new NewsletterTokenReqModel
        {
            Token = confirmToken1
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        confirmOk!.IsSuccess.Should().BeTrue();

        var confirmReuse = await (await client.PostAsJsonAsync("/api/public/newsletter/confirm", new NewsletterTokenReqModel
        {
            Token = confirmToken1
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        confirmReuse!.IsError.Should().BeTrue();

        // 3. Subscribing again while already confirmed gives identical generic response & does not emit duplicate email
        var subRepeat = await (await client.PostAsJsonAsync("/api/public/newsletter/subscribe", new PublicNewsletterSubscribeReqModel
        {
            Email = "reader.letter@example.test"
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        subRepeat!.IsSuccess.Should().BeTrue();
        subRepeat.RespDesp.Should().Be(sub1.RespDesp);
        _emailSender.Sent.Should().HaveCount(1);

        // 4. Unsubscribe deactivates row
        var unsubOk = await (await client.PostAsJsonAsync("/api/public/newsletter/unsubscribe", new NewsletterTokenReqModel
        {
            Token = unsubscribeToken1
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        unsubOk!.IsSuccess.Should().BeTrue();

        string originalId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var row = await db.TblNewsletters.SingleAsync(n => n.Email == "reader.letter@example.test");
            row.IsActive.Should().BeFalse();
            row.UnsubscribedAt.Should().NotBeNull();
            originalId = row.NewsletterId;
        }

        // 5. Re-subscribing reuses the exact same NewsletterId row and requires fresh confirmation
        var resub = await (await client.PostAsJsonAsync("/api/public/newsletter/subscribe", new PublicNewsletterSubscribeReqModel
        {
            Email = "reader.letter@example.test"
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        resub!.IsSuccess.Should().BeTrue();
        _emailSender.Sent.Should().HaveCount(2);

        var confirmToken2 = NewsletterEmailCapturer.ExtractToken(_emailSender.Sent[1].TextBody, "/newsletter/confirm");
        var confirm2 = await (await client.PostAsJsonAsync("/api/public/newsletter/confirm", new NewsletterTokenReqModel
        {
            Token = confirmToken2
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        confirm2!.IsSuccess.Should().BeTrue();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var rows = await db.TblNewsletters.Where(n => n.Email == "reader.letter@example.test").ToListAsync();
            rows.Should().ContainSingle();
            rows[0].NewsletterId.Should().Be(originalId);
            rows[0].IsActive.Should().BeTrue();
            rows[0].ConfirmedAt.Should().NotBeNull();
            rows[0].UnsubscribedAt.Should().BeNull();
        }
    }

    public void Dispose()
    {
        _factory.Dispose();
    }
}
