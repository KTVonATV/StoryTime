using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// #154: Archive/Memories (cards, list, detail "Saved"/"Last updated") showed server-local time,
/// which is UTC in the container. They now render through LocalTime / BrowserTimeZone.
/// </summary>
public class ArchiveLocalTimeTests : BunitContext
{
    // 16:33 UTC on 12/09/2026 = 09:33 in Denver (MST, UTC-7), the time QA saved the story.
    static readonly DateTimeOffset SavedUtc = new(2026, 12, 9, 16, 33, 0, TimeSpan.Zero);

    public ArchiveLocalTimeTests() => Services.AddScoped<BrowserTimeZone>();

    static string Page(string name) =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", name));

    [Fact]
    public void Denver_browser_sees_the_saved_time_in_Denver_time()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("America/Denver");
        var cut = Render<LocalTime>(p => p.Add(x => x.Value, SavedUtc));

        cut.WaitForAssertion(() => cut.Find("time").TextContent.Should().Contain("9:33"));
        cut.Find("time").TextContent.Should().NotContain("16:33");
        cut.Find("time").TextContent.Should().Contain("12/09/2026 09:33");
    }

    [Fact]
    public void Media_capture_time_is_converted_for_a_Denver_browser_not_shown_raw()
    {
        // /media "Graduation day": stored 06/12/2001 14:00 UTC -> 08:00 MDT (UTC-6, daylight time).
        var captured = new DateTimeOffset(2001, 6, 12, 14, 0, 0, TimeSpan.Zero);
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("America/Denver");
        var cut = Render<LocalTime>(p => p.Add(x => x.Value, captured));

        cut.WaitForAssertion(() => cut.Find("time").TextContent.Should().Contain("8:00"));
        cut.Find("time").TextContent.Should().NotContain("14:00");

        // Same instant stored with a non-UTC offset still converts from the instant.
        var offsetStored = new DateTimeOffset(2001, 6, 12, 16, 0, 0, TimeSpan.FromHours(2));
        var cut2 = Render<LocalTime>(p => p.Add(x => x.Value, offsetStored));
        cut2.WaitForAssertion(() => cut2.Find("time").TextContent.Should().Contain("8:00"));
    }

    [Fact]
    public void Archive_and_Memories_render_timestamps_with_LocalTime()
    {
        var memories = Page("Memories.razor");
        memories.Should().NotContain("ToLocalTime()");
        memories.Split("<LocalTime Value=\"m.CreatedAt\" />").Length.Should().Be(3, "card view and list view");
        memories.Should().Contain("Saved <LocalTime Value=\"detail.CreatedAt\" />");
        memories.Should().Contain("Last updated <LocalTime Value=\"detail.UpdatedAt\" />");
    }

    [Fact]
    public void Media_rows_and_detail_use_LocalTime()
    {
        var media = Page("MediaPage.razor");
        media.Should().Contain("<LocalTime Value=\"rowAt\" />");
        media.Should().Contain("<LocalTime Value=\"detailAt\" />");
        media.Should().NotContain("ToLocalTime()");
    }

    [Theory]
    [InlineData("Home.razor")]
    [InlineData("FamilyFeed.razor")]
    public void Other_user_facing_pages_do_not_render_server_local_time(string page)
    {
        var razor = Page(page);
        razor.Should().NotContain("ToLocalTime()");
        razor.Should().NotContain("ReminderAt:g}");
        razor.Should().Contain("<LocalTime ");
    }

    [Fact]
    public void Coverage_reminder_uses_LocalTime_now_that_the_picker_converts_both_ways()
    {
        // #155: the picker converts with BrowserTimeZone (ReminderTime), so the saved reminder is
        // shown through LocalTime as well.
        var coverage = Page("Coverage.razor");
        coverage.Should().Contain("<LocalTime Value=\"remindAt\" />");
        coverage.Should().Contain("ReminderTime.ToInstant(");
        coverage.Should().NotContain("ToLocalTime()");
    }
}
