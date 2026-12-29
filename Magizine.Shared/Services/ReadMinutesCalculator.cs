using System.Text.RegularExpressions;

namespace Magizine.Shared.Services;

/// <summary>
/// Computes estimated reading time in whole minutes from sanitized story HTML.
/// Strips tags, counts whitespace-separated words, divides by 220 WPM, rounds to the
/// nearest whole minute with a minimum of 1, or returns <c>null</c> when no readable text exists.
/// </summary>
public static partial class ReadMinutesCalculator
{
    private const double WordsPerMinute = 220.0;

    [GeneratedRegex("<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    public static int? Calculate(string? htmlBody)
    {
        if (string.IsNullOrWhiteSpace(htmlBody))
        {
            return null;
        }

        var plain = HtmlTagRegex().Replace(htmlBody, " ");
        plain = WhitespaceRegex().Replace(plain, " ").Trim();
        if (plain.Length == 0)
        {
            return null;
        }

        var wordCount = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (wordCount == 0)
        {
            return null;
        }

        return Math.Max(1, (int)Math.Round(wordCount / WordsPerMinute, MidpointRounding.AwayFromZero));
    }
}
