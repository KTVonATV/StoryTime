using StoryTime.Domain.Entities;

namespace StoryTime.Domain.Repositories;

public interface IArchiveRepository
{
    Task<Archive?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Archive>> ListForOwnerAsync(string ownerUserId, CancellationToken ct = default);
    Task<IReadOnlyList<Archive>> ListAccessibleAsync(string userId, CancellationToken ct = default);
    Task<Archive?> GetPersonalForOwnerAsync(string ownerUserId, CancellationToken ct = default);
    Task AddAsync(Archive archive, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IFamilyMembershipRepository
{
    Task<FamilyMembership?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<FamilyMembership?> GetActiveAsync(Guid familyArchiveId, string userId, CancellationToken ct = default);
    Task<IReadOnlyList<FamilyMembership>> ListForUserAsync(string userId, CancellationToken ct = default);
    Task<IReadOnlyList<FamilyMembership>> ListForFamilyAsync(Guid familyArchiveId, CancellationToken ct = default);
    Task<IReadOnlyList<FamilyMembership>> ListPendingInvitesForEmailAsync(string email, CancellationToken ct = default);
    Task AddAsync(FamilyMembership membership, CancellationToken ct = default);
    void Remove(FamilyMembership membership);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IStoryShareRepository
{
    Task<StoryShare?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<StoryShare>> ListForFamilyAsync(Guid familyArchiveId, CancellationToken ct = default);
    Task<IReadOnlyList<StoryShare>> ListForSourceAsync(Guid sourceArchiveId, CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid sourceArchiveId, string sourceEntityType, Guid sourceEntityId, Guid targetFamilyArchiveId, CancellationToken ct = default);
    Task AddAsync(StoryShare share, CancellationToken ct = default);
    void Remove(StoryShare share);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IUserSettingsRepository
{
    Task<UserSettings?> GetByUserIdAsync(string userId, CancellationToken ct = default);
    Task AddAsync(UserSettings settings, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface ISystemSettingRepository
{
    Task<SystemSetting?> GetByKeyAsync(string key, CancellationToken ct = default);
    Task<IReadOnlyList<SystemSetting>> ListAsync(CancellationToken ct = default);
    Task AddAsync(SystemSetting setting, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IPersonRepository
{
    Task<Person?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Person>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<Person>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default);
    Task<Person?> FindByNameAsync(Guid archiveId, string name, CancellationToken ct = default);
    Task AddAsync(Person person, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IRelationshipRepository
{
    Task<Relationship?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Relationship>> ListForPersonAsync(Guid archiveId, Guid personId, CancellationToken ct = default);
    Task<IReadOnlyList<Relationship>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(Relationship relationship, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IPlaceRepository
{
    Task<Place?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Place>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<Place>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default);
    Task<Place?> FindByNameAsync(Guid archiveId, string name, CancellationToken ct = default);
    Task AddAsync(Place place, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IOrganizationRepository
{
    Task<Organization?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Organization>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(Organization organization, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface ILifeEventRepository
{
    Task<LifeEvent?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<LifeEvent>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<LifeEvent>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default);
    Task<IReadOnlyList<LifeEvent>> ListAnchorsAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<LifeEvent>> ListByYearAsync(Guid archiveId, int year, CancellationToken ct = default);
    Task<IReadOnlyList<LifeEvent>> TimelineAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(LifeEvent lifeEvent, CancellationToken ct = default);
    void Remove(LifeEvent lifeEvent);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IBeliefRepository
{
    Task<Belief?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Belief>> ListCurrentAsync(Guid archiveId, CancellationToken ct = default);
    /// <summary>Every version, including superseded ones.</summary>
    Task<IReadOnlyList<Belief>> ListAllAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<Belief>> SearchCurrentAsync(Guid archiveId, string query, int take, CancellationToken ct = default);
    Task<IReadOnlyList<Belief>> ListByTopicAsync(Guid archiveId, string topic, CancellationToken ct = default);
    Task AddAsync(Belief belief, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IGoalRepository
{
    Task<Goal?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Goal>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(Goal goal, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IMemoryRepository
{
    Task<Memory?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<Memory?> FindBySourceConversationIdAsync(Guid archiveId, Guid conversationId, CancellationToken ct = default);
    Task<IReadOnlyList<Memory>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<Memory>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default);
    Task AddAsync(Memory memory, CancellationToken ct = default);
    void Remove(Memory memory);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IConversationRepository
{
    Task<Conversation?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Conversation>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<Conversation>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default);
    Task AddAsync(Conversation conversation, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IMediaAssetRepository
{
    Task<MediaAsset?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<MediaAsset?> GetByExternalIdAsync(Guid archiveId, string externalId, CancellationToken ct = default);
    Task<IReadOnlyList<MediaAsset>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<MediaAsset>> ListUnusedForInterviewsAsync(Guid archiveId, int take, CancellationToken ct = default);
    Task AddAsync(MediaAsset asset, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IKnowledgeGapRepository
{
    Task<KnowledgeGap?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<KnowledgeGap>> ListOpenAsync(Guid archiveId, CancellationToken ct = default);
    /// <summary>Open and resolved.</summary>
    Task<IReadOnlyList<KnowledgeGap>> ListAllAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<KnowledgeGap>> ListResolvedAsync(Guid archiveId, int take = 20, CancellationToken ct = default);
    Task<IReadOnlyList<KnowledgeGap>> ListDueRemindersAsync(Guid archiveId, DateTimeOffset now, CancellationToken ct = default);
    Task AddAsync(KnowledgeGap gap, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IEvidenceRepository
{
    Task<IReadOnlyList<Evidence>> ListForTargetAsync(Guid archiveId, string targetType, Guid targetId, CancellationToken ct = default);
    Task<IReadOnlyList<Evidence>> ListByArchiveAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(Evidence evidence, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface INarrativeRepository
{
    Task<Narrative?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Narrative>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<Narrative>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default);
    Task AddAsync(Narrative narrative, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IExtractedFactRepository
{
    Task<ExtractedFact?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<ExtractedFact>> ListForConversationAsync(Guid archiveId, Guid conversationId, CancellationToken ct = default);
    Task<IReadOnlyList<ExtractedFact>> ListByArchiveAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(ExtractedFact fact, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IDocumentAssetRepository
{
    Task<DocumentAsset?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<DocumentAsset>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(DocumentAsset document, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface ICoverageSnapshotRepository
{
    Task<CoverageSnapshot?> GetLatestAsync(Guid archiveId, CancellationToken ct = default);
    Task<IReadOnlyList<CoverageSnapshot>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(CoverageSnapshot snapshot, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IPhotoLibraryConnectionRepository
{
    Task<PhotoLibraryConnection?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default);
    Task<PhotoLibraryConnection?> GetByProviderAsync(Guid archiveId, StoryTime.Domain.Enums.MediaProviderKind provider, CancellationToken ct = default);
    Task<IReadOnlyList<PhotoLibraryConnection>> ListAsync(Guid archiveId, CancellationToken ct = default);
    Task AddAsync(PhotoLibraryConnection connection, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
