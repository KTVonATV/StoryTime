using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Web.Tests;

public class TimelineDisplayTests
{
    [Fact]
    public void WhenDetail_hides_label_that_only_repeats_year_heading()
    {
        var item = new TimelineItemDto(
            Guid.NewGuid(), "Event", "Graduated", "Done", "1995", 1995, null, [], []);
        TimelineDisplay.WhenDetail(item, 1995).Should().BeNull();
        TimelineDisplay.WhenDetail(item, 1996).Should().Be("1995");
        TimelineDisplay.WhenDetail(
            item with { WhenLabel = "June 1995" }, 1995).Should().Be("June 1995");
    }

    [Fact]
    public void Timeline_page_uses_WhenDetail_helper()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Timeline.razor"));
        razor.Should().Contain("TimelineDisplay.WhenDetail");
        razor.Should().NotContain("<div class=\"muted\">@item.WhenLabel</div>");
    }
}
