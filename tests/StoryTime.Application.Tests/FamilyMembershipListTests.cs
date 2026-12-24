using FluentAssertions;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;

namespace StoryTime.Application.Tests;

public class FamilyMembershipListTests
{
    [Fact]
    public void Collapse_Merges_Duplicate_Active_And_Leftover_Invites()
    {
        var familyId = Guid.NewGuid();
        var jordanId = "jordan-user";
        var elenaId = "elena-user";
        var caseyId = "casey-user";

        var owner = FamilyMembership.CreateOwner(familyId, jordanId);
        var elena = FamilyMembership.Invite(familyId, "elena@storytime.local", jordanId, FamilyMemberRole.Contributor, elenaId);
        elena.Accept(elenaId);
        var elenaDup = FamilyMembership.Invite(familyId, "elena@storytime.local", jordanId, FamilyMemberRole.Contributor, elenaId);
        elenaDup.Accept(elenaId);
        var casey = FamilyMembership.Invite(familyId, "viewer@storytime.local", jordanId, FamilyMemberRole.Viewer, caseyId);
        casey.Accept(caseyId);
        var jordanAsViewer = FamilyMembership.Invite(familyId, "jordan@storytime.local", jordanId, FamilyMemberRole.Viewer, jordanId);
        jordanAsViewer.Accept(jordanId);
        var leftoverViewerInvite = FamilyMembership.Invite(familyId, "viewer@storytime.local", jordanId, FamilyMemberRole.Viewer);
        var ghost = FamilyMembership.Invite(familyId, "qa-ghost@example.com", jordanId, FamilyMemberRole.Viewer);

        var collapsed = FamilyMembershipList.Collapse(
        [
            owner, elena, elenaDup, casey, jordanAsViewer, leftoverViewerInvite, ghost
        ]);

        collapsed.Should().HaveCount(4);
        collapsed.Should().ContainSingle(m => m.UserId == jordanId && m.Role == FamilyMemberRole.Owner);
        collapsed.Should().ContainSingle(m => m.UserId == elenaId && m.Status == FamilyMemberStatus.Active);
        collapsed.Should().ContainSingle(m => m.UserId == caseyId && m.Status == FamilyMemberStatus.Active);
        collapsed.Should().ContainSingle(m => m.InvitedEmail == "qa-ghost@example.com" && m.Status == FamilyMemberStatus.Invited);
    }
}
