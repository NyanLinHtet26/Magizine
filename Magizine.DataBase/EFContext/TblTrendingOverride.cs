using System;
using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblTrendingOverride
{
    public string TrendingOverrideId { get; set; } = null!;

    public string ArticleId { get; set; } = null!;

    public DateTimeOffset? EndsAt { get; set; }

    public string SetByAdminId { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? RemovedAt { get; set; }

    public string? RemovedByAdminId { get; set; }

    public virtual TblArticle Article { get; set; } = null!;

    public virtual TblAdmin? RemovedByAdmin { get; set; }

    public virtual TblAdmin SetByAdmin { get; set; } = null!;
}
