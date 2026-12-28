namespace Magizine.Shared.Enums;

/// <summary>
/// Valid values for <c>Tbl_Admin.Role</c> (<c>nvarchar(30) NOT NULL DEFAULT 'Editor'</c>).
/// </summary>
/// <remarks>
/// The MEMBER NAME IS THE STORED VALUE - renaming a member is a breaking data change.
/// Staff portal uses two roles: <see cref="Admin"/> (full staff &amp; catalog control)
/// and <see cref="Editor"/> (manuscript review, pitches, read-only published/category access).
/// </remarks>
public enum EnumAdminRole
{
    /// <summary>Full control over editorial desk, staff, authors, categories, and published catalog.</summary>
    Admin,

    /// <summary>May review submissions, handle reader pitches, and read published content. Database default.</summary>
    Editor
}
