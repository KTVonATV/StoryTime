using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Application.DTOs;
using StoryTime.Application.Email;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Services;

public class FamilyService
{
    private readonly IArchiveRepository _archives;
    private readonly IFamilyMembershipRepository _memberships;
    private readonly IPersonRepository _people;
    private readonly IEmailSender _email;
    private readonly IEmailSettingsProvider _emailSettings;
    private readonly SiteOptions _site;
    private readonly ILogger<FamilyService> _logger;

    public FamilyService(
        IArchiveRepository archives,
        IFamilyMembershipRepository memberships,
        IPersonRepository people,
        IEmailSender email,
        IEmailSettingsProvider emailSettings,
        IOptions<SiteOptions> site,
        ILogger<FamilyService> logger)
    {
        _archives = archives;
        _memberships = memberships;
        _people = people;
        _email = email;
        _emailSettings = emailSettings;
        _site = site.Value;
        _logger = logger;
    }

    public async Task<FamilyDto> CreateAsync(string ownerUserId, CreateFamilyRequest request, CancellationToken ct = default)
    {
        var archive = Archive.Create(request.Name, ownerUserId, kind: ArchiveKind.Family);
        await _archives.AddAsync(archive, ct);
        await _memberships.AddAsync(FamilyMembership.CreateOwner(archive.Id, ownerUserId), ct);
        await _archives.SaveChangesAsync(ct);
        return new FamilyDto(archive.Id, archive.Name, FamilyMemberRole.Owner.ToString(), FamilyMemberStatus.Active.ToString(), 1,
            (await _memberships.ListForFamilyAsync(archive.Id, ct)).First().Id);
    }

    public async Task<IReadOnlyList<FamilyDto>> ListMineAsync(string userId, string? email, CancellationToken ct = default)
    {
        var memberships = await _memberships.ListForUserAsync(userId, ct);
        if (!string.IsNullOrWhiteSpace(email))
        {
            var pending = await _memberships.ListPendingInvitesForEmailAsync(email, ct);
            memberships = memberships.Concat(pending).GroupBy(m => m.Id).Select(g => g.First()).ToList();
        }

        // One card per family: prefer Active over Invited, then highest role (Owner < Contributor < Viewer by enum).
        var preferred = memberships
            .GroupBy(m => m.FamilyArchiveId)
            .Select(g => g
                .OrderBy(m => m.Status == FamilyMemberStatus.Active ? 0 : 1)
                .ThenBy(m => (int)m.Role)
                .First())
            .ToList();

        var result = new List<FamilyDto>();
        foreach (var m in preferred)
        {
            var archive = await _archives.GetByIdAsync(m.FamilyArchiveId, ct);
            if (archive is null) continue;
            var members = FamilyMembershipList.Collapse(await _memberships.ListForFamilyAsync(m.FamilyArchiveId, ct));
            result.Add(new FamilyDto(
                archive.Id,
                archive.Name,
                m.Role.ToString(),
                m.Status.ToString(),
                members.Count(x => x.Status == FamilyMemberStatus.Active),
                m.Id,
                members.Count(x => x.Status == FamilyMemberStatus.Invited)));
        }

        return result;
    }

    public async Task<FamilyMembershipDto> InviteAsync(
        string inviterUserId,
        Guid familyArchiveId,
        FamilyInviteRequest request,
        string? inviteeUserId = null,
        CancellationToken ct = default)
    {
        var membership = await _memberships.GetActiveAsync(familyArchiveId, inviterUserId, ct)
            ?? throw new UnauthorizedAccessException("Not an active family member.");
        if (membership.Role != FamilyMemberRole.Owner)
            throw new UnauthorizedAccessException("Only the family owner can invite.");

        if (!Enum.TryParse<FamilyMemberRole>(request.Role, true, out var role) || role == FamilyMemberRole.Owner)
            role = FamilyMemberRole.Contributor;

        if (role == FamilyMemberRole.Owner)
            throw new UnauthorizedAccessException("Cannot invite another Owner.");

        var email = request.Email.Trim().ToLowerInvariant();
        var members = await _memberships.ListForFamilyAsync(familyArchiveId, ct);
        if (members.Any(m =>
                m.Status == FamilyMemberStatus.Active
                && ((!string.IsNullOrWhiteSpace(inviteeUserId)
                        && string.Equals(m.UserId, inviteeUserId, StringComparison.Ordinal))
                    || string.Equals(m.InvitedEmail, email, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("That person is already a family member.");

        var pending = members.FirstOrDefault(m =>
            m.Status == FamilyMemberStatus.Invited
            && string.Equals(m.InvitedEmail, email, StringComparison.OrdinalIgnoreCase));
        // Inviting the same person again updates their role and sends the email again.
        // The list above is read-only, so load the invite again to be able to change it.
        var invite = pending is null ? null : await _memberships.GetByIdAsync(pending.Id, ct);
        if (invite is null)
        {
            invite = FamilyMembership.Invite(familyArchiveId, email, inviterUserId, role, inviteeUserId);
            await _memberships.AddAsync(invite, ct);
        }
        else
        {
            invite.ChangeRole(role);
        }
        await _memberships.SaveChangesAsync(ct);

        var archive = await _archives.GetByIdAsync(familyArchiveId, ct);
        var emailOptions = await _emailSettings.GetEffectiveAsync(ct);
        var siteName = emailOptions.ResolveFromName(_site.Name, _site.Domain);
        var inviteUrl = EmailComposer.FamilyInviteUrl(
            emailOptions.ResolvePublicWebUrl(_site.Domain),
            invite.Id);
        var sent = await _email.SendAsync(
            EmailComposer.FamilyInvite(
                invite.InvitedEmail ?? email,
                siteName,
                archive?.Name ?? "a family",
                role.ToString(),
                inviteUrl),
            ct);
        if (!sent)
        {
            _logger.LogWarning(
                "Family invite email was not delivered to {Email} for {Family}. The invite link is still in the API response.",
                invite.InvitedEmail,
                archive?.Name);
        }

        return ToDto(invite) with { InviteEmailSent = sent };
    }

    public async Task<FamilyMembershipDto?> AcceptInviteAsync(string userId, string email, AcceptInviteRequest request, CancellationToken ct = default)
    {
        var invite = await _memberships.GetByIdAsync(request.MembershipId, ct);
        if (invite is null || invite.Status != FamilyMemberStatus.Invited)
            return null;
        if (!string.Equals(invite.InvitedEmail, email.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Invite email does not match.");

        var existing = await _memberships.GetActiveAsync(invite.FamilyArchiveId, userId, ct);
        if (existing is not null)
        {
            _memberships.Remove(invite);
            await _memberships.SaveChangesAsync(ct);
            return ToDto(existing);
        }

        invite.Accept(userId);

        // Link person records in the inviter's personal archive when names match email local-part is too weak;
        // instead link people already tagged with this user, or create link when display name matches email prefix later.
        await TryLinkPersonOnAcceptAsync(invite, ct);

        await _memberships.SaveChangesAsync(ct);
        return ToDto(invite);
    }

    public async Task<bool> RemoveMemberAsync(string actorUserId, Guid familyArchiveId, Guid membershipId, CancellationToken ct = default)
    {
        var actor = await _memberships.GetActiveAsync(familyArchiveId, actorUserId, ct)
            ?? throw new UnauthorizedAccessException("Not an active family member.");
        if (actor.Role != FamilyMemberRole.Owner)
            throw new UnauthorizedAccessException("Only the family steward can remove members.");

        var target = await _memberships.GetByIdAsync(membershipId, ct);
        if (target is null || target.FamilyArchiveId != familyArchiveId)
            return false;

        if (target.Role == FamilyMemberRole.Owner)
            throw new InvalidOperationException("Cannot remove the family steward.");

        if (!string.IsNullOrWhiteSpace(target.UserId)
            && string.Equals(target.UserId, actorUserId, StringComparison.Ordinal))
            throw new InvalidOperationException("You cannot remove yourself.");

        _memberships.Remove(target);
        await _memberships.SaveChangesAsync(ct);
        return true;
    }

    public async Task<FamilyMembershipDto?> GetInviteAsync(Guid membershipId, ClaimsPrincipal caller, CancellationToken ct = default)
    {
        var invite = await _memberships.GetByIdAsync(membershipId, ct);
        if (invite is null || invite.Status != FamilyMemberStatus.Invited)
            return null;

        var callerId = caller.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? caller.FindFirst("sub")?.Value;
        var callerEmail = caller.FindFirst(ClaimTypes.Email)?.Value
            ?? caller.FindFirst("email")?.Value
            ?? string.Empty;
        var emailMatch = !string.IsNullOrWhiteSpace(invite.InvitedEmail)
            && string.Equals(invite.InvitedEmail, callerEmail.Trim(), StringComparison.OrdinalIgnoreCase);
        var inviterMatch = !string.IsNullOrWhiteSpace(callerId)
            && string.Equals(invite.InvitedByUserId, callerId, StringComparison.Ordinal);
        if (!emailMatch && !inviterMatch)
            throw new UnauthorizedAccessException("Not authorized to view this invite.");

        var archive = await _archives.GetByIdAsync(invite.FamilyArchiveId, ct);
        var dto = ToDto(invite);
        return dto with { DisplayName = archive?.Name, FamilyArchiveId = invite.FamilyArchiveId };
    }

    public async Task<IReadOnlyList<FamilyMembershipDto>> ListMembersAsync(Guid familyArchiveId, CancellationToken ct = default)
    {
        var members = FamilyMembershipList.Collapse(await _memberships.ListForFamilyAsync(familyArchiveId, ct));
        return members.Select(ToDto).ToList();
    }

    private async Task TryLinkPersonOnAcceptAsync(FamilyMembership invite, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(invite.InvitedByUserId) || string.IsNullOrWhiteSpace(invite.UserId))
            return;

        var inviterPersonal = await _archives.GetPersonalForOwnerAsync(invite.InvitedByUserId, ct);
        if (inviterPersonal is null) return;

        var people = await _people.ListAsync(inviterPersonal.Id, ct);
        var emailLocal = (invite.InvitedEmail ?? "").Split('@')[0].Replace('.', ' ').Replace('_', ' ');
        var matchId = people.FirstOrDefault(p =>
            string.IsNullOrWhiteSpace(p.LinkedUserId)
            && (p.DisplayName.Contains(emailLocal, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(p.GivenName) && emailLocal.Contains(p.GivenName, StringComparison.OrdinalIgnoreCase))))
            ?.Id;
        if (matchId is null) return;

        var match = await _people.GetByIdAsync(inviterPersonal.Id, matchId.Value, ct);
        match?.LinkUser(invite.UserId!);
        if (match is not null)
            await _people.SaveChangesAsync(ct);
    }

    private static FamilyMembershipDto ToDto(FamilyMembership m) =>
        new(m.Id,
            string.IsNullOrWhiteSpace(m.UserId) ? null : m.UserId,
            m.InvitedEmail,
            m.Role.ToString(),
            m.Status.ToString(),
            InvitePath: m.Status == FamilyMemberStatus.Invited ? $"/invite/{m.Id:D}" : null,
            FamilyArchiveId: m.FamilyArchiveId);
}

public class StoryShareService
{
    private readonly IStoryShareRepository _shares;
    private readonly IArchiveRepository _archives;
    private readonly IFamilyMembershipRepository _memberships;
    private readonly IMemoryRepository _memories;
    private readonly IConversationRepository _conversations;
    private readonly INarrativeRepository _narratives;
    private readonly IExtractedFactRepository _facts;
    private readonly IPersonRepository _people;
    private readonly ISystemSettingRepository _systemSettings;
    private readonly IUserSettingsRepository _userSettings;

    public StoryShareService(
        IStoryShareRepository shares,
        IArchiveRepository archives,
        IFamilyMembershipRepository memberships,
        IMemoryRepository memories,
        IConversationRepository conversations,
        INarrativeRepository narratives,
        IExtractedFactRepository facts,
        IPersonRepository people,
        ISystemSettingRepository systemSettings,
        IUserSettingsRepository userSettings)
    {
        _shares = shares;
        _archives = archives;
        _memberships = memberships;
        _memories = memories;
        _conversations = conversations;
        _narratives = narratives;
        _facts = facts;
        _people = people;
        _systemSettings = systemSettings;
        _userSettings = userSettings;
    }

    public async Task<IReadOnlyList<StoryShareDto>> ShareAsync(
        string userId,
        Guid personalArchiveId,
        CreateStoryShareRequest request,
        CancellationToken ct = default)
    {
        var personal = await _archives.GetByIdAsync(personalArchiveId, ct)
            ?? throw new InvalidOperationException("Archive not found.");
        if (personal.Kind != ArchiveKind.Personal || !string.Equals(personal.OwnerUserId, userId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Shares must originate from your personal archive.");

        var (title, excerpt) = await ResolveSnapshotAsync(personalArchiveId, request.SourceEntityType, request.SourceEntityId, ct);
        title = request.TitleOverride ?? title;
        excerpt = request.ExcerptOverride ?? excerpt;

        var created = new List<StoryShareDto>();
        foreach (var familyId in request.TargetFamilyArchiveIds.Distinct())
        {
            var membership = await _memberships.GetActiveAsync(familyId, userId, ct);
            if (membership is null || RoleRank(membership.Role) < 2)
                throw new UnauthorizedAccessException($"Cannot share into family {familyId}.");

            if (await _shares.ExistsAsync(personalArchiveId, request.SourceEntityType, request.SourceEntityId, familyId, ct))
                continue;

            var share = StoryShare.Create(
                personalArchiveId,
                request.SourceEntityType,
                request.SourceEntityId,
                familyId,
                userId,
                title,
                excerpt);
            await _shares.AddAsync(share, ct);
            created.Add(ToDto(share));
        }

        await _shares.SaveChangesAsync(ct);
        return created;
    }

    public async Task<IReadOnlyList<StoryShareDto>> ShareBulkAsync(
        string userId,
        Guid personalArchiveId,
        CreateBulkStoryShareRequest request,
        CancellationToken ct = default)
    {
        var created = new List<StoryShareDto>();
        foreach (var entityId in request.SourceEntityIds.Distinct())
        {
            var batch = await ShareAsync(userId, personalArchiveId,
                new CreateStoryShareRequest(request.SourceEntityType, entityId, request.TargetFamilyArchiveIds), ct);
            created.AddRange(batch);
        }
        return created;
    }

    public async Task<bool> UnshareAsync(
        string userId,
        Guid shareId,
        Guid? expectedSourceArchiveId = null,
        Guid? expectedTargetFamilyArchiveId = null,
        CancellationToken ct = default)
    {
        var share = await _shares.GetByIdAsync(shareId, ct);
        if (share is null) return false;

        if (expectedSourceArchiveId is Guid sourceId && share.SourceArchiveId != sourceId)
            return false;
        if (expectedTargetFamilyArchiveId is Guid familyId && share.TargetFamilyArchiveId != familyId)
            return false;

        var isAuthor = string.Equals(share.SharedByUserId, userId, StringComparison.Ordinal);
        var membership = await _memberships.GetActiveAsync(share.TargetFamilyArchiveId, userId, ct);
        var isOwner = membership?.Role == FamilyMemberRole.Owner;
        if (!isAuthor && !isOwner)
            throw new UnauthorizedAccessException("Only the sharer or a family owner can unshare.");

        _shares.Remove(share);
        await _shares.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<StoryShareDto>> GetFeedAsync(Guid familyArchiveId, CancellationToken ct = default)
    {
        var shares = await _shares.ListForFamilyAsync(familyArchiveId, ct);
        return shares.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<StoryShareDto>> ListOutgoingAsync(Guid personalArchiveId, CancellationToken ct = default)
    {
        var shares = await _shares.ListForSourceAsync(personalArchiveId, ct);
        return shares.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<ShareSuggestionDto>> SuggestSharesAsync(
        string userId,
        Guid personalArchiveId,
        IReadOnlyList<Guid>? mentionedPersonIds,
        CancellationToken ct = default)
    {
        var suggestSetting = await _systemSettings.GetByKeyAsync("Sharing.AiSuggestEnabled", ct);
        if (suggestSetting is not null && string.Equals(suggestSetting.ValueJson, "false", StringComparison.OrdinalIgnoreCase))
            return [];

        var userSettings = await _userSettings.GetByUserIdAsync(userId, ct);
        if (userSettings is not null && !userSettings.AiShareSuggestionsEnabled)
            return [];

        var people = await _people.ListAsync(personalArchiveId, ct);
        var linkedPeople = people.Where(p => !string.IsNullOrWhiteSpace(p.LinkedUserId)).ToList();
        // Prefer linked people named on the story. If the story only tagged unlinked
        // people (common for "Dad"), fall back to archive-wide linked co-members so
        // Interview still gets a Share with family? prompt after wrap.
        IEnumerable<Person> suggestionPeople = linkedPeople;
        if (mentionedPersonIds is { Count: > 0 })
        {
            var mentionedLinked = linkedPeople.Where(p => mentionedPersonIds.Contains(p.Id)).ToList();
            if (mentionedLinked.Count > 0)
                suggestionPeople = mentionedLinked;
        }

        var linkedUserIds = suggestionPeople
            .Select(p => p.LinkedUserId!)
            .Distinct(StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

        if (linkedUserIds.Count == 0)
            return [];

        var myMemberships = (await _memberships.ListForUserAsync(userId, ct))
            .Where(m => m.Status == FamilyMemberStatus.Active)
            .ToList();

        var suggestions = new List<ShareSuggestionDto>();
        var seenFamilies = new HashSet<Guid>();
        foreach (var mine in myMemberships)
        {
            // One suggestion per family: duplicate active membership rows for the same family
            // (FamilyMemberships has no unique index on family + user) must not list it twice (#56).
            if (!seenFamilies.Add(mine.FamilyArchiveId)) continue;

            var familyMembers = await _memberships.ListForFamilyAsync(mine.FamilyArchiveId, ct);
            var coMembers = familyMembers
                .Where(m => m.Status == FamilyMemberStatus.Active && linkedUserIds.Contains(m.UserId))
                .ToList();
            if (coMembers.Count == 0) continue;

            var archive = await _archives.GetByIdAsync(mine.FamilyArchiveId, ct);
            if (archive is null) continue;

            var matchedNames = people
                .Where(p => p.LinkedUserId is not null && coMembers.Any(m => m.UserId == p.LinkedUserId))
                .Select(p => p.DisplayName)
                .Distinct()
                .ToList();

            suggestions.Add(new ShareSuggestionDto(archive.Id, archive.Name, matchedNames));
        }

        return suggestions;
    }

    private async Task<(string? Title, string? Excerpt)> ResolveSnapshotAsync(
        Guid archiveId,
        string entityType,
        Guid entityId,
        CancellationToken ct)
    {
        switch (entityType.Trim().ToLowerInvariant())
        {
            case "memory":
                var memory = await _memories.GetByIdAsync(archiveId, entityId, ct);
                return (memory?.Title, Truncate(memory?.Content));
            case "conversation":
                var conversation = await _conversations.GetByIdAsync(archiveId, entityId, ct);
                return (conversation?.Title, Truncate(conversation?.Transcript));
            case "narrative":
                var narrative = await _narratives.GetByIdAsync(archiveId, entityId, ct);
                return (narrative?.Title, Truncate(narrative?.Content));
            case "extractedfact":
            case "fact":
                var fact = await _facts.GetByIdAsync(archiveId, entityId, ct);
                return ("Extracted fact", Truncate(fact?.Statement));
            default:
                return (null, null);
        }
    }

    private static string? Truncate(string? text, int max = 400)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var trimmed = text.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max] + "…";
    }

    private static int RoleRank(FamilyMemberRole role) => role switch
    {
        FamilyMemberRole.Owner => 3,
        FamilyMemberRole.Contributor => 2,
        FamilyMemberRole.Viewer => 1,
        _ => 0
    };

    private static StoryShareDto ToDto(StoryShare s) =>
        new(s.Id, s.SourceArchiveId, s.SourceEntityType, s.SourceEntityId, s.TargetFamilyArchiveId,
            s.SharedByUserId, s.SharedAt, s.TitleSnapshot, s.ExcerptSnapshot);
}

public class AdminSettingsService
{
    private readonly ISystemSettingRepository _settings;

    public AdminSettingsService(ISystemSettingRepository settings) => _settings = settings;

    public async Task<IReadOnlyList<SystemSettingDto>> ListAsync(CancellationToken ct = default)
    {
        var list = await _settings.ListAsync(ct);
        return list.Select(s => new SystemSettingDto(
            s.Key,
            RedactSettingValue(s.Key, s.ValueJson),
            s.UpdatedAt)).ToList();
    }

    public async Task<IReadOnlyList<SystemSettingDto>> UpsertAsync(
        string userId,
        UpsertSystemSettingsRequest request,
        CancellationToken ct = default)
    {
        foreach (var (key, value) in request.Settings)
        {
            if (IsSecretSetting(key) && string.IsNullOrWhiteSpace(Unquote(value)))
                continue;

            var existing = await _settings.GetByKeyAsync(key, ct);
            if (existing is null)
                await _settings.AddAsync(SystemSetting.Create(key, value, userId), ct);
            else
                existing.SetValue(value, userId);
        }

        await _settings.SaveChangesAsync(ct);
        return await ListAsync(ct);
    }

    private static string Unquote(string valueJson)
    {
        var trimmed = valueJson?.Trim() ?? "";
        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
            return trimmed.Trim('"');
        return trimmed;
    }

    internal static bool IsSecretSetting(string key) =>
        key.Equals(EmailSettingKeys.Password, StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("ApiKey", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(".Password", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("WorkerKey", StringComparison.OrdinalIgnoreCase);

    internal static string RedactSettingValue(string key, string valueJson) =>
        IsSecretSetting(key) ? "\"\"" : valueJson;
}
