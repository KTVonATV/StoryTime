using FluentAssertions;

namespace StoryTime.Web.Tests;

public class PwaOfflineStoryTests
{
    [Fact]
    public void Offline_fallback_page_exists_and_help_sets_online_expectations()
    {
        File.Exists(Path.Combine(WebContentRoot.Wwwroot, "offline.html")).Should().BeTrue();
        var offline = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "offline.html"));
        offline.Should().Contain("You’re offline");
        offline.Should().Contain("live connection");

        var help = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Help.razor"));
        help.Should().Contain("Can I use it offline after installing?");
        help.Should().Contain("live connection to the server");

        var sw = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "sw.js"));
        sw.Should().Contain("storytime-shell-v10");
        sw.Should().Contain("/offline.html");
    }
}
