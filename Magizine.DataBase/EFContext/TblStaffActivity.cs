using System;
using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblStaffActivity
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

    public virtual TblAdmin? ActorAdmin { get; set; }
}
