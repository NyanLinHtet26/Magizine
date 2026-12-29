namespace Magizine.Shared.Services;

/// <summary>
/// Prevents story slugs from colliding with literal public article routes
/// such as <c>GET /api/public/article/trending</c> and <c>GET /api/public/article/list</c>.
/// </summary>
public static class ArticleSlugHelper
{
    private static readonly HashSet<string> ReservedSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        "trending",
        "list"
    };

    public static bool IsReserved(string? slug) =>
        !string.IsNullOrWhiteSpace(slug) && ReservedSlugs.Contains(slug.Trim());

    public static string EnsureNotReserved(string slug)
    {
        var trimmed = slug.Trim();
        if (trimmed.Length == 0)
        {
            return "story";
        }

        return IsReserved(trimmed) ? $"{trimmed}-story" : trimmed;
    }
}
