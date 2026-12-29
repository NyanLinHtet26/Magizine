using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Activity;

/// <summary>
/// Appends immutable staff audit trail entries into <c>Tbl_StaffActivity</c>.
/// Failures are logged without breaking the primary domain transaction.
/// </summary>
public sealed class StaffActivityLogger
{
    private readonly MagizineDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<StaffActivityLogger> _logger;

    public StaffActivityLogger(
        MagizineDbContext db,
        TimeProvider timeProvider,
        ILogger<StaffActivityLogger> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task RecordAsync(
        string? actorAdminId,
        string actorName,
        string actorRole,
        EnumStaffActivityAction action,
        string entityType,
        string? entityId,
        string summary,
        CancellationToken ct = default)
    {
        try
        {
            var safeActorName = string.IsNullOrWhiteSpace(actorName) ? "Staff" : actorName.Trim();
            if (safeActorName.Length > 100) safeActorName = safeActorName[..100];

            var safeRole = actorRole.TryToEnum(out EnumAdminRole parsedRole)
                ? parsedRole.ToDbString()
                : EnumAdminRole.Editor.ToDbString();

            var safeEntityType = string.IsNullOrWhiteSpace(entityType) ? "System" : entityType.Trim();
            if (safeEntityType.Length > 50) safeEntityType = safeEntityType[..50];

            var safeSummary = string.IsNullOrWhiteSpace(summary) ? action.ToDbString() : summary.Trim();
            if (safeSummary.Length > 500) safeSummary = safeSummary[..500];

            _db.TblStaffActivities.Add(new TblStaffActivity
            {
                ActivityId = Ulid.NewUlid().ToString(),
                ActorAdminId = string.IsNullOrWhiteSpace(actorAdminId) ? null : actorAdminId,
                ActorName = safeActorName,
                ActorRole = safeRole,
                Action = action.ToDbString(),
                EntityType = safeEntityType,
                EntityId = string.IsNullOrWhiteSpace(entityId) ? null : entityId,
                Summary = safeSummary,
                CreatedAt = _timeProvider.GetUtcNow()
            });

            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to record staff activity '{Action}' on '{EntityType}' ('{EntityId}')",
                action,
                entityType,
                entityId);
        }
    }
}
