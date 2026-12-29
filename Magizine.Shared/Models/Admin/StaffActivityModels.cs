using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Admin;

public sealed class StaffActivityListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int? Year { get; set; }
    public int? Month { get; set; }

    [StringLength(26)]
    public string? AdminId { get; set; }

    [StringLength(40)]
    public string? Action { get; set; }
}

public sealed class StaffActivityResModel
{
    public string ActivityId { get; set; } = null!;
    public string? ActorAdminId { get; set; }
    public string ActorName { get; set; } = null!;
    public string ActorRole { get; set; } = null!;
    public string Action { get; set; } = null!;
    public string EntityType { get; set; } = null!;
    public string? EntityId { get; set; }
    public string Summary { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
