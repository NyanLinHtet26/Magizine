using System;
using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblReaderAuthorSubscription
{
    public string ReaderAuthorSubscriptionId { get; set; } = null!;

    public string ReaderId { get; set; } = null!;

    public string AuthorId { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }

    public virtual TblAuthor Author { get; set; } = null!;

    public virtual TblReader Reader { get; set; } = null!;
}
