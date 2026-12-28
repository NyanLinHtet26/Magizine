namespace Magizine.Shared.Services;

/// <summary>
/// Server-side HTML sanitizer for editorial story bodies (<c>Tbl_RequestArticle.Body</c> and
/// <c>Tbl_Article.Body</c>). Strips executable scripts, event handlers, inline styles, and
/// dangerous URI schemes while preserving safe editorial markup.
/// </summary>
public interface IStoryHtmlSanitizer
{
    /// <summary>
    /// Sanitizes HTML story markup into the safe editorial allowlist. Returns <c>null</c> if
    /// <paramref name="html"/> is <c>null</c>.
    /// </summary>
    string? Sanitize(string? html);

    /// <summary>
    /// Returns <c>true</c> only when <paramref name="html"/> contains non-whitespace readable
    /// text after stripping tags (e.g. rejects <c>&lt;p&gt;&lt;/p&gt;</c> or <c>&lt;br&gt;</c>).
    /// </summary>
    bool HasReadableText(string? html);
}
