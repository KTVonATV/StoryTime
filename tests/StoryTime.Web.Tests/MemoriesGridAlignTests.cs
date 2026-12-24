using FluentAssertions;

namespace StoryTime.Web.Tests;

public class MemoriesGridAlignTests
{
    [Fact]
    public void Memories_card_grid_aligns_cards_to_the_start_of_their_row()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var idx = css.IndexOf(".memory-cards {", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(-1);
        var rule = css[idx..css.IndexOf('}', idx)];
        rule.Should().Contain("display: grid");
        rule.Should().Contain("align-items: start");
    }
}
