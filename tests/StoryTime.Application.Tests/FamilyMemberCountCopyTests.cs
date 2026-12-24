using FluentAssertions;
using StoryTime.Application.Services;

namespace StoryTime.Application.Tests;

public class FamilyMemberCountCopyTests
{
    [Theory]
    [InlineData(3, 7, "3 members · 7 pending invites")]
    [InlineData(3, 0, "3 members")]
    [InlineData(1, 1, "1 member · 1 pending invite")]
    [InlineData(1, 0, "1 member")]
    [InlineData(0, 2, "0 members · 2 pending invites")]
    public void Formats_active_members_and_pending_invites_separately(int active, int pending, string expected) =>
        FamilyMemberCountCopy.Format(active, pending).Should().Be(expected);
}
