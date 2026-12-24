namespace StoryTime.Application.Services;

/// <summary>
/// Family card count text (#152). Active members and pending invites are shown separately,
/// e.g. "3 members · 7 pending invites", so invites don't read as people who can see shared stories.
/// With no pending invites it is just "3 members".
/// </summary>
public static class FamilyMemberCountCopy
{
    public static string Format(int activeMembers, int pendingInvites)
    {
        var members = activeMembers == 1 ? "1 member" : $"{activeMembers} members";
        if (pendingInvites <= 0) return members;
        var invites = pendingInvites == 1 ? "1 pending invite" : $"{pendingInvites} pending invites";
        return $"{members} · {invites}";
    }
}
