using FluentAssertions;

namespace StoryTime.Web.Tests;

public class PageFlowMobileTests
{
    [Fact]
    public void Page_flow_stacks_full_width_on_mobile()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain("/* Stack related links so they stop wrapping into cramped");
        css.Should().Contain("min-height: 44px");
        var flowIdx = css.IndexOf(".page-flow {", StringComparison.Ordinal);
        flowIdx.Should().BeGreaterThan(0);
        var mobileFlow = css.IndexOf(
            ".page-flow {\n        display: grid;\n        grid-template-columns: 1fr;",
            StringComparison.Ordinal);
        mobileFlow.Should().BeGreaterThan(flowIdx);
        var preceding = css[Math.Max(0, mobileFlow - 120)..mobileFlow];
        preceding.Should().Contain("@media (max-width: 720px)");
    }
}
