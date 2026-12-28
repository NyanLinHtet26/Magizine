using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Ganss.Xss;

namespace Magizine.Shared.Services;

/// <summary>
/// Thread-safe server-side HTML sanitizer backed by <c>Ganss.Xss.HtmlSanitizer</c> (AngleSharp DOM).
/// Matches the frontend editorial allowlist: <c>p, br, h2, h3, h4, strong, em, i, u, a, blockquote, ul, ol, li, hr</c>.
/// Converts pasted <c>&lt;b&gt;</c> tags into <c>&lt;strong&gt;</c>, allows only safe <c>href</c>
/// attributes (<c>https</c>, <c>http</c>, <c>mailto</c>), and strips all inline styles, classes,
/// and <c>on*</c> event handlers.
/// </summary>
public sealed partial class StoryHtmlSanitizer : IStoryHtmlSanitizer
{
    private static readonly string[] AllowedTags =
    [
        "p", "br", "h2", "h3", "h4",
        "strong", "em", "i", "u", "a",
        "blockquote", "ul", "ol", "li", "hr"
    ];

    private static readonly string[] AllowedAttributes = ["href"];

    private static readonly string[] AllowedSchemes = ["https", "http", "mailto"];

    public string? Sanitize(string? html)
    {
        if (html is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var sanitizer = CreateSanitizer();
        return sanitizer.Sanitize(html).Trim();
    }

    public bool HasReadableText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return false;
        }

        var cleaned = Sanitize(html) ?? string.Empty;
        var textOnly = HtmlTagRegex().Replace(cleaned, " ");
        var decoded = WebUtility.HtmlDecode(textOnly).Replace('\u00A0', ' ');
        return !string.IsNullOrWhiteSpace(decoded);
    }

    private static HtmlSanitizer CreateSanitizer()
    {
        var options = new HtmlSanitizerOptions
        {
            AllowedTags = new HashSet<string>(AllowedTags, StringComparer.OrdinalIgnoreCase),
            AllowedAttributes = new HashSet<string>(AllowedAttributes, StringComparer.OrdinalIgnoreCase),
            AllowedSchemes = new HashSet<string>(AllowedSchemes, StringComparer.OrdinalIgnoreCase),
            AllowedCssProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            AllowedAtRules = new HashSet<AngleSharp.Css.Dom.CssRuleType>(),
            UriAttributes = new HashSet<string>(["href"], StringComparer.OrdinalIgnoreCase)
        };

        // Temporarily allow <b> so PostProcessNode can convert it to <strong> without dropping content.
        options.AllowedTags.Add("b");

        var sanitizer = new HtmlSanitizer(options)
        {
            KeepChildNodes = true
        };

        // Strip dangerous block elements completely including their text children.
        sanitizer.RemovingTag += (_, args) =>
        {
            if (args.Tag.NodeName.Equals("SCRIPT", StringComparison.OrdinalIgnoreCase) ||
                args.Tag.NodeName.Equals("STYLE", StringComparison.OrdinalIgnoreCase) ||
                args.Tag.NodeName.Equals("IFRAME", StringComparison.OrdinalIgnoreCase) ||
                args.Tag.NodeName.Equals("OBJECT", StringComparison.OrdinalIgnoreCase) ||
                args.Tag.NodeName.Equals("EMBED", StringComparison.OrdinalIgnoreCase) ||
                args.Tag.NodeName.Equals("NOSCRIPT", StringComparison.OrdinalIgnoreCase))
            {
                args.Tag.InnerHtml = string.Empty;
            }
        };

        sanitizer.PostProcessNode += (_, args) =>
        {
            if (args.Node is IElement element)
            {
                // Convert <b> to <strong> so pasted bold formatting survives.
                if (element.NodeName.Equals("B", StringComparison.OrdinalIgnoreCase))
                {
                    var strong = args.Document.CreateElement("strong");
                    while (element.FirstChild is not null)
                    {
                        strong.AppendChild(element.FirstChild);
                    }
                    args.ReplacementNodes.Add(strong);
                    return;
                }

                // Only <a> may carry an href attribute.
                if (!element.NodeName.Equals("A", StringComparison.OrdinalIgnoreCase) &&
                    element.HasAttribute("href"))
                {
                    element.RemoveAttribute("href");
                }
            }
        };

        return sanitizer;
    }

    [GeneratedRegex("<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex HtmlTagRegex();
}
