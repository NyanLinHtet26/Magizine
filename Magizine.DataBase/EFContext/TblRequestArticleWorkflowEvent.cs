using System;
using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblRequestArticleWorkflowEvent
{
    public string WorkflowEventId { get; set; } = null!;

    public string RequestArticleId { get; set; } = null!;

    public string EventType { get; set; } = null!;

    public string? ActorId { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public virtual TblRequestArticle RequestArticle { get; set; } = null!;
}
