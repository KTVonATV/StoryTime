using FluentAssertions;

namespace StoryTime.Web.Tests;

public class ArchiveTerminologyTests
{
    [Fact]
    public void User_facing_copy_prefers_Archive_over_Memories_for_the_story_browser()
    {
        var home = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Home.razor"));
        home.Should().Contain("saves to your Archive");
        home.Should().Contain("Save to Archive");
        home.Should().NotContain("saves to Memories");
        home.Should().NotContain("Save to Memories");

        var interview = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        interview.Should().Contain("saves to your Archive");
        interview.Should().NotContain("saves to Memories");
        interview.Should().Contain("It’s in your Archive now");
        interview.Should().Contain(">Open in Archive</button>");
        interview.Should().Contain("Recording saved to your Archive");
        interview.Should().Contain("Open in Archive instead.");
        interview.Should().NotContain("It’s in Memories now");
        interview.Should().NotContain(">Open in Memories</button>");
        interview.Should().NotContain("Recording saved to Memories");
        interview.Should().NotContain("Open in Memories instead.");

        var families = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Families.razor"));
        families.Should().Contain("from your Archive");
        families.Should().NotContain("from Memories");

        var search = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Search.razor"));
        search.Should().Contain("from your Archive");
        search.Should().NotContain("from Memories");

        var demo = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Demo.razor"));
        demo.Should().Contain("<h2>Archive</h2>");
        demo.Should().NotContain("<h2>Memories</h2>");

        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));
        layout.Should().Contain(">Archive</a>");
        layout.Should().NotContain(">Memories</a>");

        var narratives = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Narratives.razor"));
        narratives.Should().Contain("<h2>Drafts</h2>");
        narratives.Should().NotContain("<h2>Library</h2>");

        var help = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Help.razor"));
        help.Should().Contain("What do Archive, Life, and Library mean?");
    }
}
