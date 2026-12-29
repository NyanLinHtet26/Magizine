using Magizine.DataBase;
using Magizine.DataBase.Models;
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
            var now = _timeProvider.GetUtcNow();
            var id = Ulid.NewUlid().ToString();

            _db.TblContactMessages.Add(new TblContactMessage
            {
                ContactMessageId = id,
                SenderName = req.SenderName.Trim(),
                SenderEmail = req.SenderEmail.Trim().ToLowerInvariant(),
                Subject = string.IsNullOrWhiteSpace(req.Subject) ? null : req.Subject.Trim(),
                MessageBody = req.MessageBody.Trim(),
                IsRead = false,
                CreatedAt = now,
                IsDeleted = false
            });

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
