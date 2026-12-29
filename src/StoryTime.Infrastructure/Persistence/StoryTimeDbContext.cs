using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.ValueObjects;
using System.Text.Json;

namespace StoryTime.Infrastructure.Persistence;

public class ApplicationUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;
    public Guid? DefaultArchiveId { get; set; }

    /// <summary>
    /// When the person asked to delete their account. The account is locked from then on, and
    /// removed for good once <see cref="Auth.AccountDeletionService.HoldPeriod"/> has passed.
    /// </summary>
    public DateTimeOffset? DeletionRequestedAt { get; set; }

    /// <summary>When the free trial of the AI features began. Null until the account first signs in.</summary>
    public DateTimeOffset? AiTrialStartedAt { get; set; }

    /// <summary>The account pays for AI. Set by an admin until online payment exists.</summary>
    public bool AiSubscribed { get; set; }
}

public class StoryTimeDbContext : IdentityDbContext<ApplicationUser>
{
    public StoryTimeDbContext(DbContextOptions<StoryTimeDbContext> options) : base(options) { }

    public DbSet<Archive> Archives => Set<Archive>();
    public DbSet<Person> People => Set<Person>();
    public DbSet<Relationship> Relationships => Set<Relationship>();
    public DbSet<Place> Places => Set<Place>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<LifeEvent> LifeEvents => Set<LifeEvent>();
    public DbSet<Belief> Beliefs => Set<Belief>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<Memory> Memories => Set<Memory>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<KnowledgeGap> KnowledgeGaps => Set<KnowledgeGap>();
    public DbSet<Evidence> Evidence => Set<Evidence>();
    public DbSet<Narrative> Narratives => Set<Narrative>();
    public DbSet<ExtractedFact> ExtractedFacts => Set<ExtractedFact>();
    public DbSet<CoverageSnapshot> CoverageSnapshots => Set<CoverageSnapshot>();
    public DbSet<DocumentAsset> DocumentAssets => Set<DocumentAsset>();
    public DbSet<FamilyMembership> FamilyMemberships => Set<FamilyMembership>();
    public DbSet<StoryShare> StoryShares => Set<StoryShare>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<PhotoLibraryConnection> PhotoLibraryConnections => Set<PhotoLibraryConnection>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(e => e.HasIndex(x => x.DeletionRequestedAt));

        builder.Entity<Archive>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.OwnerUserId).HasMaxLength(450).IsRequired();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.FirstRunTopicKeys).HasMaxLength(200);
            e.HasIndex(x => x.OwnerUserId);
            e.HasIndex(x => new { x.OwnerUserId, x.Kind });
        });

        builder.Entity<Person>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ArchiveId, x.DisplayName });
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(x => x.LinkedUserId).HasMaxLength(450);
            e.HasIndex(x => x.LinkedUserId);
            e.OwnsOne(x => x.BirthDate, ConfigureLifeDate);
            e.OwnsOne(x => x.DeathDate, ConfigureLifeDate);
            e.Property(x => x.Aliases).HasConversion(new StringListConverter(), new StringListComparer());
        });

        builder.Entity<FamilyMembership>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.UserId).HasMaxLength(450);
            e.Property(x => x.InvitedByUserId).HasMaxLength(450);
            e.Property(x => x.InvitedEmail).HasMaxLength(256);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.HasIndex(x => new { x.FamilyArchiveId, x.UserId }, FamilyMembershipIndexes.Lookup);
            // One Active membership per person per family. Invited rows may have an empty UserId
            // (and may sit beside an Active row until cleaned up), so they are outside the filter.
            e.HasIndex(x => new { x.FamilyArchiveId, x.UserId }, FamilyMembershipIndexes.ActiveUnique)
                .IsUnique()
                .HasFilter(FamilyMembershipIndexes.ActiveUniqueFilter);
            e.HasIndex(x => x.InvitedEmail);
        });

        builder.Entity<StoryShare>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.DeletedAt == null);
            e.Property(x => x.SourceEntityType).HasMaxLength(64).IsRequired();
            e.Property(x => x.SharedByUserId).HasMaxLength(450).IsRequired();
            e.Property(x => x.TitleSnapshot).HasMaxLength(400);
            e.Property(x => x.ExcerptSnapshot).HasColumnType("text");
            e.HasIndex(x => x.TargetFamilyArchiveId);
            e.HasIndex(x => new { x.SourceArchiveId, x.SourceEntityType, x.SourceEntityId, x.TargetFamilyArchiveId });
        });

        builder.Entity<UserSettings>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.UserId).HasMaxLength(450).IsRequired();
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.DefaultInterviewPass).HasMaxLength(64);
            e.Property(x => x.TtsVoice).HasMaxLength(64);
        });

        builder.Entity<SystemSetting>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Key).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.ValueJson).HasColumnType("text").IsRequired();
            e.Property(x => x.UpdatedByUserId).HasMaxLength(450);
        });

        builder.Entity<Relationship>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ArchiveId);
            e.OwnsOne(x => x.ActiveFrom, ConfigureLifeDate);
            e.OwnsOne(x => x.ActiveTo, ConfigureLifeDate);
        });

        builder.Entity<Place>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ArchiveId, x.Name });
            e.OwnsOne(x => x.KnownFrom, ConfigureLifeDate);
            e.OwnsOne(x => x.KnownTo, ConfigureLifeDate);
        });

        builder.Entity<Organization>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ArchiveId);
            e.OwnsOne(x => x.ActiveFrom, ConfigureLifeDate);
            e.OwnsOne(x => x.ActiveTo, ConfigureLifeDate);
        });

        builder.Entity<LifeEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ArchiveId);
            e.OwnsOne(x => x.When, ConfigureLifeDate);
            e.Property(x => x.ParticipantIds).HasConversion(new GuidListConverter(), new GuidListComparer());
            e.Property(x => x.MediaAssetIds).HasConversion(new GuidListConverter(), new GuidListComparer());
        });

        builder.Entity<Belief>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ArchiveId, x.Topic, x.IsCurrent });
            e.OwnsOne(x => x.AssertedAt, ConfigureLifeDate);
            e.OwnsOne(x => x.SupersededAt, ConfigureLifeDate);
        });

        builder.Entity<Goal>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ArchiveId);
            e.OwnsOne(x => x.TargetDate, ConfigureLifeDate);
            e.OwnsOne(x => x.AchievedDate, ConfigureLifeDate);
        });

        builder.Entity<Memory>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.DeletedAt == null);
            e.HasIndex(x => x.DeletedAt);
            e.HasIndex(x => x.ArchiveId);
            e.OwnsOne(x => x.RememberedPeriod, ConfigureLifeDate);
            e.Property(x => x.PersonIds).HasConversion(new GuidListConverter(), new GuidListComparer());
            e.Property(x => x.Recordings).HasConversion(new RecordingsConverter(), new RecordingsComparer());
        });

        builder.Entity<Conversation>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.DeletedAt == null);
            e.HasIndex(x => x.ArchiveId);
            e.Property(x => x.Turns).HasConversion(new TurnsConverter(), new TurnsComparer());
            e.Property(x => x.Transcript).HasColumnType("text");
            e.Property(x => x.SeedTopicKeys).HasMaxLength(200);
        });

        builder.Entity<MediaAsset>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ArchiveId, x.ExternalId }).IsUnique();
            e.Property(x => x.TaggedPersonIds).HasConversion(new GuidListConverter(), new GuidListComparer());
            e.Property(x => x.StorageKey).HasMaxLength(500);
        });

        builder.Entity<PhotoLibraryConnection>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ArchiveId, x.Provider }).IsUnique();
            e.Property(x => x.Provider).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.BaseUrl).HasMaxLength(500);
            e.Property(x => x.Secret).HasMaxLength(2000);
            e.Property(x => x.DisplayHint).HasMaxLength(64);
            e.Property(x => x.StatusNote).HasMaxLength(400);
            e.Property(x => x.ExternalSessionId).HasMaxLength(200);
        });

        builder.Entity<KnowledgeGap>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ArchiveId, x.IsResolved });
            e.HasIndex(x => new { x.ArchiveId, x.ReminderAt });
            e.Property(x => x.ResolutionKind).HasMaxLength(40);
            e.Property(x => x.ResolutionNote).HasMaxLength(500);
        });

        builder.Entity<Evidence>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.DeletedAt == null);
            e.HasIndex(x => new { x.ArchiveId, x.TargetEntityType, x.TargetEntityId });
            e.Property(x => x.Excerpt).HasColumnType("text");
        });

        builder.Entity<Narrative>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ArchiveId);
            e.Property(x => x.Content).HasColumnType("text");
            e.Property(x => x.EvidenceIds).HasConversion(new GuidListConverter(), new GuidListComparer());
        });

        builder.Entity<ExtractedFact>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.DeletedAt == null);
            e.HasIndex(x => new { x.ArchiveId, x.ConversationId });
            e.HasIndex(x => new { x.ArchiveId, x.ReviewStatus });
            e.Property(x => x.Statement).HasColumnType("text");
        });

        builder.Entity<DocumentAsset>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ArchiveId);
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.Description).HasColumnType("text");
        });

        builder.Entity<CoverageSnapshot>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ArchiveId);
        });
    }

    private static void ConfigureLifeDate<T>(OwnedNavigationBuilder<T, LifeDate> b) where T : class
    {
        b.Property(x => x.Start);
        b.Property(x => x.End);
        b.Property(x => x.Precision);
        b.Property(x => x.Label).HasMaxLength(100);
    }
}

file sealed class StringListConverter : ValueConverter<List<string>, string>
{
    private static readonly JsonSerializerOptions Options = new();
    public StringListConverter() : base(
        v => JsonSerializer.Serialize(v, Options),
        v => JsonSerializer.Deserialize<List<string>>(v, Options) ?? new List<string>())
    { }
}

file sealed class StringListComparer : ValueComparer<List<string>>
{
    public StringListComparer() : base(
        (a, b) => (a ?? new List<string>()).SequenceEqual(b ?? new List<string>()),
        v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode())),
        v => v.ToList())
    { }
}

file sealed class GuidListConverter : ValueConverter<List<Guid>, string>
{
    private static readonly JsonSerializerOptions Options = new();
    public GuidListConverter() : base(
        v => JsonSerializer.Serialize(v, Options),
        v => JsonSerializer.Deserialize<List<Guid>>(v, Options) ?? new List<Guid>())
    { }
}

file sealed class GuidListComparer : ValueComparer<List<Guid>>
{
    public GuidListComparer() : base(
        (a, b) => (a ?? new List<Guid>()).SequenceEqual(b ?? new List<Guid>()),
        v => v.Aggregate(0, (h, g) => HashCode.Combine(h, g.GetHashCode())),
        v => v.ToList())
    { }
}

file sealed class RecordingsConverter() : ValueConverter<List<MemoryRecording>, string>(
    v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
    v => JsonSerializer.Deserialize<List<MemoryRecording>>(v, JsonSerializerOptions.Web) ?? new List<MemoryRecording>());

file sealed class RecordingsComparer() : ValueComparer<List<MemoryRecording>>(
    (a, b) => a == b || (a != null && b != null && a.SequenceEqual(b)),
    v => v.Count == 0 ? 0 : v[v.Count - 1].GetHashCode(),
    v => v.ToList());

file sealed class TurnsConverter : ValueConverter<List<ConversationTurn>, string>
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public TurnsConverter() : base(
        v => JsonSerializer.Serialize(v, Options),
        v => JsonSerializer.Deserialize<List<ConversationTurn>>(v, Options) ?? new List<ConversationTurn>())
    { }
}

file sealed class TurnsComparer : ValueComparer<List<ConversationTurn>>
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public TurnsComparer() : base(
        (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
        v => JsonSerializer.Serialize(v, Options).GetHashCode(),
        v => JsonSerializer.Deserialize<List<ConversationTurn>>(JsonSerializer.Serialize(v, Options), Options) ?? new List<ConversationTurn>())
    { }
}
