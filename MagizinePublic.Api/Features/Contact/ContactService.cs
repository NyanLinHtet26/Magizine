using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Notifications;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Office;
using Microsoft.Extensions.Logging;

namespace MagizinePublic.Api.Features.Contact;

public sealed class ContactService
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ContactService> _logger;

    public ContactService(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<ContactService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<string>> SubmitAsync(
        PublicContactSubmitReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            // Honeypot trap: bots that fill the hidden Website field receive a generic success without persisting.
            if (!string.IsNullOrWhiteSpace(req.Website))
            {
                return Result<string>.Success(string.Empty, "Your message has been sent to the editorial office.");
            }

            var now = _timeProvider.GetUtcNow();
            var id = Ulid.NewUlid().ToString();

            var senderName = req.SenderName.Trim();
            var subject = string.IsNullOrWhiteSpace(req.Subject) ? null : req.Subject.Trim();

            _db.TblContactMessages.Add(new TblContactMessage
            {
                ContactMessageId = id,
                SenderName = senderName,
                SenderEmail = req.SenderEmail.Trim().ToLowerInvariant(),
                Subject = subject,
                MessageBody = req.MessageBody.Trim(),
                IsRead = false,
                CreatedAt = now,
                IsDeleted = false
            });

            var contactSummary = string.IsNullOrWhiteSpace(subject)
                ? $"New contact message from {senderName}."
                : $"{senderName}: {subject}";

            await NotificationWriter.StageForActiveAdminsAsync(
                _db,
                _timeProvider,
                "New contact message",
                contactSummary,
                EnumNotificationType.ContactMessage,
                EnumRelatedEntityType.ContactMessage,
                id,
                ct);

            await _db.SaveChangesAsync(ct);
            return Result<string>.Success(id, "Your message has been sent to the editorial office.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error saving public contact message"));
        }
    }
}
