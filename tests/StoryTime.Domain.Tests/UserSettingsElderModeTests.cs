using FluentAssertions;
using StoryTime.Domain.Entities;

namespace StoryTime.Domain.Tests;

public class UserSettingsElderModeTests
{
    [Fact]
    public void CreateDefault_accessibility_defaults()
    {
        var s = UserSettings.CreateDefault("user-1");
        s.ElderModeEnabled.Should().BeFalse();
        s.CaptionsEnabled.Should().BeTrue();
        s.ReadAloudEnabled.Should().BeTrue();
        s.CognitiveSupportDefault.Should().BeFalse();
    }

    [Fact]
    public void Update_persists_elder_captions_and_read_aloud()
    {
        var s = UserSettings.CreateDefault("user-1");
        s.Update("Spine", "nova", true, true, false, true, false, true);
        s.DefaultInterviewPass.Should().Be("Spine");
        s.CognitiveSupportDefault.Should().BeTrue();
        s.ElderModeEnabled.Should().BeTrue();
        s.CaptionsEnabled.Should().BeFalse();
        s.ReadAloudEnabled.Should().BeTrue();
        s.AiShareSuggestionsEnabled.Should().BeFalse();
    }
}
