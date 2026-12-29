using FluentAssertions;
using Magizine.Shared.Security;
using Xunit;

namespace Magizine.Tests.Security;

public sealed class DevelopmentCorsOriginsTests
{
    [Fact]
    public void Expand_Production_ReturnsConfiguredOriginsOnly()
    {
        var origins = new[] { "https://localhost:3001" };
        DevelopmentCorsOrigins.Expand(origins, isDevelopment: false).Should().Equal(origins);
    }

    [Fact]
    public void Expand_Development_AddsLoopbackAliasForLocalhostDesk()
    {
        var expanded = DevelopmentCorsOrigins.Expand(["https://localhost:3001"], isDevelopment: true);

        expanded.Should().Contain("https://localhost:3001");
        expanded.Should().Contain("https://127.0.0.1:3001");
    }

    [Fact]
    public void Expand_Development_LeavesPublicHostUnchanged()
    {
        var expanded = DevelopmentCorsOrigins.Expand(["https://desk.room252.com"], isDevelopment: true);
        expanded.Should().Equal("https://desk.room252.com");
    }
}
