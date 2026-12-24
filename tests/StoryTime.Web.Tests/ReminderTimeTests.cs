using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>#155: the Coverage reminder picker must convert browser-zone wall-clock time both ways.</summary>
public class ReminderTimeTests : BunitContext
{
    static readonly TimeZoneInfo Denver = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");

    public ReminderTimeTests() => Services.AddScoped<BrowserTimeZone>();

    static string Coverage() =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Coverage.razor"));

    [Fact]
    public void Nine_AM_in_Denver_is_stored_as_1600Z_not_0900Z()
    {
        var instant = ReminderTime.ToInstant(new DateTime(2026, 12, 15, 9, 0, 0), Denver);

        instant.Should().Be(new DateTimeOffset(2026, 12, 15, 16, 0, 0, TimeSpan.Zero));
        instant.Offset.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Summer_time_uses_the_daylight_offset()
    {
        ReminderTime.ToInstant(new DateTime(2026, 7, 1, 9, 0, 0), Denver)
            .Should().Be(new DateTimeOffset(2026, 7, 1, 15, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Spring_forward_gap_moves_to_the_first_valid_time()
    {
        // 2026-03-08 02:30 does not exist in Denver (02:00 -> 03:00).
        ReminderTime.ToInstant(new DateTime(2026, 3, 8, 2, 30, 0), Denver)
            .Should().Be(new DateTimeOffset(2026, 3, 8, 9, 30, 0, TimeSpan.Zero)); // 03:30 MDT
    }

    [Fact]
    public void Fall_back_ambiguous_time_uses_the_first_occurrence()
    {
        // 2026-11-01 01:30 happens twice in Denver; the first is MDT (UTC-6).
        ReminderTime.ToInstant(new DateTime(2026, 11, 1, 1, 30, 0), Denver)
            .Should().Be(new DateTimeOffset(2026, 11, 1, 7, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Default_pick_is_a_week_out_in_the_browser_zone()
    {
        var now = new DateTimeOffset(2026, 12, 9, 16, 33, 40, TimeSpan.Zero); // 09:33 in Denver
        var pick = ReminderTime.DefaultPick(now, Denver);

        pick.Should().Be(new DateTime(2026, 12, 16, 9, 33, 0));
        // The default round-trips to exactly the instant it represents.
        ReminderTime.ToInstant(pick, Denver).Should().Be(new DateTimeOffset(2026, 12, 16, 16, 33, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Unknown_zone_keeps_the_previous_server_local_behaviour()
    {
        var picked = new DateTime(2026, 12, 15, 9, 0, 0);
        ReminderTime.ToInstant(picked, null)
            .Should().Be(new DateTimeOffset(DateTime.SpecifyKind(picked, DateTimeKind.Local)));
    }

    [Fact]
    public void Picked_time_is_shown_back_unchanged_and_fires_at_that_instant()
    {
        // The whole loop: pick 9:00 AM in Denver -> stored instant -> LocalTime shows 9:00 AM Denver.
        var instant = ReminderTime.ToInstant(new DateTime(2026, 12, 15, 9, 0, 0), Denver);
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("America/Denver");

        var cut = Render<LocalTime>(p => p.Add(x => x.Value, instant));

        cut.WaitForAssertion(() => cut.Find("time").TextContent.Should().Contain("12/15/2026 09:00"));
        cut.Find("time").TextContent.Should().NotContain("02:00");
        // The scheduler compares the stored UTC instant with UtcNow, so it fires at 9:00 Denver.
        instant.UtcDateTime.Should().Be(new DateTime(2026, 12, 15, 16, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Coverage_page_uses_the_helpers_and_shows_the_reminder_through_LocalTime()
    {
        var razor = Coverage();
        razor.Should().Contain("ReminderTime.ToInstant(reminderLocal, Zone.Zone)");
        razor.Should().Contain("ReminderTime.DefaultPick(DateTimeOffset.UtcNow, Zone.Zone)");
        razor.Should().Contain("<LocalTime Value=\"remindAt\" />");
        razor.Should().NotContain("DateTimeKind.Local");
        razor.Should().NotContain("DateTime.Now");
        razor.Should().NotContain("ReminderAt:g}");
    }
}
