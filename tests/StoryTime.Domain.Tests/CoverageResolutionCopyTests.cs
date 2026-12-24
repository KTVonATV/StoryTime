using FluentAssertions;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class CoverageResolutionCopyTests
{
    [Theory]
    [InlineData("AutoCoverage", "Resolved automatically")]
    [InlineData("AutoInterview", "Resolved from an Aria interview")]
    [InlineData("AutoMemory", "Resolved from a saved memory")]
    [InlineData("AutoEvent", "Resolved from a life event")]
    [InlineData("AutoClaim", "Resolved from a reviewed fact")]
    [InlineData("Manual", "Marked resolved")]
    [InlineData(null, "Resolved")]
    [InlineData("", "Resolved")]
    [InlineData("AutoSomethingNew", "Resolved automatically")]
    [InlineData("InternalResolverId", "Resolved")]
    public void Resolver_ids_become_human_labels(string? kind, string expected) =>
        CoverageResolutionCopy.Label(kind).Should().Be(expected);
}
