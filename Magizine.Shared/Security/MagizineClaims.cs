namespace Magizine.Shared.Security;

/// <summary>
/// Claim type names used in our bearer tokens.
/// </summary>
/// <remarks>
/// Deliberately the raw RFC 7519 short names, not <c>ClaimTypes.*</c>. The JwtBearer handler is
/// configured with <c>MapInboundClaims = false</c>, so a claim named <c>role</c> in the token
/// arrives as <c>role</c> in <c>HttpContext.User</c> - no silent rewrite to
/// <see cref="System.Security.Claims.ClaimTypes.Role"/>. The brief
/// <c>NameClaimType</c> and <c>RoleClaimType</c> are set to match these constants, so
/// <c>[Authorize]</c> and <c>[Authorize(Roles = ...)]</c> keep working.
/// </remarks>
public static class MagizineClaims
{
    /// <summary>Subject - the 26-char ULID user id, as a string. The stable identity of the caller.</summary>
    public const string Subject = "sub";

    /// <summary>JWT id - a per-login identifier, so a specific session can be traced or revoked.</summary>
    public const string SessionId = "jti";

    /// <summary>Role name, matching an <c>EnumAdminRole</c> or portal role. Drives role-based authorization.</summary>
    public const string Role = "role";

    /// <summary>Display username. Never used for authorization - only for display and logging.</summary>
    public const string UserName = "username";

    /// <summary>
    /// Token purpose: <c>access</c> for API calls. Present so a future refresh token cannot be
    /// replayed as an access token.
    /// </summary>
    public const string TokenType = "typ";

    /// <summary>Value of <see cref="TokenType"/> for a normal API token.</summary>
    public const string AccessTokenType = "access";

    /// <summary>Staff role for full editorial and administrative control.</summary>
    public const string AdminRole = "Admin";

    /// <summary>Staff role for manuscript review, pitches, and read-only published/category access.</summary>
    public const string EditorRole = "Editor";

    /// <summary>Authorization policy permitting both <see cref="AdminRole"/> and <see cref="EditorRole"/>.</summary>
    public const string StaffPolicy = "Staff";

    /// <summary>Authorization policy permitting <see cref="AdminRole"/> only.</summary>
    public const string AdminOnlyPolicy = "AdminOnly";

    /// <summary>Authorization policy permitting any authenticated Public Reader.</summary>
    public const string ReaderPolicy = "Reader";

    /// <summary>Authorization policy permitting a Public Reader whose linked Author desk is open.</summary>
    public const string AuthorDeskPolicy = "AuthorDesk";

    /// <summary>Legacy HttpOnly cookie name cleared on Admin logout/password change.</summary>
    public const string AdminAccessTokenCookie = "admin_access_token";

    /// <summary>HttpOnly cookie carrying the long-lived opaque refresh token, scoped to /api/admin/auth.</summary>
    public const string AdminRefreshTokenCookie = "admin_refresh_token";

    /// <summary>Role claim value for Author identity.</summary>
    public const string AuthorRole = "Author";

    /// <summary>Legacy HttpOnly cookie name cleared on Author logout/password change.</summary>
    public const string AuthorAccessTokenCookie = "author_access_token";

    /// <summary>Legacy HttpOnly cookie name cleared on Author logout/password change.</summary>
    public const string AuthorRefreshTokenCookie = "author_refresh_token";

    /// <summary>Role claim value embedded in Public Reader JWTs (unified User + Author account).</summary>
    public const string ReaderRole = "Reader";

    /// <summary>Legacy HttpOnly cookie name cleared on Reader logout/password change.</summary>
    public const string ReaderAccessTokenCookie = "reader_access_token";

    /// <summary>HttpOnly cookie carrying the long-lived opaque refresh token, scoped to /api/public/auth.</summary>
    public const string ReaderRefreshTokenCookie = "reader_refresh_token";
}
