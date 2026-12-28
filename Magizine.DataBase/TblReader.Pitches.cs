using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblReader
{
    public virtual ICollection<TblRequestArticle> TblReaderPitches { get; set; } = new List<TblRequestArticle>();
}
