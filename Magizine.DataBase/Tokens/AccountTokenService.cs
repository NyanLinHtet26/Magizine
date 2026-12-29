using System.Security.Cryptography;
using System.Text;
using Magizine.DataBase.Models;
using Microsoft.EntityFrameworkCore;

namespace Magizine.DataBase.Tokens;

/// <summary>
/// Issues and validates single-use SHA-256 hashed account tokens (<c>Tbl_AccountToken</c>)
/// for both <c>Reader</c> and <c>Admin</c> accounts (<c>VerifyEmail</c> and <c>ResetPassword</c>).
/// </summary>
public static class AccountTokenService
{
    public const string AccountTypeReader = "Reader";
    public const string AccountTypeAdmin = "Admin";
    public const string PurposeVerifyEmail = "VerifyEmail";
    public const string PurposeResetPassword = "ResetPassword";

    public static readonly TimeSpan ResetPasswordLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan VerifyEmailLifetime = TimeSpan.FromHours(24);

    public static string GenerateUrlSafeToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string ComputeSha256Hex(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexString(bytes);
    }

    /// <summary>
    /// Marks any prior unused tokens for the same account + purpose as used and stages a new token.
    /// Does NOT call <c>SaveChangesAsync</c> so the caller can commit atomically.
    /// </summary>
    public static async Task<string> StageNewTokenAsync(
        MagizineDbContext db,
        TimeProvider clock,
        string accountType,
        string accountId,
        string purpose,
        TimeSpan lifetime,
        CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();

        var existingUnused = await db.TblAccountTokens
            .Where(t => t.AccountType == accountType
                && t.AccountId == accountId
                && t.Purpose == purpose
                && t.UsedAt == null)
            .ToListAsync(ct);

        foreach (var old in existingUnused)
        {
            old.UsedAt = now;
        }

        var rawToken = GenerateUrlSafeToken();
        db.TblAccountTokens.Add(new TblAccountToken
        {
            AccountTokenId = Ulid.NewUlid().ToString(),
            AccountType = accountType,
            AccountId = accountId,
            Purpose = purpose,
            TokenHash = ComputeSha256Hex(rawToken),
            ExpiresAt = now.Add(lifetime),
            UsedAt = null,
            CreatedAt = now
        });

        return rawToken;
    }

    public static async Task<TblAccountToken?> FindValidAsync(
        MagizineDbContext db,
        TimeProvider clock,
        string rawToken,
        string expectedAccountType,
        string expectedPurpose,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var hash = ComputeSha256Hex(rawToken);

        return await db.TblAccountTokens
            .FirstOrDefaultAsync(t =>
                t.TokenHash == hash
                && t.AccountType == expectedAccountType
                && t.Purpose == expectedPurpose
                && t.UsedAt == null
                && t.ExpiresAt > now,
                ct);
    }
}
