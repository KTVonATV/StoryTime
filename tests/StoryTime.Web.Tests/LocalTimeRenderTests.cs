using Bunit;
using FluentAssertions;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace StoryTime.Web.Tests;

/// <summary>
/// #64 review (note 12693): timestamps must be rendered by Blazor, so a new Value re-renders the
/// text. The browser zone is read once via JS interop and applied with TimeZoneInfo.
/// </summary>
public class LocalTimeRenderTests : BunitContext
{
    static readonly DateTimeOffset First = new(2001, 12, 6, 14, 0, 0, TimeSpan.Zero);
    static readonly DateTimeOffset Second = new(1998, 7, 4, 3, 30, 0, TimeSpan.Zero);

    BrowserTimeZone Zone => Services.GetRequiredService<BrowserTimeZone>();

    public LocalTimeRenderTests()
    {
        Services.AddScoped<BrowserTimeZone>();
    }

    [Fact]
    public void Before_the_zone_is_known_the_stored_wall_clock_is_shown_without_an_offset()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone"); // never completes
        var cut = Render<LocalTime>(p => p.Add(x => x.Value, First));

        cut.Find("time").TextContent.Should().Be(First.DateTime.ToString("g"));
        cut.Markup.Should().NotContain("+00:00");
    }

    [Fact]
    public void Once_the_browser_answers_the_time_is_shown_in_that_zone()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("America/Denver");
        var cut = Render<LocalTime>(p => p.Add(x => x.Value, First));

        cut.WaitForAssertion(() =>
            cut.Find("time").TextContent.Should().Be(
                TimeZoneInfo.ConvertTime(First, TimeZoneInfo.FindSystemTimeZoneById("America/Denver")).ToString("g")));
        // 14:00 UTC on 2001-12-06 is 07:00 in Denver (MST).
        cut.Find("time").TextContent.Should().Contain("7:00");
        cut.Find("time").GetAttribute("datetime").Should().Be(First.UtcDateTime.ToString("o"));
    }

    [Fact]
    public void A_new_Value_on_the_same_component_updates_the_shown_text()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("America/Denver");
        var cut = Render<LocalTime>(p => p.Add(x => x.Value, First));
        cut.WaitForAssertion(() => cut.Find("time").TextContent.Should().Contain("7:00"));
        var before = cut.Find("time").TextContent;

        // /media?id=A -> ?id=B reuses the same component instance with a new Value.
        cut.Render(p => p.Add(x => x.Value, Second));

        var denver = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var expected = TimeZoneInfo.ConvertTime(Second, denver).ToString("g");
        cut.Find("time").TextContent.Should().Be(expected).And.NotBe(before);
        cut.Find("time").GetAttribute("datetime").Should().Be(Second.UtcDateTime.ToString("o"));
    }

    [Fact]
    public void A_list_whose_rows_are_reordered_shows_each_rows_own_time()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("America/Denver");
        var denver = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        string Exp(DateTimeOffset d) => TimeZoneInfo.ConvertTime(d, denver).ToString("g");

        var cut = Render<TimeList>(p => p.Add(x => x.Items, new[] { First, Second }));
        cut.WaitForAssertion(() =>
            cut.FindAll("time").Select(t => t.TextContent).Should().Equal(Exp(First), Exp(Second)));

        // Sync/upload inserts a row at the top: existing rows move down, un-keyed.
        var third = new DateTimeOffset(2010, 1, 2, 18, 15, 0, TimeSpan.Zero);
        cut.Render(p => p.Add(x => x.Items, new[] { third, First, Second }));

        cut.FindAll("time").Select(t => t.TextContent).Should().Equal(Exp(third), Exp(First), Exp(Second));
    }

    [Fact]
    public void The_zone_is_requested_from_the_browser_only_once_per_circuit()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("America/Denver");
        var cut = Render<TimeList>(p => p.Add(x => x.Items, new[] { First, Second }));
        cut.WaitForAssertion(() => Zone.Zone.Should().NotBeNull());

        JSInterop.Invocations.Count(i => i.Identifier == "storytimeBrowserTimeZone").Should().Be(1);
    }

    [Fact]
    public void An_unknown_zone_id_keeps_the_fallback()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetResult("Not/AZone");
        var cut = Render<LocalTime>(p => p.Add(x => x.Value, First));

        cut.WaitForAssertion(() => JSInterop.Invocations.Should().NotBeEmpty());
        Zone.Zone.Should().BeNull();
        cut.Find("time").TextContent.Should().Be(First.DateTime.ToString("g"));
    }

    [Fact]
    public void Failed_interop_does_not_throw_and_keeps_the_fallback()
    {
        JSInterop.Setup<string?>("storytimeBrowserTimeZone").SetException(new InvalidOperationException("prerender"));
        var cut = Render<LocalTime>(p => p.Add(x => x.Value, First));

        cut.Find("time").TextContent.Should().Be(First.DateTime.ToString("g"));
    }
}

/// <summary>A tiny un-keyed list, like the /media rows.</summary>
public sealed class TimeList : Microsoft.AspNetCore.Components.ComponentBase
{
    [Microsoft.AspNetCore.Components.Parameter] public IReadOnlyList<DateTimeOffset> Items { get; set; } = [];

    protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder b)
    {
        b.OpenElement(0, "ul");
        foreach (var item in Items)
        {
            b.OpenElement(1, "li");
            b.OpenComponent<LocalTime>(2);
            b.AddComponentParameter(3, nameof(LocalTime.Value), item);
            b.CloseComponent();
            b.CloseElement();
        }
        b.CloseElement();
    }
}
