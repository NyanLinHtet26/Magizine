namespace Magizine.Shared.Security;

/// <summary>
/// Controls HTTPS enforcement for auth cookies and HTTPS redirection, bound from the
/// <c>AuthCookies</c> configuration section.
/// </summary>
/// <remarks>
/// Defaults to fail-closed (<see cref="RequireHttps"/> = <c>true</c>) so production deployments
/// never accidentally emit non-Secure refresh cookies. Set <c>AuthCookies:RequireHttps</c> to
/// <c>false</c> ONLY for private encrypted VPN HTTP test stages (such as <c>netbird</c> over
/// WireGuard). HTTPS requests always emit <c>Secure=true</c> regardless of this setting.
/// </remarks>
public sealed class AuthCookieOptions
{
    public const string SectionName = "AuthCookies";

    /// <summary>
    /// Enforces <c>Secure=true</c> on auth cookies outside Development and enables
    /// <c>UseHttpsRedirection()</c>. Defaults to <c>true</c>.
    /// </summary>
    public bool RequireHttps { get; set; } = true;

    /// <summary>
    /// Computes the <c>CookieOptions.Secure</c> flag for the current request.
    /// HTTPS requests always return <c>true</c>; Development HTTP returns <c>false</c>;
    /// non-Development HTTP honors <see cref="RequireHttps"/>.
    /// </summary>
    public bool ResolveSecureFlag(bool isDevelopment, bool isHttps)
        => isHttps || (!isDevelopment && RequireHttps);
}
