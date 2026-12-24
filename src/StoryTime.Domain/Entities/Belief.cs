using StoryTime.Domain.Common;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

/// <summary>
/// Beliefs evolve rather than overwrite — each change creates a new version linked to prior.
/// </summary>
public class Belief : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string Topic { get; private set; } = string.Empty;
    public string Statement { get; private set; } = string.Empty;
    public int Version { get; private set; } = 1;
    public Guid? PreviousBeliefId { get; private set; }
    public LifeDate AssertedAt { get; private set; } = LifeDate.Unknown();
    public LifeDate? SupersededAt { get; private set; }
    public bool IsCurrent { get; private set; } = true;
    public double Confidence { get; private set; } = 0.8;

    private Belief() { }

    public static Belief Create(Guid archiveId, string topic, string statement, LifeDate assertedAt, double confidence = 0.8)
    {
        if (string.IsNullOrWhiteSpace(topic))
            throw new ArgumentException("Topic is required.", nameof(topic));
        if (string.IsNullOrWhiteSpace(statement))
            throw new ArgumentException("Statement is required.", nameof(statement));
        if (confidence is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(confidence));

        return new Belief
        {
            ArchiveId = archiveId,
            Topic = topic.Trim(),
            Statement = statement.Trim(),
            AssertedAt = assertedAt,
            Confidence = confidence,
            Version = 1,
            IsCurrent = true
        };
    }

    /// <summary>
    /// Evolves this belief into a new version; marks this instance as superseded.
    /// </summary>
    public Belief Evolve(string newStatement, LifeDate assertedAt, double confidence = 0.8)
    {
        if (!IsCurrent)
            throw new InvalidOperationException("Only the current belief version can evolve.");
        if (string.IsNullOrWhiteSpace(newStatement))
            throw new ArgumentException("Statement is required.", nameof(newStatement));
        if (confidence is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(confidence));

        IsCurrent = false;
        SupersededAt = assertedAt;
        Touch();

        return new Belief
        {
            ArchiveId = ArchiveId,
            Topic = Topic,
            Statement = newStatement.Trim(),
            AssertedAt = assertedAt,
            Confidence = confidence,
            Version = Version + 1,
            PreviousBeliefId = Id,
            IsCurrent = true
        };
    }
}
