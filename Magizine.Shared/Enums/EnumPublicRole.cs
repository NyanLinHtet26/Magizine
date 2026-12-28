namespace Magizine.Shared.Enums;

/// <summary>
/// Derived public portal roles for unified <c>Tbl_Reader</c> accounts in <c>MagizinePublic.Api</c>.
/// </summary>
/// <remarks>
/// <para>
/// Member names ARE the JSON wire values (serialized via <c>JsonStringEnumConverter</c>) — renaming a
/// member is a breaking API contract change.
/// </para>
/// <para>
/// The single source of truth for <see cref="Author"/> remains <c>Tbl_Author</c>
/// (<c>ReaderId != null &amp;&amp; IsApproved &amp;&amp; IsActive</c>). Public JWTs continue embedding
/// <see cref="Reader"/> with <c>sub = ReaderId</c> so opening or pausing an author desk takes effect
/// immediately without forcing re-login or introducing database drift.
/// </para>
/// </remarks>
public enum EnumPublicRole
{
    /// <summary>Standard magazine reader: profile, bookmarks, author subscriptions, and story pitches.</summary>
    Reader,

    /// <summary>Reader with an approved, active writing desk: all Reader capabilities plus Author Desk.</summary>
    Author
}
