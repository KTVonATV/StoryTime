using StoryTime.Domain.Common;

namespace StoryTime.Domain.Entities;

public class CoverageSnapshot : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public int PeopleCount { get; private set; }
    public int EventsCount { get; private set; }
    public int MemoriesCount { get; private set; }
    public int BeliefsCount { get; private set; }
    public int ConversationsCount { get; private set; }
    public int OpenGapsCount { get; private set; }
    public double OverallCoverageScore { get; private set; }
    public string DecadeCoverageJson { get; private set; } = "{}";
    public string DomainCoverageJson { get; private set; } = "{}";

    private CoverageSnapshot() { }

    public static CoverageSnapshot Create(
        Guid archiveId,
        int people,
        int events,
        int memories,
        int beliefs,
        int conversations,
        int openGaps,
        double overallScore,
        string decadeJson,
        string domainJson)
    {
        return new CoverageSnapshot
        {
            ArchiveId = archiveId,
            PeopleCount = people,
            EventsCount = events,
            MemoriesCount = memories,
            BeliefsCount = beliefs,
            ConversationsCount = conversations,
            OpenGapsCount = openGaps,
            OverallCoverageScore = Math.Clamp(overallScore, 0, 1),
            DecadeCoverageJson = decadeJson,
            DomainCoverageJson = domainJson
        };
    }
}
