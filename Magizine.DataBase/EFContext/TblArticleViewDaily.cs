using System;
using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblArticleViewDaily
{
    public string ArticleId { get; set; } = null!;

    public DateOnly ViewDate { get; set; }

    public int ViewCount { get; set; }

    public virtual TblArticle Article { get; set; } = null!;
}
