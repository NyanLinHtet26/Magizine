using System;
using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblAccountToken
{
    public string AccountTokenId { get; set; } = null!;

    public string AccountType { get; set; } = null!;

    public string AccountId { get; set; } = null!;

    public string Purpose { get; set; } = null!;

    public string TokenHash { get; set; } = null!;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
