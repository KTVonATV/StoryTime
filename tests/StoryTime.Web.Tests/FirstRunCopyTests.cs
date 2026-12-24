using FluentAssertions;

namespace StoryTime.Web.Tests;

public class FirstRunCopyTests
{
    [Fact]
    public void Memories_empty_state_is_human_and_one_tap()
    {
        var source = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Memories.razor"));
        source.Should().NotContain("promote claims from History");
        source.Should().NotContain("promote claims");
        source.Should().Contain("Talk with Aria");
        source.Should().Contain("/interview?start=true");
        source.Should().Contain("No stories yet");
    }

    [Fact]
    public void Home_empty_state_is_human_and_one_tap()
    {
        var source = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Home.razor"));
        source.Should().NotContain("promote claims");
        source.Should().Contain("Talk with Aria");
        source.Should().Contain("/interview?start=true");
        source.Should().Contain("No stories yet");
        source.Should().Contain("NavigateTo(\"/onboarding\")");
    }

    [Fact]
    public void People_empty_state_avoids_claims_jargon()
    {
        var source = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "People.razor"));
        source.Should().NotContain("promote person claims from History");
        source.Should().Contain("No one in the circle yet");
    }

    [Fact]
    public void Day_one_empty_states_avoid_promote_claims_jargon()
    {
        var beliefs = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Beliefs.razor"));
        beliefs.Should().NotContain("promote belief claims from History");
        beliefs.Should().Contain("talk with Aria");

        var narratives = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Narratives.razor"));
        narratives.Should().NotContain("Promote useful claims in History");
        narratives.Should().Contain("Record a few stories with Aria");

        var timeline = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Timeline.razor"));
        timeline.Should().NotContain("promote temporal claims from History");
        timeline.Should().NotContain("promote temporal claims");
        timeline.Should().Contain("talk with Aria");
    }

    [Fact]
    public void Onboarding_collects_name_family_and_topics_then_interview()
    {
        var source = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Onboarding.razor"));
        source.Should().Contain("@page \"/onboarding\"");
        source.Should().Contain("Whose stories are these?");
        source.Should().Contain("Who’s in the circle?");
        source.Should().Contain("What do you want to talk about first?");
        source.Should().Contain("Talk with Aria");
        source.Should().Contain("Skip for now");
        source.Should().Contain("CompleteFirstRunAsync");
        source.Should().Contain("SkipFirstRunAsync");
        // Skip must persist — never fake success when the API fails.
        source.Should().Contain("Could not save skip");
        source.Should().NotContain("?? new FirstRunCompleteResultDto");
        // Leave only when completed or already populated — not a blind !Needed → Home bounce.
        source.Should().Contain("status.Completed || status.Populated");
        source.Should().NotContain("Closes");
        source.Should().NotContain("Families invite");
    }

    [Fact]
    public void Register_and_login_enter_the_wizard()
    {
        var register = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Register.razor"));
        register.Should().Contain("NavigateTo(\"/onboarding\")");
        var login = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Login.razor"));
        login.Should().Contain("PostLoginPathAsync");
        login.Should().Contain("firstRun?.Needed == true");
        login.Should().Contain("return \"/onboarding\"");
        var interview = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        interview.Should().Contain("SeedTopics");
        interview.Should().Contain("FirstRunTopics.Parse");
        interview.Should().Contain("StartInterviewCore(AriaStoryMode.Interview)");
    }
}
