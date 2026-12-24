using FluentAssertions;

namespace StoryTime.Web.Tests;

public class CoverageMediaCopyTests
{
    static string Page(string name) =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", name));

    [Fact]
    public void Coverage_recently_resolved_shows_a_human_label_not_the_resolver_id()
    {
        var coverage = Page("Coverage.razor");
        coverage.Should().Contain("CoverageResolutionCopy.Label(gap.ResolutionKind)");
        coverage.Should().NotContain("@(gap.ResolutionKind ?? \"Resolved\")");
    }

    [Fact]
    public void Media_page_drops_provider_connected_line_and_external_id_field()
    {
        var media = Page("MediaPage.razor");
        media.Should().NotContain("Provider connected:");
        media.Should().NotContain("External id <input");
        media.Should().NotContain("@bind=\"externalId\"");
        // Import still works: the URL is the reference key.
        media.Should().Contain("new ImportMediaRequest(reference, importTitle, reference, null)");
    }

    [Fact]
    public void Media_timestamps_use_the_local_time_component()
    {
        var media = Page("MediaPage.razor");
        media.Should().NotContain("· @m.CapturedAt ·");
        media.Should().NotContain("<span> · @focusedMedia.CapturedAt</span>");
        media.Should().Contain("<LocalTime Value=\"rowAt\" />");
        media.Should().Contain("<LocalTime Value=\"detailAt\" />");

        var local = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Shared", "LocalTime.razor"));
        local.Should().Contain("@Zone.Format(Value)");
        local.Should().Contain("Zone.EnsureAsync(Js)");

        // Blazor owns the text: no script may rewrite rendered <time> nodes (reviewer note 12693).
        var app = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "App.razor"));
        app.Should().Contain("window.storytimeBrowserTimeZone");
        app.Should().NotContain("storytimeLocalizeTimes");
        app.Should().NotContain("data-local-time");
        app.Should().NotContain("textContent = d.toLocale");
    }
}
