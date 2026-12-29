using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.Newsletter;

public sealed class NewsletterService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NewsletterService> _logger;

    public NewsletterService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<NewsletterService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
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
                if (!existing.IsActive)
                {
                    existing.IsActive = true;
                    existing.SubscribedAt = now;
                    existing.UnsubscribedAt = null;
                    existing.UpdatedAt = now;
                }

                if (fullName is not null && string.IsNullOrWhiteSpace(existing.FullName))
                {
                    existing.FullName = fullName;
                    existing.UpdatedAt = now;
                }

                await _db.SaveChangesAsync(ct);
                return Result<bool>.Success(true, "You are subscribed to the newsletter.");
            }

            var entry = new TblNewsletter
            {
                NewsletterId = Ulid.NewUlid().ToString(),
                Email = email,
                FullName = fullName,
                SubscribedAt = now,
                IsActive = true,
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
            }

            return Result<bool>.Success(true, "You are subscribed to the newsletter.");
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error subscribing email to newsletter"));
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };
}
