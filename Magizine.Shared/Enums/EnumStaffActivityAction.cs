namespace Magizine.Shared.Enums;

/// <summary>
/// Valid values for <c>Tbl_StaffActivity.Action</c>.
/// </summary>
/// <remarks>
/// Member names ARE the stored and JSON wire values — renaming a member is a breaking contract change.
/// </remarks>
public enum EnumStaffActivityAction
{
    Login,
    Publish,
    Reject,
    Submit,
    OpenWriting,
    DeclinePitch,
    PauseAuthor,
    RestoreAuthor,
    CreateStaff,
    ChangeRole,
    PauseStaff,
    CreateCategory,
    UpdateCategory,
    SetTrending,
    ClearTrending
}
