namespace Magizine.DataBase.Models;

public partial class TblAuthor
{
    public string? ReaderId { get; set; }
}

public partial class TblAdmin
{
    public string? ActiveSessionId { get; set; }
}
