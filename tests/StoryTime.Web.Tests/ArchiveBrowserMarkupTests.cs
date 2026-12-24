using FluentAssertions;

namespace StoryTime.Web.Tests;

public class ArchiveBrowserMarkupTests
{
    [Fact]
    public void Memories_page_is_archive_browser_without_claims_jargon()
    {
        var path = Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Memories.razor");
        var source = File.ReadAllText(path);
        source.Should().Contain("Title=\"Archive\"");
        source.Should().Contain("@page \"/memories/{MemoryId:guid}\"");
        source.Should().Contain("Cards");
        source.Should().Contain("List");
        source.Should().Contain("Filter by decade");
        source.Should().Contain("Filter by person");
        source.Should().Contain("Filter by place");
        source.Should().Contain("Record with Aria");
        source.Should().Contain("Your archive is waiting for the first story");
        source.Should().Contain("<audio");
        source.Should().Contain("Transcript");
        source.Should().Contain("Last updated");
        source.Should().Contain("Photos");
        source.Should().Contain("/memories/{id:D}");
        source.Should().Contain("GetMediaContentDataUrlAsync");
        // #159: photo thumbs only from the authenticated data URL, no relative /api fallback.
        source.Should().Contain("MediaDisplayUrl.ForBrowserImgSrc(data)");
        source.Should().NotContain("MediaDisplayUrl.ContentPath");
        source.Should().Contain("SafeUri.ForBrowserHref");
        source.Should().NotContain("att.ThumbnailUrl ?? att.Url");
        source.Should().NotContain("promote claims", "empty state must avoid History claims jargon");
        source.Should().NotContain("Promote claims");
    }

    [Fact]
    public void Sidebar_labels_archive_entry()
    {
        var path = Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor");
        var source = File.ReadAllText(path);
        source.Should().Contain(">Archive</a>");
        source.Should().Contain("href=\"/memories\"");
        source.Should().Contain("StartsWith(\"/memories/\"");
    }
}
