using System.Text.Json.Serialization;

namespace StoryTime.Application.DTOs;

public record ArchiveDto(Guid Id, string Name, string? SubjectDisplayName, DateTimeOffset CreatedAt, string Kind = "Personal", string? TimeZoneId = null);
public record CreateArchiveRequest(string Name, string? SubjectDisplayName);
public record UpdateArchiveSettingsRequest(string? Name = null, string? SubjectDisplayName = null, string? TimeZoneId = null);

public record PersonDto(
    Guid Id,
    string DisplayName,
    string? GivenName,
    string? FamilyName,
    string? Nickname,
    bool IsSubject,
    string? Biography,
    string? BirthLabel,
    string? DeathLabel,
    string? Notes = null);

public record CreatePersonRequest(
    string DisplayName,
    string? GivenName = null,
    string? FamilyName = null,
    string? Nickname = null,
    string? Biography = null,
    string? Notes = null,
    bool IsSubject = false);

public record UpdatePersonRequest(
    string DisplayName,
    string? GivenName = null,
    string? FamilyName = null,
    string? Nickname = null,
    string? Biography = null,
    string? Notes = null);

public record RelationshipDto(
    Guid Id,
    Guid FromPersonId,
    Guid ToPersonId,
    string Type,
    string? Label);

public record CreateRelationshipRequest(
    Guid FromPersonId,
    Guid ToPersonId,
    string Type,
    string? Label = null);

public record PlaceDto(Guid Id, string Name, string? Locality, string? Region, string? Country, double? Latitude, double? Longitude);
public record CreatePlaceRequest(string Name, string? Locality = null, string? Region = null, string? Country = null);

public record OrganizationDto(Guid Id, string Name, string? Kind, string? Description);
public record CreateOrganizationRequest(string Name, string? Kind = null, string? Description = null);

public record LifeEventDto(
    Guid Id,
    string Title,
    string? Summary,
    string WhenLabel,
    string? Category,
    int Significance,
    Guid? PlaceId,
    IReadOnlyList<Guid> ParticipantIds);

public record CreateLifeEventRequest(
    string Title,
    string? Summary = null,
    int? Year = null,
    int? Month = null,
    int? Day = null,
    string? Category = null,
    int? Significance = null,
    Guid? PlaceId = null,
    IReadOnlyList<Guid>? ParticipantIds = null,
    IReadOnlyList<Guid>? MediaAssetIds = null);

public record UpdateLifeEventRequest(
    string Title,
    string? Summary = null,
    int? Year = null,
    int? Month = null,
    int? Day = null,
    string? Category = null,
    int? Significance = null);

public record BeliefDto(Guid Id, string Topic, string Statement, int Version, bool IsCurrent, double Confidence, string AssertedLabel);
public record CreateBeliefRequest(string Topic, string Statement, double Confidence = 0.8, int? Year = null);
public record EvolveBeliefRequest(string NewStatement, double Confidence = 0.8, int? Year = null);

public record GoalDto(Guid Id, string Title, string? Description, string Status);
public record CreateGoalRequest(string Title, string? Description = null);
public record UpdateGoalRequest(string Title, string? Description = null, string Status = "Active");

public record MemoryDto(
    Guid Id,
    string Title,
    string Content,
    string? EmotionalTone,
    string? PeriodLabel,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt = default,
    IReadOnlyList<Guid>? PersonIds = null,
    IReadOnlyList<string>? PersonNames = null,
    Guid? PlaceId = null,
    string? PlaceName = null,
    int? Decade = null,
    IReadOnlyList<string>? Topics = null,
    IReadOnlyList<string>? MediaTypes = null,
    bool HasAudio = false,
    bool HasTranscript = false,
    Guid? RelatedEventId = null,
    Guid? SourceConversationId = null);

public record CreateMemoryRequest(
    string Title,
    string Content,
    string? EmotionalTone = null,
    int? Year = null,
    IReadOnlyList<Guid>? PersonIds = null,
    Guid? RelatedEventId = null,
    Guid? SourceConversationId = null);

public record UpdateMemoryRequest(
    string Title,
    IReadOnlyList<Guid>? PersonIds = null,
    IReadOnlyList<string>? AddPersonNames = null,
    int? Year = null,
    string? EmotionalTone = null,
    string? Content = null);

/// <summary>#58 — suggested title/tags; owner must Accept / Edit / Dismiss.</summary>
public record MemoryTagSuggestionDto(
    string Kind,
    string Label,
    Guid? LinkedEntityId = null,
    bool AlreadyLinked = false);

public record MemoryDuplicateCandidateDto(
    Guid OtherMemoryId,
    string Title,
    string Snippet,
    double Similarity,
    IReadOnlyList<string> Conflicts);

public record MemorySuggestionsDto(
    Guid MemoryId,
    string CurrentTitle,
    string? SuggestedTitle,
    bool TitleLooksGeneric,
    IReadOnlyList<MemoryTagSuggestionDto> Tags,
    bool AiDraftAvailable,
    string? AiNote,
    IReadOnlyList<MemoryDuplicateCandidateDto> Duplicates,
    /// <summary>AI was not asked for these suggestions, but the owner can ask for it.</summary>
    bool AiOffered = false);

public record AcceptMemorySuggestionsRequest(
    string? Title = null,
    IReadOnlyList<string>? ThemeTags = null,
    IReadOnlyList<string>? AddPersonNames = null,
    int? Year = null,
    bool Dismiss = false);

public record MergeMemoriesRequest(
    Guid PrimaryMemoryId,
    Guid SecondaryMemoryId,
    bool IncludeSecondaryContent = true,
    bool MergePeople = true,
    bool PreferPrimaryPeriod = true,
    string? CombinedTitle = null);

public record MergeMemoriesResultDto(
    MemoryDto Primary,
    Guid MergedAwayMemoryId,
    IReadOnlyList<string> Notes);
public record SaveSessionStoryRequest(bool Force = false);
public record SavedStoryPersonDto(string Name, Guid? PersonId = null);
public record SavedStoryDto(
    Guid MemoryId,
    Guid ConversationId,
    string Title,
    string Content,
    IReadOnlyList<SavedStoryPersonDto> People,
    string? PeriodLabel,
    IReadOnlyList<string> TopicTags,
    bool WasWorthSaving);
public record SaveSessionStoryResult(bool Saved, bool WasWorthSaving, SavedStoryDto? Story);

public record MemoryPersonChipDto(Guid Id, string DisplayName);

public record MemoryAttachmentDto(Guid Id, string Kind, string? Title, string? Url, string? ThumbnailUrl);

public record MemoryDetailDto(
    Guid Id,
    string Title,
    string Content,
    string? EmotionalTone,
    string? PeriodLabel,
    string? PlaceName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<MemoryPersonChipDto> People,
    IReadOnlyList<MemoryAttachmentDto> Attachments,
    string? Transcript,
    string? AudioUrl,
    IReadOnlyList<string> Topics,
    IReadOnlyList<string> MediaTypes,
    Guid? RelatedEventId,
    Guid? SourceConversationId,
    IReadOnlyList<MemoryRecordingDto>? Recordings = null);

/// <summary>An imported audio file that can be played from its memory.</summary>
/// <summary>A deleted story that can be restored until <paramref name="ScheduledFor"/>.</summary>
public record DeletedStoryDto(Guid Id, string Title, DateTimeOffset ScheduledFor);
public record MemoryRecordingDto(Guid Id, string FileName);
public record ConversationDto(
    Guid Id,
    string Title,
    string Status,
    string Pass,
    bool CognitiveSupportEnabled,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? Summary,
    IReadOnlyList<ConversationTurnDto> Turns,
    Guid? PromptingMediaAssetId = null,
    IReadOnlyList<string>? SeedTopics = null);

public record ConversationTurnDto(int Sequence, string Role, string Content, DateTimeOffset CreatedAt, Guid? MediaAssetId = null);
public record CreateConversationRequest(
    string Title,
    Guid? MediaAssetId = null,
    Guid? KnowledgeGapId = null,
    string Pass = "Seed",
    bool CognitiveSupportEnabled = false,
    /// <summary>Legacy request alias; prefer <see cref="CognitiveSupportEnabled"/>.</summary>
    bool CognitiveSupport = false,
    IReadOnlyList<string>? SeedTopics = null)
{
    public bool ResolveCognitiveSupport() => CognitiveSupportEnabled || CognitiveSupport;
}
public record AddTurnRequest(string Role, string Content);
public record NextInterviewQuestionDto(string? Question);
public record CompleteConversationRequest(string? Summary);

public record MediaAssetDto(
    Guid Id,
    string Provider,
    string ExternalId,
    string? Title,
    string? ThumbnailUrl,
    string? OriginalUrl,
    DateTimeOffset? CapturedAt,
    bool UsedInInterview,
    string? LocationLabel = null,
    string? Description = null,
    IReadOnlyList<Guid>? TaggedPersonIds = null);

public record PhotoInferencePersonSuggestionDto(
    string SuggestedName,
    Guid? MatchedPersonId,
    string? MatchedDisplayName,
    double Confidence,
    string MatchKind,
    string? Note);

public record PhotoInferencePlaceSuggestionDto(
    string SuggestedLabel,
    Guid? MatchedPlaceId,
    string? MatchedName,
    double Confidence,
    string MatchKind,
    string? Note);

public record PhotoInferenceDateSuggestionDto(
    string? SuggestedLabel,
    int? Year,
    int? Month,
    int? Day,
    double Confidence,
    string Source,
    string? Note);

public record PhotoInferenceDto(
    Guid MediaAssetId,
    bool VisionAvailable,
    string ProviderName,
    string? VisionNote,
    string? SceneSummary,
    PhotoInferenceDateSuggestionDto? Date,
    PhotoInferencePlaceSuggestionDto? Place,
    IReadOnlyList<PhotoInferencePersonSuggestionDto> People,
    IReadOnlyList<string> InterviewPrompts,
    string? MetadataLocationLabel,
    DateTimeOffset? MetadataCapturedAt);

public record AcceptPhotoInferenceRequest(
    Guid MediaAssetId,
    bool AcceptDate = false,
    int? Year = null,
    int? Month = null,
    int? Day = null,
    bool AcceptPlace = false,
    string? PlaceLabel = null,
    Guid? ExistingPlaceId = null,
    bool CreatePlace = false,
    IReadOnlyList<Guid>? LinkPersonIds = null,
    IReadOnlyList<string>? CreatePersonNames = null);

public record KnowledgeGapDto(
    Guid Id,
    string Topic,
    string Description,
    string Priority,
    string? SuggestedQuestion,
    int? RelatedYear,
    bool IsResolved,
    bool IsDeferred = false,
    DateTimeOffset? ReminderAt = null,
    bool ReminderDue = false,
    string? ResolutionKind = null,
    string? ResolutionNote = null,
    string? InterviewPath = null,
    string? OpeningPrompt = null);

public record CoverageQueueDto(
    KnowledgeGapDto? Next,
    IReadOnlyList<KnowledgeGapDto> Active,
    IReadOnlyList<KnowledgeGapDto> Later,
    IReadOnlyList<KnowledgeGapDto> DueReminders,
    IReadOnlyList<KnowledgeGapDto> RecentlyResolved,
    string? Celebration,
    IReadOnlyList<string> SuggestedStages);

public record DeferGapRequest(bool Deferred = true);

public record ScheduleGapReminderRequest(DateTimeOffset ReminderAt);

public record GapInterviewStartDto(
    Guid GapId,
    string InterviewPath,
    string OpeningPrompt,
    string Topic);

public record EvidenceDto(Guid Id, string TargetEntityType, Guid TargetEntityId, string SourceType, string Excerpt, double Confidence);

public record NarrativeDto(Guid Id, string Kind, string Title, string Content, string Status, string? Audience);
public record GenerateNarrativeRequest(string Kind, string Title, string? Audience = null, string? Focus = null);

public record SearchRequest(
    string Query,
    int Take = 20,
    string? Scope = null,
    string? EntityType = null,
    int? Decade = null);

public record SearchHitDto(
    string EntityType,
    Guid EntityId,
    string Title,
    string Snippet,
    double Score,
    int? Decade = null,
    Guid? FamilyArchiveId = null,
    string? FamilyName = null,
    DateTimeOffset? At = null);

public record AskArchiveRequest(string Question, int Take = 8);
public record AskArchiveCitationDto(string EntityType, Guid EntityId, string Title, string Snippet);
public record AskArchiveResponseDto(
    string Answer,
    IReadOnlyList<AskArchiveCitationDto> Citations,
    bool Found,
    IReadOnlyList<string>? Suggestions = null);

public record CoverageDto(
    double OverallCoverageScore,
    int PeopleCount,
    int EventsCount,
    int MemoriesCount,
    int BeliefsCount,
    int ConversationsCount,
    int OpenGapsCount,
    IReadOnlyDictionary<string, double> DecadeCoverage,
    IReadOnlyDictionary<string, double> DomainCoverage);

/// <summary>#55 — ranked next prompts for missing decades / thin topics.</summary>
public record CoveragePromptItemDto(
    Guid GapId,
    string Kind,
    string Label,
    string Description,
    string NextPrompt,
    double CoverageScore,
    string? InterviewPath);

public record CoveragePromptsDto(
    IReadOnlyList<CoveragePromptItemDto> MissingDecades,
    IReadOnlyList<CoveragePromptItemDto> ThinTopics,
    bool EvenlyCovered,
    string? Note,
    int ResolvedThisRefresh = 0);

public record CuriosityResultDto(
    CoverageDto Coverage,
    IReadOnlyList<KnowledgeGapDto> NewGaps,
    IReadOnlyList<string> SuggestedInterviewQuestions,
    IReadOnlyList<ExtractedFactDto> Facts,
    IReadOnlyList<ShareSuggestionDto>? ShareSuggestions = null);

public record ExtractedFactDto(
    Guid Id,
    string FactType,
    string Statement,
    double Confidence,
    bool IsResolved,
    bool IsContradiction,
    string ReviewStatus,
    Guid ConversationId,
    string? ReviewNotes = null,
    string? ResolvedEntityType = null,
    Guid? ResolvedEntityId = null,
    Guid? ContradictsEntityId = null);

public record ReviewFactRequest(string Action, string? Notes = null);

public record DocumentAssetDto(
    Guid Id,
    string Title,
    string Kind,
    string? Description,
    string? StorageUri,
    Guid? RelatedEventId,
    Guid? RelatedPersonId);

public record CreateDocumentRequest(
    string Title,
    string? Kind = null,
    string? Description = null,
    string? StorageUri = null,
    Guid? RelatedEventId = null,
    Guid? RelatedPersonId = null);

public record AuthFeaturesDto(
    bool GoogleEnabled,
    bool RequireTwoFactor,
    string SiteName = global::StoryTime.Application.SiteBrand.DefaultName,
    string? SiteDomain = null,
    string Tagline = global::StoryTime.Application.SiteBrand.DefaultTagline,
    bool AiRequiresSubscription = false);

public record AuthRegisterRequest(
    string Username,
    string FirstName,
    string LastName,
    string Email,
    string Phone,
    string Password);
public record AuthLoginRequest(string Email, string Password, bool RememberMe = false);
public record AuthResponse(
    string Token,
    string Email,
    string DisplayName,
    Guid? DefaultArchiveId,
    bool RequiresTwoFactor = false,
    bool RequiresTwoFactorSetup = false,
    IReadOnlyList<string>? Roles = null,
    bool TwoFactorEnabled = false,
    bool RequiresEmailConfirmation = false,
    string? EmailConfirmationToken = null,
    // Set while the account waits to be deleted: the token can then only restore the account.
    DateTimeOffset? DeletionScheduledFor = null);

/// <summary>Sent with every refused request while the account waits to be deleted. Holds the deletion time.</summary>
public static class AccountDeletionHeader
{
    public const string Name = "X-Account-Deletion";
}

/// <summary>Accounts with a password confirm with it; Google-only accounts type their email instead.</summary>
public record DeleteAccountRequest(string? Password = null, string? Email = null);
public record AccountDeletionStatusDto(DateTimeOffset? ScheduledFor, bool HasPassword);

public record ConfirmEmailRequest(string Email, string Token);
public record ResendConfirmationRequest(string Email);
public record ResendConfirmationResponse(string Message, string? ConfirmationToken = null);
public record ForgotPasswordRequest(string Email);
public record ForgotPasswordResponse(string Message, string? ResetToken = null);
public record ResetPasswordRequest(string Email, string Token, string NewPassword);
public record ExternalExchangeRequest(string Code);
public record TwoFactorVerifyRequest(string Code, bool RememberMe = false);
public record TwoFactorSetupResponse(string SharedKey, string AuthenticatorUri, IReadOnlyList<string> RecoveryCodes);
public record TwoFactorConfirmRequest(string Code);
public record TwoFactorBeginSetupRequest(string? CurrentPassword = null, string? Code = null);
public record TwoFactorRecoveryRequest(string RecoveryCode, bool RememberMe = false);

public record UserSettingsDto(
    string? DefaultInterviewPass,
    string? TtsVoice,
    bool CognitiveSupportDefault,
    bool EmailNotificationsEnabled,
    bool AiShareSuggestionsEnabled,
    bool TwoFactorEnabled,
    bool HasGoogleLogin,
    string DisplayName,
    string Email,
    bool ElderModeEnabled = false,
    bool CaptionsEnabled = true,
    bool ReadAloudEnabled = true);

public record UpdateUserSettingsRequest(
    string? DisplayName = null,
    string? DefaultInterviewPass = null,
    string? TtsVoice = null,
    bool? CognitiveSupportDefault = null,
    bool? EmailNotificationsEnabled = null,
    bool? AiShareSuggestionsEnabled = null,
    bool? ElderModeEnabled = null,
    bool? CaptionsEnabled = null,
    bool? ReadAloudEnabled = null);

public record SystemSettingDto(string Key, string ValueJson, DateTimeOffset UpdatedAt);
public record UpsertSystemSettingsRequest(IReadOnlyDictionary<string, string> Settings);
public record AdminUserDto(
    string Id,
    string Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    Guid? DefaultArchiveId,
    bool EmailConfirmed = false,
    bool AiSubscribed = false,
    DateTimeOffset? AiTrialEndsAt = null);
public record UpdateAiSubscriptionRequest(bool Subscribed);
public record UpdateUserRolesRequest(IReadOnlyList<string> Roles);

/// <summary>MemberCount is active members only; PendingInviteCount is collapsed invites not yet accepted (#152).</summary>
public record FamilyDto(Guid Id, string Name, string Role, string Status, int MemberCount, Guid MembershipId, int PendingInviteCount = 0);
public record CreateFamilyRequest(string Name);
public record FamilyInviteRequest(string Email, string Role = "Contributor");
public record FamilyMembershipDto(
    Guid Id,
    string? UserId,
    string? Email,
    string Role,
    string Status,
    string? DisplayName = null,
    string? InvitePath = null,
    Guid? FamilyArchiveId = null,
    bool InviteEmailSent = false);
public record AcceptInviteRequest(Guid MembershipId);

public record CreateStoryShareRequest(
    string SourceEntityType,
    Guid SourceEntityId,
    IReadOnlyList<Guid> TargetFamilyArchiveIds,
    string? TitleOverride = null,
    string? ExcerptOverride = null);

public record FamilySafeSummaryRequest(
    string SourceEntityType,
    Guid SourceEntityId);

public record SensitiveFlagDto(string Code, string Label, string? Snippet = null);

/// <summary>#56 — AI family-safe share draft; owner edits before anything posts.</summary>
public record FamilySafeSummaryDto(
    string SourceEntityType,
    Guid SourceEntityId,
    string? Title,
    string OriginalExcerpt,
    string? SuggestedSummary,
    bool AiDraftAvailable,
    string? AiNote,
    IReadOnlyList<SensitiveFlagDto> Flags,
    bool AiSharingEnabled);

public record CreateBulkStoryShareRequest(
    string SourceEntityType,
    IReadOnlyList<Guid> SourceEntityIds,
    IReadOnlyList<Guid> TargetFamilyArchiveIds);

public record StoryShareDto(
    Guid Id,
    Guid SourceArchiveId,
    string SourceEntityType,
    Guid SourceEntityId,
    Guid TargetFamilyArchiveId,
    string SharedByUserId,
    DateTimeOffset SharedAt,
    string? TitleSnapshot,
    string? ExcerptSnapshot,
    string? SharedByDisplayName = null);

public record AdminHealthDto(
    string ApiStatus,
    string DatabaseStatus,
    string AiProvider,
    string AiStatus,
    string? AiDetail = null,
    string? EmailStatus = null,
    string? EmailDetail = null,
    string? InterviewProvider = null,
    string? InterviewStatus = null,
    string? InterviewDetail = null);

public static class AiAccessStatus
{
    /// <summary>This site does not limit AI, or the account is an admin.</summary>
    public const string Unlimited = "unlimited";
    public const string Trial = "trial";
    public const string Subscribed = "subscribed";
    public const string Ended = "ended";
}

public record AiAccessDto(bool Allowed, string Status, DateTimeOffset? TrialEndsAt = null);

public record InterviewLlmPublicDto(
    string Provider,
    string DisplayName,
    bool IsCloud,
    string? ConsentCopy = null);

public record InterviewLlmWorkerDto(
    string Provider,
    string DisplayName,
    bool IsCloud,
    string BaseUrl,
    string ChatModel,
    string ApiKey);

public record AdminEmailTestRequest(string? To = null);

public record ShareSuggestionDto(Guid FamilyArchiveId, string FamilyName, IReadOnlyList<string> MatchedPeople);
public record ShareSuggestionsRequest(IReadOnlyList<Guid>? MentionedPersonIds = null);
public record GoogleStubLoginRequest(string Email, string ProviderKey, string? DisplayName = null);
public record GoogleStubLinkRequest(string ProviderKey);

public record TimelineItemDto(
    Guid Id,
    string Kind,
    string Title,
    string? Summary,
    string WhenLabel,
    int? SortYear,
    Guid? PlaceId = null,
    IReadOnlyList<Guid>? ParticipantIds = null,
    IReadOnlyList<Guid>? MediaAssetIds = null);

public record PhotoInterviewPlanDto(
    Guid? MediaAssetId,
    string? ThumbnailUrl,
    string? PhotoTitle,
    IReadOnlyList<string> Questions,
    string Rationale,
    string? Provider = null,
    string? OriginalUrl = null,
    int RemainingUnused = 0,
    bool PoolExhausted = false);

public record ImportMediaRequest(string ExternalId, string? Title = null, string? Url = null, DateTimeOffset? CapturedAt = null, string? Provider = null, string? Description = null, string? LocationLabel = null);

public record PhotoLibraryDto(
    string Provider,
    bool Enabled,
    bool Connected,
    string? BaseUrl,
    string? DisplayHint,
    DateTimeOffset? LastTestedAt,
    bool? LastTestOk,
    string? StatusNote,
    bool DeploymentAvailable,
    string? LimitNote);

public record ConnectImmichRequest(string BaseUrl, string ApiKey);
public record ConnectLocalLibraryRequest(string? RootPath = null);
public record SetPromptingMediaRequest(Guid? MediaAssetId);
public record GooglePickerStartResponse(string? AuthorizationUrl, string? PickerUri, string? SessionId, string? Message);
public record GooglePickerImportResponse(IReadOnlyList<MediaAssetDto> Items, bool MediaItemsSet, string? Message);

public record SynthesizeSpeechRequest(string Text, string? Voice = null);

public record LiveKitConnectionDto(
    bool Enabled,
    string Url,
    string Token,
    string RoomName,
    string AgentName);

public record LiveKitTokenRequest(
    Guid ConversationId,
    string Pass = "Seed");


public record HomeFeedItemDto(
    string Kind,
    Guid Id,
    string Title,
    string? Excerpt,
    DateTimeOffset At,
    string? SourceLabel = null,
    Guid? FamilyArchiveId = null,
    Guid? MemoryId = null,
    string? SharedByUserId = null,
    string? SharedByDisplayName = null);

public record HomeFeedDto(
    IReadOnlyList<HomeFeedItemDto> Items,
    int PersonalMemoryCount,
    bool HasActiveFamilies,
    bool PreferSharedFirst,
    string? HighestFamilyRole,
    bool CanShareToFamily,
    bool CanInviteContributors,
    bool CanInviteViewers,
    IReadOnlyList<FamilySummaryDto> Families);

public record FamilySummaryDto(Guid Id, string Name, string Role, int MemberCount);

public record FirstRunTopicDto(string Key, string Label, string Hint);

public record FirstRunFamilyMemberRequest(string Name, string? Relation = null);

public record FirstRunCompleteRequest(
    string SubjectName,
    int? BirthYear = null,
    string? ArchiveFor = null,
    IReadOnlyList<FirstRunFamilyMemberRequest>? Family = null,
    IReadOnlyList<string>? Topics = null);

public record FirstRunStatusDto(
    bool Needed,
    bool Completed,
    bool Populated,
    string? SubjectName,
    int? BirthYear,
    IReadOnlyList<FirstRunTopicDto> SuggestedTopics,
    IReadOnlyList<string> ChosenTopics,
    string InterviewPath);

public record FirstRunCompleteResultDto(
    bool Completed,
    string InterviewPath,
    IReadOnlyList<string> Topics,
    string Nudge);

public record MemoirScopeRequest(
    IReadOnlyList<Guid>? MemoryIds = null,
    IReadOnlyList<Guid>? PersonIds = null,
    int? Decade = null,
    string? Topic = null);

public record MemoirPhotoPlaceholderDto(Guid MediaId, string? Title, string? Caption);

public record MemoirChapterDto(
    Guid MemoryId,
    string Title,
    string Body,
    string? PeriodLabel,
    int? Decade,
    string? EmotionalTone,
    IReadOnlyList<string> PeopleNames,
    IReadOnlyList<MemoirPhotoPlaceholderDto> PhotoPlaceholders);

public record MemoirTocEntryDto(string Title, string? PeriodLabel, int? Decade);

public record MemoirDocumentDto(
    Guid ArchiveId,
    string SubjectName,
    string ArchiveName,
    DateTimeOffset GeneratedAt,
    string ScopeSummary,
    bool IsEmpty,
    IReadOnlyList<MemoirTocEntryDto> TableOfContents,
    IReadOnlyList<MemoirChapterDto> Chapters,
    string PremiumNote);

public record PublicDemoOverviewDto(
    Guid ArchiveId,
    string ArchiveName,
    string SubjectDisplayName,
    string Disclaimer,
    IReadOnlyList<MemoryDto> Memories,
    IReadOnlyList<PersonDto> People,
    IReadOnlyList<NarrativeDto> Narratives);


public record StoryDraftSourceDto(Guid MemoryId, string Title, string? PeriodLabel);

public record MemoryClusterDto(
    string Key,
    string Label,
    string Reason,
    IReadOnlyList<Guid> MemoryIds);

public record StoryDraftDto(
    string Kind,
    string Title,
    string Content,
    bool ThinSources,
    bool ProviderLimited,
    string ProviderName,
    string? GapNote,
    IReadOnlyList<StoryDraftSourceDto> Sources);

public record DraftChapterRequest(
    IReadOnlyList<Guid>? MemoryIds = null,
    string? Title = null,
    string? ClusterKey = null);

public record AcceptStoryDraftRequest(
    string Kind,
    string Title,
    string Content,
    IReadOnlyList<Guid> SourceMemoryIds);

/// <summary>#59 — kid-friendly retelling of a memory/narrative; owner edits before save.</summary>
public record KidRetellingDraftRequest(
    string SourceEntityType,
    Guid SourceEntityId,
    string AgeBand = "YoungChild");

public record KidRetellingSimplificationDto(string Code, string Label, string? Detail = null);

public record KidRetellingDraftDto(
    string SourceEntityType,
    Guid SourceEntityId,
    string SourceTitle,
    string AgeBand,
    string? SuggestedTitle,
    string? Content,
    IReadOnlyList<KidRetellingSimplificationDto> Simplifications,
    bool ProviderLimited,
    string ProviderName,
    string? Note);

public record AcceptKidRetellingRequest(
    string SourceEntityType,
    Guid SourceEntityId,
    string AgeBand,
    string Title,
    string Content,
    IReadOnlyList<string>? SimplificationNotes = null);

