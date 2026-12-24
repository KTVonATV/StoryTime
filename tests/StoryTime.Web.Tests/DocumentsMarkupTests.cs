using FluentAssertions;

namespace StoryTime.Web.Tests;

public class DocumentsMarkupTests
{
    [Fact]
    public void Documents_list_does_not_render_raw_storage_uris()
    {
        var path = Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Documents.razor");
        var source = File.ReadAllText(path);
        source.Should().NotContain("<div class=\"muted\">@d.StorageUri</div>");
        source.Should().Contain("SafeUri.ForBrowserHref(d.StorageUri)");
        source.Should().Contain("Open original");
        source.Should().Contain("Linked original on file");
        source.Should().Contain("rel=\"noopener noreferrer\"");
        source.Should().Contain("Storage URI");
        source.Should().Contain("@bind=\"storageUri\"");
    }
}
