extern alias PublicApi;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Tokens;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Models.Auth;
using Magizine.Shared.Models.Reader;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizineAdmin.Api.Features.RequestArticle;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using PublicProgram = PublicApi::Program;
using AdminAuthService = MagizineAdmin.Api.Features.Auth.AuthService;
using AdminRequestArticleService = MagizineAdmin.Api.Features.RequestArticle.RequestArticleService;

namespace Magizine.Tests.Features.Auth;

internal sealed class RecoveryNoOpDapperService : DapperService
{
    public override Task<T?> GetFirstOrDefaultAsync<T>(string query, object? parameters = null) where T : default
        => Task.FromResult<T?>(default);

    public override Task<List<T>> GetListAsync<T>(string query, object? parameters = null)
        => Task.FromResult(new List<T>());
}

internal sealed class CapturingEmailSender : IEmailSender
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
        match.Success.Should().BeTrue($"expected link containing {pathFragment}?token=... in:\n{textBody}");
        return Uri.UnescapeDataString(match.Groups[1].Value);
    }
}

public sealed class AccountRecoveryAndVerificationTests : IDisposable
{
    private const string TestJwtKey = "wave3_recovery_test_signing_key_must_be_32_bytes_minimum!";
    private const string AdminId = "01JW3ADMIN0000000000000001";
    private const string CategoryId = "01JW3CAT000000000000000001";
    private const string LettersDeskAuthorId = "01JW3LDESK0000000000000001";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = null
    };

    private readonly string _dbName = $"Wave3RecoveryDb_{Guid.NewGuid():N}";
    private readonly CapturingEmailSender _emailSender = new();
    private readonly WebApplicationFactory<PublicProgram> _publicFactory;
    private readonly WebApplicationFactory<Program> _adminFactory;

    public AccountRecoveryAndVerificationTests()
    {
        var sharedProvider = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .BuildServiceProvider();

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
                    ["RateLimiting:AuthStrictPermitLimit"] = "100",
                    ["AppUrls:PublicBaseUrl"] = "http://localhost:3000",
                    ["Email:Provider"] = "DevLog"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                RemoveDbAndEmail(services);
                services.AddDbContext<MagizineDbContext>(options =>
                    options.UseInMemoryDatabase(_dbName).UseInternalServiceProvider(sharedProvider));
                services.AddScoped<DapperService, RecoveryNoOpDapperService>();
                services.AddSingleton<IEmailSender>(_emailSender);
            });
        });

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
                    ["Jwt:AccessTokenExpiryMinutes"] = "15",
                    ["RateLimiting:AuthStrictPermitLimit"] = "100",
                    ["AppUrls:AdminBaseUrl"] = "http://localhost:3001",
                    ["Email:Provider"] = "DevLog"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                RemoveDbAndEmail(services);
                var adminProvider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();
                services.AddDbContext<MagizineDbContext>(options =>
                    options.UseInMemoryDatabase($"{_dbName}_Admin").UseInternalServiceProvider(adminProvider));
                services.AddScoped<DapperService, RecoveryNoOpDapperService>();
                services.AddSingleton<IEmailSender>(_emailSender);
            });
        });

        SeedData();
    }

    private static void RemoveDbAndEmail(IServiceCollection services)
    {
        var toRemove = services
            .Where(d =>
                d.ServiceType == typeof(DbContextOptions<MagizineDbContext>) ||
                d.ServiceType == typeof(DbContextOptions) ||
                d.ServiceType == typeof(DapperService) ||
                d.ServiceType == typeof(IEmailSender))
            .ToList();
        foreach (var d in toRemove) services.Remove(d);
    }

    private void SeedData()
    {
        var now = DateTimeOffset.UtcNow;
        var hasher = new PasswordHasher();

        using (var scope = _publicFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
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
                AuthorId = LettersDeskAuthorId,
                FirstName = "Letters",
                LastName = "Desk",
                Email = "letters-desk@room252.invalid",
                PasswordHash = hasher.Hash("UnusedSecret123!"),
                Slug = "letters-desk",
                IsApproved = true,
                IsActive = true,
                CreatedAt = now
            });
            db.SaveChanges();
        }

        using (var scope = _adminFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            db.TblAdmins.Add(new TblAdmin
            {
                AdminId = AdminId,
                Username = "chief",
                Email = "chief@example.test",
                PasswordHash = hasher.Hash("InitialAdmin123!"),
                Role = EnumAdminRole.Admin.ToDbString(),
                IsActive = true,
                CreatedAt = now
            });
            db.SaveChanges();
        }
    }

    [Fact]
    public async Task Reader_Verification_EmailChange_OpenWritingGate_PitchDeclineEmail_AndPasswordReset_WorkEndToEnd()
    {
        using var client = _publicFactory.CreateClient();

        // 1. Register -> sends verification email, EmailVerifiedAt is null
        var regRes = await (await client.PostAsJsonAsync("/api/public/auth/Register", new ReaderRegisterReqModel
        {
            FirstName = "Sora",
            LastName = "Tanaka",
            Email = "sora@example.test",
            Password = "OldPassword123!",
            ConfirmPassword = "OldPassword123!"
        })).Content.ReadFromJsonAsync<Result<ReaderLoginResModel>>(JsonOptions);

        regRes!.IsSuccess.Should().BeTrue();
        regRes.Data!.Reader.EmailVerifiedAt.Should().BeNull();
        var readerId = regRes.Data.Reader.ReaderId;

        var verifyEmailMsg = _emailSender.Sent.Should().ContainSingle(m => m.To == "sora@example.test").Subject;
        var verifyToken = CapturingEmailSender.ExtractToken(verifyEmailMsg.TextBody, "/reader/verify-email");

        // 2. Seed a pitch and confirm OpenWriting is blocked while email is unverified
        string pitchId;
        using (var scope = _publicFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            pitchId = Ulid.NewUlid().ToString();
            db.TblRequestArticles.Add(new TblRequestArticle
            {
                RequestArticleId = pitchId,
                Title = "Rain on Tin Roofs",
                Slug = "rain-on-tin-roofs",
                Body = "A story about monsoon afternoons.",
                ArticleCategoryId = CategoryId,
                AuthorId = LettersDeskAuthorId,
                ReaderId = readerId,
                Status = EnumRequestArticleStatus.Pitched.ToDbString(),
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();

            var adminReq = CreateAdminRequestArticleService(db);
            var blockedOpen = await adminReq.ResolveWritingAsync(new OpenWritingReqModel
            {
                ReaderId = readerId,
                RequestArticleId = pitchId,
                Decision = "Open"
            });
            blockedOpen.IsError.Should().BeTrue();
            blockedOpen.RespCode.Should().Be(JsonResource.Validation);
            blockedOpen.RespDesp.Should().Contain("verify their email");
        }

        // 3. VerifyEmail succeeds once and rejects second use
        var verifyOk = await (await client.PostAsJsonAsync("/api/public/auth/VerifyEmail", new VerifyEmailReqModel
        {
            Token = verifyToken
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        verifyOk!.IsSuccess.Should().BeTrue();

        var verifyReuse = await (await client.PostAsJsonAsync("/api/public/auth/VerifyEmail", new VerifyEmailReqModel
        {
            Token = verifyToken
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        verifyReuse!.IsError.Should().BeTrue();

        // 4. Decline sends polite decline email to reader
        using (var scope = _publicFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var adminReq = CreateAdminRequestArticleService(db);
            var declineRes = await adminReq.ResolveWritingAsync(new OpenWritingReqModel
            {
                ReaderId = readerId,
                RequestArticleId = pitchId,
                Decision = "Decline"
            });
            declineRes.IsSuccess.Should().BeTrue();
        }
        _emailSender.Sent.Should().Contain(m => m.To == "sora@example.test" && m.Subject.Contains("pitch"));

        // 5. Changing email via UpdateProfile clears EmailVerifiedAt and sends a new verification link
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", regRes.Data.AccessToken);
        var updateRes = await (await client.PostAsJsonAsync("/api/public/auth/UpdateProfile", new UpdateReaderProfileReqModel
        {
            FirstName = "Sora",
            LastName = "Tanaka",
            Username = regRes.Data.Reader.Username,
            Email = "sora.new@example.test"
        })).Content.ReadFromJsonAsync<Result<ReaderProfileResModel>>(JsonOptions);
        updateRes!.IsSuccess.Should().BeTrue();
        updateRes.Data!.EmailVerifiedAt.Should().BeNull();
        _emailSender.Sent.Should().Contain(m => m.To == "sora.new@example.test" && m.TextBody.Contains("/reader/verify-email?token="));

        // 6. ForgotPassword returns identical message for unknown and known emails
        client.DefaultRequestHeaders.Authorization = null;
        var unknownForgot = await (await client.PostAsJsonAsync("/api/public/auth/ForgotPassword", new ForgotPasswordReqModel
        {
            Email = "nobody@example.test"
        })).Content.ReadFromJsonAsync<Result<string>>(JsonOptions);

        var knownForgot = await (await client.PostAsJsonAsync("/api/public/auth/ForgotPassword", new ForgotPasswordReqModel
        {
            Email = "sora.new@example.test"
        })).Content.ReadFromJsonAsync<Result<string>>(JsonOptions);

        unknownForgot!.IsSuccess.Should().BeTrue();
        knownForgot!.IsSuccess.Should().BeTrue();
        unknownForgot.Data.Should().Be(knownForgot.Data);

        var resetMsg = _emailSender.Sent.Last(m => m.To == "sora.new@example.test" && m.TextBody.Contains("/reader/reset-password"));
        var resetToken = CapturingEmailSender.ExtractToken(resetMsg.TextBody, "/reader/reset-password");

        // 7. ResetPassword updates password, revokes active session, and rejects reuse
        var resetRes = await (await client.PostAsJsonAsync("/api/public/auth/ResetPassword", new ResetPasswordReqModel
        {
            Token = resetToken,
            NewPassword = "BrandNewPassword123!",
            ConfirmPassword = "BrandNewPassword123!"
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        resetRes!.IsSuccess.Should().BeTrue();

        var reuseReset = await (await client.PostAsJsonAsync("/api/public/auth/ResetPassword", new ResetPasswordReqModel
        {
            Token = resetToken,
            NewPassword = "AnotherPassword123!",
            ConfirmPassword = "AnotherPassword123!"
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        reuseReset!.IsError.Should().BeTrue();

        // Old access token / session is now rejected (401)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", regRes.Data.AccessToken);
        var oldSessionMe = await client.PostAsJsonAsync("/api/public/auth/Me", new { });
        oldSessionMe.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // New password signs in cleanly
        client.DefaultRequestHeaders.Authorization = null;
        var newLogin = await (await client.PostAsJsonAsync("/api/public/auth/Login", new ReaderLoginReqModel
        {
            UsernameOrEmail = "sora.new@example.test",
            Password = "BrandNewPassword123!"
        })).Content.ReadFromJsonAsync<Result<ReaderLoginResModel>>(JsonOptions);
        newLogin!.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Admin_ForgotAndResetPassword_ClearsSession_AndRejectsExpiredToken()
    {
        using var adminClient = _adminFactory.CreateClient();

        // Sign in first to create an active session
        var loginRes = await (await adminClient.PostAsJsonAsync("/api/admin/auth/Login", new AdminLoginReqModel
        {
            UsernameOrEmail = "chief@example.test",
            Password = "InitialAdmin123!"
        })).Content.ReadFromJsonAsync<Result<AdminLoginResModel>>(JsonOptions);
        loginRes!.IsSuccess.Should().BeTrue();
        var oldAccessToken = loginRes.Data!.AccessToken;

        // ForgotPassword for unknown vs known email returns identical message
        var unknownRes = await (await adminClient.PostAsJsonAsync("/api/admin/auth/ForgotPassword", new ForgotPasswordReqModel
        {
            Email = "missing@example.test"
        })).Content.ReadFromJsonAsync<Result<string>>(JsonOptions);

        var knownRes = await (await adminClient.PostAsJsonAsync("/api/admin/auth/ForgotPassword", new ForgotPasswordReqModel
        {
            Email = "chief@example.test"
        })).Content.ReadFromJsonAsync<Result<string>>(JsonOptions);

        unknownRes!.Data.Should().Be(knownRes!.Data);

        var resetEmail = _emailSender.Sent.Last(m => m.To == "chief@example.test");
        resetEmail.TextBody.Should().Contain("http://localhost:3001/admin/reset-password?token=");
        var resetToken = CapturingEmailSender.ExtractToken(resetEmail.TextBody, "/admin/reset-password");

        // Expire the token and confirm ResetPassword fails
        using (var scope = _adminFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MagizineDbContext>();
            var hash = AccountTokenService.ComputeSha256Hex(resetToken);
            var row = await db.TblAccountTokens.FirstAsync(t => t.TokenHash == hash);
            row.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var expiredRes = await (await adminClient.PostAsJsonAsync("/api/admin/auth/ResetPassword", new ResetPasswordReqModel
        {
            Token = resetToken,
            NewPassword = "NewAdminPassword123!",
            ConfirmPassword = "NewAdminPassword123!"
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        expiredRes!.IsError.Should().BeTrue();

        // Issue fresh token and reset cleanly
        await adminClient.PostAsJsonAsync("/api/admin/auth/ForgotPassword", new ForgotPasswordReqModel
        {
            Email = "chief@example.test"
        });
        var freshToken = CapturingEmailSender.ExtractToken(
            _emailSender.Sent.Last(m => m.To == "chief@example.test").TextBody,
            "/admin/reset-password");

        var resetOk = await (await adminClient.PostAsJsonAsync("/api/admin/auth/ResetPassword", new ResetPasswordReqModel
        {
            Token = freshToken,
            NewPassword = "NewAdminPassword123!",
            ConfirmPassword = "NewAdminPassword123!"
        })).Content.ReadFromJsonAsync<Result<bool>>(JsonOptions);
        resetOk!.IsSuccess.Should().BeTrue();

        // Old admin session is now revoked (401)
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldAccessToken);
        var oldMe = await adminClient.PostAsJsonAsync("/api/admin/auth/Me", new { });
        oldMe.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // New password works
        adminClient.DefaultRequestHeaders.Authorization = null;
        var relogin = await (await adminClient.PostAsJsonAsync("/api/admin/auth/Login", new AdminLoginReqModel
        {
            UsernameOrEmail = "chief@example.test",
            Password = "NewAdminPassword123!"
        })).Content.ReadFromJsonAsync<Result<AdminLoginResModel>>(JsonOptions);
        relogin!.IsSuccess.Should().BeTrue();
    }

    private AdminRequestArticleService CreateAdminRequestArticleService(MagizineDbContext db)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(MagizineClaims.Subject, AdminId),
            new Claim(MagizineClaims.Role, MagizineClaims.AdminRole)
        ], "Test");
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };

        return new AdminRequestArticleService(
            db,
            new RecoveryNoOpDapperService(),
            new PasswordHasher(),
            new StoryHtmlSanitizer(),
            accessor,
            NullLogger<AdminRequestArticleService>.Instance,
            TimeProvider.System,
            _emailSender);
    }

    public void Dispose()
    {
        _publicFactory.Dispose();
        _adminFactory.Dispose();
    }
}
