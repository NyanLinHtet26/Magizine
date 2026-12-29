using FluentAssertions;
using Magizine.Shared.Services;
using Xunit;

namespace Magizine.Tests.Features.Article;

public sealed class ReadMinutesCalculatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<p></p><br/><hr/>")]
    public void Calculate_ReturnsNull_WhenBodyHasNoReadableText(string? body)
    {
        ReadMinutesCalculator.Calculate(body).Should().BeNull();
    }

    [Fact]
    public void Calculate_ReturnsMinimumOneMinute_ForShortStory()
    {
        ReadMinutesCalculator.Calculate("<p>A brief morning note beside the basin.</p>")
            .Should().Be(1);
    }

    [Fact]
    public void Calculate_ComputesExpectedMinutes_At220WordsPerMinute()
    {
        var body440Words = "<p>" + string.Join(' ', Enumerable.Repeat("word", 440)) + "</p>";
        ReadMinutesCalculator.Calculate(body440Words).Should().Be(2);

        var body660Words = "<p>" + string.Join(' ', Enumerable.Repeat("story", 660)) + "</p>";
        ReadMinutesCalculator.Calculate(body660Words).Should().Be(3);
    }
}
