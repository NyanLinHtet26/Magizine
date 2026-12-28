namespace Magizine.DataBase.Models;

public partial class TblRequestArticle
{
    public string? ReaderId { get; set; }

    public virtual TblReader? Reader { get; set; }
}
