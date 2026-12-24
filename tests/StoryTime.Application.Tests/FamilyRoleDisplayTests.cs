using FluentAssertions;
using StoryTime.Application.Services;
using StoryTime.Domain.Enums;

namespace StoryTime.Application.Tests;

public class FamilyRoleDisplayTests
{
    [Theory]
    [InlineData("Owner", "Steward")]
    [InlineData("owner", "Steward")]
    [InlineData("Contributor", "Contributor")]
    [InlineData("Viewer", "Viewer")]
    [InlineData(null, "Member")]
    [InlineData("", "Member")]
    public void Label_Maps_Owner_To_Steward(string? role, string expected)
    {
        FamilyRoleDisplay.Label(role).Should().Be(expected);
    }

    [Fact]
    public void Label_Enum_Owner_Is_Steward()
    {
        FamilyRoleDisplay.Label(FamilyMemberRole.Owner).Should().Be("Steward");
    }
}
