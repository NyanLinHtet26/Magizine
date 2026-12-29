namespace Magizine.Shared.Services;

/// <summary>
/// Frontend base URLs used to assemble clickable links inside outbound emails,
/// respecting the host split between the Magazine site (:3000) and Staff Desk (:3001).
/// </summary>
public sealed class AppUrlOptions
{
    public const string SectionName = "AppUrls";

    public string PublicBaseUrl { get; set; } = "http://localhost:3000";
    public string AdminBaseUrl { get; set; } = "http://localhost:3001";

    public string BuildPublicUrl(string pathAndQuery) =>
        Combine(PublicBaseUrl, "http://localhost:3000", pathAndQuery);

    public string BuildAdminUrl(string pathAndQuery) =>
        Combine(AdminBaseUrl, "http://localhost:3001", pathAndQuery);

    private static string Combine(string? configured, string fallback, string pathAndQuery)
    {
        var root = string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
        root = root.TrimEnd('/');
        var path = pathAndQuery.StartsWith('/') ? pathAndQuery : $"/{pathAndQuery}";
        return $"{root}{path}";
    }
}
