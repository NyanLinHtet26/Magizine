using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace Magizine.DataBase.Notifications;

/// <summary>
/// Stages <see cref="TblNotification"/> rows on <see cref="MagizineDbContext"/> without calling
/// <c>SaveChangesAsync</c>, so the triggering event and its notifications commit atomically.
/// </summary>
public static class NotificationWriter
{
    private const int MaxTitleLength = 200;
    private const int MaxMessageLength = 500;

    public static async Task StageForActiveStaffAsync(
        MagizineDbContext db,
        TimeProvider clock,
        string title,
        string message,
        EnumNotificationType type,
        EnumRelatedEntityType? relatedEntityType,
        string? relatedEntityId,
        CancellationToken ct = default)
    {
        var staffIds = await db.TblAdmins
            .AsNoTracking()
            .Where(a => a.IsActive)
            .Select(a => a.AdminId)
            .ToListAsync(ct);

        StageForAdminRecipients(db, clock, staffIds, title, message, type, relatedEntityType, relatedEntityId);
    }

    public static async Task StageForActiveAdminsAsync(
        MagizineDbContext db,
        TimeProvider clock,
        string title,
        string message,
        EnumNotificationType type,
        EnumRelatedEntityType? relatedEntityType,
        string? relatedEntityId,
        CancellationToken ct = default)
    {
        var adminRole = EnumAdminRole.Admin.ToDbString();
        var adminIds = await db.TblAdmins
            .AsNoTracking()
            .Where(a => a.IsActive && a.Role == adminRole)
            .Select(a => a.AdminId)
            .ToListAsync(ct);

        StageForAdminRecipients(db, clock, adminIds, title, message, type, relatedEntityType, relatedEntityId);
    }

    public static void StageForAuthor(
        MagizineDbContext db,
        TimeProvider clock,
        string authorId,
        string title,
        string message,
        EnumNotificationType type,
        EnumRelatedEntityType? relatedEntityType,
        string? relatedEntityId)
    {
        if (string.IsNullOrWhiteSpace(authorId))
        {
            return;
        }

        var now = clock.GetUtcNow();
        db.TblNotifications.Add(new TblNotification
        {
            NotificationId = Ulid.NewUlid().ToString(),
            RecipientAuthorId = authorId,
            RecipientAdminId = null,
            Title = Truncate(title, MaxTitleLength),
            Message = Truncate(message, MaxMessageLength),
            Type = type.ToDbString(),
            IsRead = false,
            RelatedEntityType = relatedEntityType?.ToDbString(),
            RelatedEntityId = relatedEntityId,
            CreatedAt = now,
            IsDeleted = false
        });
    }

    private static void StageForAdminRecipients(
        MagizineDbContext db,
        TimeProvider clock,
        IReadOnlyCollection<string> adminIds,
        string title,
        string message,
        EnumNotificationType type,
        EnumRelatedEntityType? relatedEntityType,
        string? relatedEntityId)
    {
        if (adminIds.Count == 0)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var safeTitle = Truncate(title, MaxTitleLength);
        var safeMessage = Truncate(message, MaxMessageLength);
        var typeDb = type.ToDbString();
        var relatedTypeDb = relatedEntityType?.ToDbString();

        foreach (var adminId in adminIds)
        {
            db.TblNotifications.Add(new TblNotification
            {
                NotificationId = Ulid.NewUlid().ToString(),
                RecipientAuthorId = null,
                RecipientAdminId = adminId,
                Title = safeTitle,
                Message = safeMessage,
                Type = typeDb,
                IsRead = false,
                RelatedEntityType = relatedTypeDb,
                RelatedEntityId = relatedEntityId,
                CreatedAt = now,
                IsDeleted = false
            });
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
