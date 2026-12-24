using StoryTime.Application.DTOs;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Services;

public class HomeFeedService
{
    private readonly IArchiveRepository _archives;
    private readonly IMemoryRepository _memories;
    private readonly IFamilyMembershipRepository _memberships;
    private readonly IStoryShareRepository _shares;

    public HomeFeedService(
        IArchiveRepository archives,
        IMemoryRepository memories,
        IFamilyMembershipRepository memberships,
        IStoryShareRepository shares)
    {
        _archives = archives;
        _memories = memories;
        _memberships = memberships;
        _shares = shares;
    }

    public async Task<HomeFeedDto> GetAsync(string userId, string? email, CancellationToken ct = default)
    {
        var personal = await _archives.GetPersonalForOwnerAsync(userId, ct);
        var memories = personal is null
            ? []
            : await _memories.ListAsync(personal.Id, ct);

        var memberships = await _memberships.ListForUserAsync(userId, ct);
        var pendingEmail = string.IsNullOrWhiteSpace(email)
            ? []
            : await _memberships.ListPendingInvitesForEmailAsync(email, ct);

        var active = memberships
            .Where(m => m.Status == FamilyMemberStatus.Active)
            .GroupBy(m => m.FamilyArchiveId)
            .Select(g => g.OrderByDescending(m => RoleRank(m.Role)).First())
            .ToList();

        // Include invite-only rows for family list on home (accept prompt lives on Families).
        var familyRows = new List<FamilySummaryDto>();
        foreach (var m in active.Concat(pendingEmail.Where(p => p.Status == FamilyMemberStatus.Invited)))
        {
            var archive = await _archives.GetByIdAsync(m.FamilyArchiveId, ct);
            if (archive is null) continue;
            // #152: count active members only; pending invites are not members yet.
            var count = FamilyMembershipList.Collapse(await _memberships.ListForFamilyAsync(m.FamilyArchiveId, ct))
                .Count(x => x.Status == FamilyMemberStatus.Active);
            familyRows.Add(new FamilySummaryDto(archive.Id, archive.Name, m.Role.ToString(), count));
        }

        familyRows = familyRows
            .GroupBy(f => f.Id)
            .Select(g => g
                .OrderByDescending(f => RoleRank(Enum.TryParse<FamilyMemberRole>(f.Role, true, out var r) ? r : FamilyMemberRole.Viewer))
                .First())
            .OrderBy(f => f.Name)
            .ToList();

        var items = new List<HomeFeedItemDto>();
        foreach (var memory in memories)
        {
            items.Add(new HomeFeedItemDto(
                Kind: "Memory",
                Id: memory.Id,
                Title: memory.Title,
                Excerpt: Truncate(memory.Content),
                At: memory.CreatedAt,
                SourceLabel: "You",
                MemoryId: memory.Id));
        }

        foreach (var membership in active)
        {
            var archive = await _archives.GetByIdAsync(membership.FamilyArchiveId, ct);
            var shares = await _shares.ListForFamilyAsync(membership.FamilyArchiveId, ct);
            foreach (var share in shares)
            {
                // Don't duplicate the user's own memory if also shared into family in All view —
                // Shared tab still wants shares; Home merges with Kind discrimination.
                items.Add(new HomeFeedItemDto(
                    Kind: "Share",
                    Id: share.Id,
                    Title: share.TitleSnapshot ?? share.SourceEntityType,
                    Excerpt: share.ExcerptSnapshot,
                    At: share.SharedAt,
                    SourceLabel: archive?.Name,
                    FamilyArchiveId: share.TargetFamilyArchiveId,
                    MemoryId: string.Equals(share.SourceEntityType, "Memory", StringComparison.OrdinalIgnoreCase)
                        ? share.SourceEntityId
                        : null,
                    SharedByUserId: share.SharedByUserId));
            }
        }

        items = items
            .OrderByDescending(i => i.At)
            .Take(50)
            .ToList();

        var highest = active.Count == 0
            ? (FamilyMemberRole?)null
            : active.Select(m => m.Role).OrderByDescending(RoleRank).First();

        string? highestName = highest?.ToString();
        var canShare = active.Any(m => RoleRank(m.Role) >= RoleRank(FamilyMemberRole.Contributor));
        var canInviteContributors = active.Any(m => m.Role == FamilyMemberRole.Owner);
        var canInviteViewers = canInviteContributors;

        var preferShared = active.Count > 0
            && memories.Count < 3
            && highest is FamilyMemberRole.Contributor or FamilyMemberRole.Viewer;

        return new HomeFeedDto(
            items,
            memories.Count,
            active.Count > 0,
            preferShared,
            highestName,
            canShare,
            canInviteContributors,
            canInviteViewers,
            familyRows);
    }

    private static int RoleRank(FamilyMemberRole role) => role switch
    {
        FamilyMemberRole.Owner => 3,
        FamilyMemberRole.Contributor => 2,
        FamilyMemberRole.Viewer => 1,
        _ => 0
    };

    private static string? Truncate(string? text, int max = 220)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var t = text.Trim();
        return t.Length <= max ? t : t[..max].TrimEnd() + "…";
    }
}
