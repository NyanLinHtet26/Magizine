using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Office;

public sealed class NotificationListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

public sealed class NotificationIdReqModel
{
    [Required(ErrorMessage = "NotificationId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string NotificationId { get; set; } = null!;
}

public sealed class StaffNotificationResModel
{
    public string NotificationId { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string Message { get; set; } = null!;
    public string Type { get; set; } = null!;
    public bool IsRead { get; set; }
    public string? RelatedEntityType { get; set; }
    public string? RelatedEntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
