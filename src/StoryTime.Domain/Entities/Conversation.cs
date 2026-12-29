using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

public class Conversation : Entity, IArchiveScoped, ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid ArchiveId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public InterviewStatus Status { get; private set; } = InterviewStatus.Planned;
    public InterviewPass Pass { get; private set; } = InterviewPass.Seed;
    public bool CognitiveSupportEnabled { get; private set; }
    public Guid? PromptingMediaAssetId { get; private set; }
    public Guid? KnowledgeGapId { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public string? Transcript { get; private set; }
    public string? AudioUri { get; private set; }
    public string? Summary { get; private set; }
    public string? SeedTopicKeys { get; private set; }

    public List<ConversationTurn> Turns { get; private set; } = [];

    private Conversation() { }

    public static Conversation Create(
        Guid archiveId,
        string title,
        Guid? mediaAssetId = null,
        Guid? knowledgeGapId = null,
        InterviewPass pass = InterviewPass.Seed,
        bool cognitiveSupport = false,
        IEnumerable<string>? seedTopics = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title is required.", nameof(title));

        return new Conversation
        {
            ArchiveId = archiveId,
            Title = title.Trim(),
            PromptingMediaAssetId = mediaAssetId,
            KnowledgeGapId = knowledgeGapId,
            Pass = pass,
            CognitiveSupportEnabled = cognitiveSupport,
            Status = InterviewStatus.Planned,
            SeedTopicKeys = JoinTopicKeys(seedTopics)
        };
    }

    public static string? JoinTopicKeys(IEnumerable<string>? keys)
    {
        if (keys is null) return null;
        var list = keys
            .Select(k => k.Trim().ToLowerInvariant())
            .Where(k => k.Length > 0)
            .Distinct()
            .Take(3)
            .ToList();
        return list.Count == 0 ? null : string.Join(',', list);
    }

    public IReadOnlyList<string> SeedTopics()
    {
        if (string.IsNullOrWhiteSpace(SeedTopicKeys)) return [];
        return SeedTopicKeys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public void ConfigurePass(InterviewPass pass, bool cognitiveSupport)
    {
        if (Status is InterviewStatus.Completed or InterviewStatus.Abandoned)
            throw new InvalidOperationException("Cannot reconfigure a finished conversation.");
        Pass = pass;
        CognitiveSupportEnabled = cognitiveSupport;
        Touch();
    }
    public void Start()
    {
        if (Status is InterviewStatus.Completed or InterviewStatus.Abandoned)
            throw new InvalidOperationException($"Cannot start a {Status} conversation.");

        Status = InterviewStatus.InProgress;
        StartedAt ??= DateTimeOffset.UtcNow;
        Touch();
    }

    public void AddTurn(string role, string content, Guid? mediaAssetId = null)
    {
        if (Status != InterviewStatus.InProgress)
            Start();

        if (string.IsNullOrWhiteSpace(role))
            throw new ArgumentException("Role is required.", nameof(role));
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Content is required.", nameof(content));

        Turns = [.. Turns, new ConversationTurn(Turns.Count + 1, role.Trim(), content.Trim(), mediaAssetId)];
        Touch();
    }

    public void SetTranscript(string transcript)
    {
        Transcript = transcript;
        Touch();
    }

    public void SetAudioUri(string? uri)
    {
        AudioUri = uri;
        Touch();
    }

    public void Complete(string? summary = null)
    {
        Status = InterviewStatus.Completed;
        CompletedAt = DateTimeOffset.UtcNow;
        Summary = summary?.Trim();
        if (string.IsNullOrWhiteSpace(Transcript) && Turns.Count > 0)
        {
            Transcript = string.Join("\n", Turns.Select(t => $"{t.Role}: {t.Content}"));
        }
        Touch();
    }

    public void Abandon()
    {
        if (Status is InterviewStatus.Completed or InterviewStatus.Abandoned)
            return;
        Status = InterviewStatus.Abandoned;
        CompletedAt = DateTimeOffset.UtcNow;
        Touch();
    }

    public void SetPromptingMedia(Guid? mediaAssetId)
    {
        if (Status is InterviewStatus.Completed or InterviewStatus.Abandoned)
            throw new InvalidOperationException("Cannot change the prompting photo on a finished conversation.");
        PromptingMediaAssetId = mediaAssetId;
        Touch();
    }
}

public sealed class ConversationTurn
{
    public int Sequence { get; init; }
    public string Role { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public Guid? MediaAssetId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    public ConversationTurn() { }

    public ConversationTurn(int sequence, string role, string content, Guid? mediaAssetId = null, DateTimeOffset? createdAt = null)
    {
        Sequence = sequence;
        Role = role;
        Content = content;
        MediaAssetId = mediaAssetId;
        CreatedAt = createdAt ?? DateTimeOffset.UtcNow;
    }
}
