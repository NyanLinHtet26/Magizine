using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Tokens;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Magizine.Shared.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MagizinePublic.Api.Features.Newsletter;

public sealed class NewsletterService
{
    private const string GenericSubscribeMessage = "If that address is eligible, check your inbox to confirm your subscription.";

    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NewsletterService> _logger;
    private readonly IEmailSender? _emailSender;
    private readonly AppUrlOptions _appUrls;

    public NewsletterService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<NewsletterService> logger,
        IEmailSender? emailSender = null,
        IOptions<AppUrlOptions>? appUrlOptions = null)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
        _emailSender = emailSender;
        _appUrls = appUrlOptions?.Value ?? new AppUrlOptions();
    }

    public async Task<Result<bool>> SubscribeAsync(
        PublicNewsletterSubscribeReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var email = req.Email.Trim().ToLowerInvariant();
            var fullName = string.IsNullOrWhiteSpace(req.FullName) ? null : req.FullName.Trim();
            var now = _timeProvider.GetUtcNow();

            var existing = await _db.TblNewsletters
                .FirstOrDefaultAsync(n => n.Email.ToLower() == email, ct);

            if (existing is not null)
            {
                // Confirmed & active subscriber: return identical message without revealing status.
                if (existing.IsActive && existing.ConfirmedAt.HasValue)
                {
                    if (fullName is not null && string.IsNullOrWhiteSpace(existing.FullName))
                    {
                        existing.FullName = fullName;
                        existing.UpdatedAt = now;
                        await _db.SaveChangesAsync(ct);
                    }

                    return Result<bool>.Success(true, GenericSubscribeMessage);
                }

                // Unconfirmed or previously unsubscribed row: reactivate same row pending fresh confirmation.
                var confirmToken = AccountTokenService.GenerateUrlSafeToken();
                var unsubscribeToken = AccountTokenService.GenerateUrlSafeToken();

                existing.IsActive = false;
                existing.ConfirmedAt = null;
                existing.UnsubscribedAt = null;
                existing.ConfirmTokenHash = AccountTokenService.ComputeSha256Hex(confirmToken);
                existing.UnsubscribeTokenHash = AccountTokenService.ComputeSha256Hex(unsubscribeToken);
                if (fullName is not null)
                {
                    existing.FullName = fullName;
                }
                existing.UpdatedAt = now;

                await _db.SaveChangesAsync(ct);
                await TrySendConfirmationEmailAsync(email, confirmToken, unsubscribeToken, ct);
                return Result<bool>.Success(true, GenericSubscribeMessage);
            }

            var newConfirmToken = AccountTokenService.GenerateUrlSafeToken();
            var newUnsubscribeToken = AccountTokenService.GenerateUrlSafeToken();

            var entry = new TblNewsletter
            {
                NewsletterId = Ulid.NewUlid().ToString(),
                Email = email,
                FullName = fullName,
                SubscribedAt = now,
                IsActive = false,
                ConfirmedAt = null,
                ConfirmTokenHash = AccountTokenService.ComputeSha256Hex(newConfirmToken),
                UnsubscribeTokenHash = AccountTokenService.ComputeSha256Hex(newUnsubscribeToken),
                CreatedAt = now,
                IsDeleted = false
            };

            _db.TblNewsletters.Add(entry);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                _db.Entry(entry).State = EntityState.Detached;
                return Result<bool>.Success(true, GenericSubscribeMessage);
            }

            await TrySendConfirmationEmailAsync(email, newConfirmToken, newUnsubscribeToken, ct);
            return Result<bool>.Success(true, GenericSubscribeMessage);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error subscribing email to newsletter"));
        }
    }

    public async Task<Result<bool>> ConfirmAsync(
        NewsletterTokenReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var tokenHash = AccountTokenService.ComputeSha256Hex(req.Token);
            var subscriber = await _db.TblNewsletters
                .FirstOrDefaultAsync(n => n.ConfirmTokenHash == tokenHash, ct);

            if (subscriber is null)
            {
                return Result<bool>.Error(
                    JsonResource.Validation,
                    "This newsletter confirmation link is invalid or has already been used.");
            }

            var now = _timeProvider.GetUtcNow();
            subscriber.IsActive = true;
            subscriber.ConfirmedAt = now;
            subscriber.SubscribedAt = now;
            subscriber.UnsubscribedAt = null;
            subscriber.ConfirmTokenHash = null;
            subscriber.UpdatedAt = now;

            await _db.SaveChangesAsync(ct);
            return Result<bool>.Success(true, "Your newsletter subscription is confirmed.");
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error confirming newsletter subscription"));
        }
    }

    public async Task<Result<bool>> UnsubscribeAsync(
        NewsletterTokenReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var tokenHash = AccountTokenService.ComputeSha256Hex(req.Token);
            var subscriber = await _db.TblNewsletters
                .FirstOrDefaultAsync(n => n.UnsubscribeTokenHash == tokenHash, ct);

            if (subscriber is null)
            {
                return Result<bool>.Error(
                    JsonResource.Validation,
                    "This unsubscribe link is invalid.");
            }

            if (subscriber.IsActive || subscriber.UnsubscribedAt is null)
            {
                var now = _timeProvider.GetUtcNow();
                subscriber.IsActive = false;
                subscriber.UnsubscribedAt = now;
                subscriber.ConfirmTokenHash = null;
                subscriber.UpdatedAt = now;
                await _db.SaveChangesAsync(ct);
            }

            return Result<bool>.Success(true, "You have been unsubscribed from the newsletter.");
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error unsubscribing from newsletter"));
        }
    }

    private async Task TrySendConfirmationEmailAsync(
        string email,
        string confirmToken,
        string unsubscribeToken,
        CancellationToken ct)
    {
        if (_emailSender is null)
        {
            return;
        }

        try
        {
            var confirmUrl = _appUrls.BuildPublicUrl($"/newsletter/confirm?token={Uri.EscapeDataString(confirmToken)}");
            var unsubscribeUrl = _appUrls.BuildPublicUrl($"/newsletter/unsubscribe?token={Uri.EscapeDataString(unsubscribeToken)}");

            await _emailSender.SendAsync(
                new EmailMessage(
                    email,
                    "Confirm your room252 newsletter subscription",
                    $"Confirm your subscription by visiting:\n{confirmUrl}\n\nYou can unsubscribe at any time:\n{unsubscribeUrl}"),
                ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send newsletter confirmation email to '{Email}'", email);
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };
}
