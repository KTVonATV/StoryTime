using FluentAssertions;

namespace StoryTime.Web.Tests;

public class FamilyCardCountMarkupTests
{
    [Fact]
    public void Families_card_uses_the_split_member_count_copy()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Families.razor"));
        razor.Should().Contain("FamilyMemberCountCopy.Format(f.MemberCount, f.PendingInviteCount)");
        razor.Should().NotContain("@f.MemberCount members");
    }
}
