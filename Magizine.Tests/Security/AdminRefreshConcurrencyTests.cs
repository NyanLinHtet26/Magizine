using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Security;
using MagizineAdmin.Api.Features.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Magizine.Tests.Security;

public class AdminRefreshConcurrencyTests : IAsyncLifetime
{
    private readonly InMemoryDatabaseRoot _database = new();
    private readonly string? _sqlConnection = GetIsolatedSqlConnection();
    private readonly IOptions<JwtOptions> _options = Options.Create(new JwtOptions
    {
        Issuer = "test-issuer",
        Audience = "test-audience",
        Key = new string('t', 64)
    });
    private readonly PasswordHasher _hasher = new();
    private const string AdminId = "01JADMIN000000000000000001";
    private const string Password = "Only-a-test-password";

    public async Task InitializeAsync()
    {
        if (_sqlConnection is not null)
        {
            await using var db = CreateContext();
            await db.Database.EnsureCreatedAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (_sqlConnection is not null)
        {
            await using var db = CreateContext();
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcrossRequests_OnlyOneRefreshRotates_AndLogoutPrevails(bool logoutWins)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        using var setup = CreateContext();
        setup.TblAdmins.Add(new TblAdmin
        {
            AdminId = AdminId,
            Username = "test-admin",
            Email = "admin@example.test",
            Role = "Admin",
            IsActive = true,
            PasswordHash = _hasher.Hash(Password)
        });
        await setup.SaveChangesAsync(ct);

        var login = await Service(setup).LoginAsync(
            new AdminLoginReqModel { UsernameOrEmail = "test-admin", Password = Password }, ct);
        Assert.True(login.IsSuccess, login.RespDesp);
        var loginBundle = Assert.IsType<AuthTokenBundle>(login.Data);

        var pause = new PauseFirstSave();
        using var first = CreateContext(pause);
        using var second = CreateContext();
        var delayedRefresh = Service(first).RefreshTokenAsync(loginBundle.RawRefreshToken, ct);
        try
        {
            await pause.Entered.Task.WaitAsync(ct);
            if (logoutWins)
            {
                var logout = await Service(second).LogoutAsync(loginBundle.RawRefreshToken, ct);
                Assert.True(logout.IsSuccess, logout.RespDesp);
            }
            else
            {
                var refresh = await Service(second).RefreshTokenAsync(loginBundle.RawRefreshToken, ct);
                Assert.True(refresh.IsSuccess, refresh.RespDesp);
                var rotated = Assert.IsType<AuthTokenBundle>(refresh.Data);
                Assert.NotNull(rotated.RawRefreshToken);
                Assert.Equal(loginBundle.Response.SessionId, rotated.Response.SessionId);
            }
        }
        finally
        {
            pause.Resume.TrySetResult();
        }

        var delayed = await delayedRefresh;
        using var verify = CreateContext();
        var admin = await verify.TblAdmins.SingleAsync(ct);
        if (logoutWins)
        {
            Assert.False(delayed.IsSuccess);
            Assert.Null(admin.RefreshTokenHash);
            Assert.Null(admin.ActiveSessionId);
        }
        else
        {
            Assert.True(delayed.IsSuccess, delayed.RespDesp);
            var grace = Assert.IsType<AuthTokenBundle>(delayed.Data);
            Assert.True(grace.Response.IsGracePeriodHit);
            Assert.Null(grace.RawRefreshToken);
            Assert.Equal(loginBundle.Response.SessionId, grace.Response.SessionId);

            var logout = await Service(verify).LogoutAsync(loginBundle.RawRefreshToken, ct);
            Assert.True(logout.IsSuccess, logout.RespDesp);
            Assert.Null(admin.RefreshTokenHash);
            Assert.Null(admin.ActiveSessionId);
        }
    }

    private MagizineDbContext CreateContext(SaveChangesInterceptor? interceptor = null)
    {
        var options = new DbContextOptionsBuilder<MagizineDbContext>();
        if (_sqlConnection is not null)
        {
            options.UseSqlServer(_sqlConnection);
        }
        else
        {
            options.UseInMemoryDatabase("auth", _database);
        }

        if (interceptor is not null)
        {
            options.AddInterceptors(interceptor);
        }

        return new MagizineDbContext(options.Options);
    }

    private static string? GetIsolatedSqlConnection()
    {
        var connection = Environment.GetEnvironmentVariable("MAGIZINE_AUTH_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connection))
        {
            return null;
        }

        return new SqlConnectionStringBuilder(connection)
        {
            InitialCatalog = $"MagizineAuthTests_{Guid.NewGuid():N}",
            Pooling = false
        }.ConnectionString;
    }

    private AuthService Service(MagizineDbContext ctx) => new(ctx, _hasher,
        new JwtTokenGenerator(_options, TimeProvider.System), _options, TimeProvider.System,
        new HttpContextAccessor(), NullLogger<AuthService>.Instance);

    private sealed class PauseFirstSave : SaveChangesInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Entered.TrySetResult())
            {
                await Resume.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
