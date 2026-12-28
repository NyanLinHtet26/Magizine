using FluentAssertions;
using Magizine.Shared.Services;
using Xunit;

namespace Magizine.Tests.Security;

public sealed class StoryHtmlSanitizerTests
{
    private readonly StoryHtmlSanitizer _sut = new();

    [Fact]
    public void Sanitize_StripsSlashSeparatedEventHandlers()
    {
        var clean = _sut.Sanitize("<p/onclick=alert(1)>Hi</p>");

        clean.Should().NotContainEquivalentOf("onclick");
        clean.Should().NotContainEquivalentOf("alert");
        clean.Should().Contain("<p>Hi</p>");
    }

    [Fact]
    public void Sanitize_StripsUnquotedJavascriptHref()
    {
        var clean = _sut.Sanitize("<a href=javascript:alert(1)>Hi</a>");

        clean.Should().NotContainEquivalentOf("javascript:");
        clean.Should().NotContainEquivalentOf("alert");
        clean.Should().Contain("Hi");
    }

    [Fact]
    public void Sanitize_StripsEntityEncodedJavascriptHref()
    {
        var clean = _sut.Sanitize("<a href=\"&#106;avascript:alert(1)\">Click</a>");

        clean.Should().NotContainEquivalentOf("javascript");
        clean.Should().NotContainEquivalentOf("alert");
        clean.Should().Contain("Click");
    }

    [Fact]
    public void Sanitize_StripsScriptTagsCompletely()
    {
        var clean = _sut.Sanitize("<p>Lead</p><script>fetch('https://evil.test')</script><p>Tail</p>");

        clean.Should().NotContainEquivalentOf("<script");
        clean.Should().NotContainEquivalentOf("evil.test");
        clean.Should().Contain("<p>Lead</p>");
        clean.Should().Contain("<p>Tail</p>");
    }

    [Fact]
    public void Sanitize_ConvertsBoldToStrongAndUnwrapsSpan()
    {
        var clean = _sut.Sanitize("<span style=\"color:red\"><b>Hi</b></span>");

        clean.Should().NotContainEquivalentOf("<span");
        clean.Should().NotContainEquivalentOf("style=");
        clean.Should().Contain("<strong>Hi</strong>");
    }

    [Fact]
    public void Sanitize_PreservesSafeEditorialMarkupAndHttpsLinks()
    {
        const string input = "<h2>Heading</h2><p>Read <a href=\"https://example.com/story\">more</a>.</p><blockquote><p>Quote</p></blockquote><ul><li>Item</li></ul><hr>";
        var clean = _sut.Sanitize(input);

        clean.Should().Contain("<h2>Heading</h2>");
        clean.Should().Contain("href=\"https://example.com/story\"");
        clean.Should().Contain("<blockquote>");
        clean.Should().Contain("<li>Item</li>");
        clean.Should().Contain("<hr");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("<p><br></p>", false)]
    [InlineData("<script>alert(1)</script>", false)]
    [InlineData("<p>Readable story text.</p>", true)]
    public void HasReadableText_DetectsEmptyVsReadableHtml(string? html, bool expected)
    {
        _sut.HasReadableText(html).Should().Be(expected);
    }
}
