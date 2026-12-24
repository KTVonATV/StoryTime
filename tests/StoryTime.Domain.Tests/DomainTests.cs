using FluentAssertions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Tests;

public class LifeDateTests
{
    [Fact]
    public void Exact_Creates_Same_Start_And_End()
    {
        var date = LifeDate.Exact(new DateOnly(1990, 5, 12));
        date.Precision.Should().Be(TemporalPrecision.ExactDay);
        date.Start.Should().Be(new DateOnly(1990, 5, 12));
        date.End.Should().Be(new DateOnly(1990, 5, 12));
    }

    [Fact]
    public void Year_Spans_Full_Year()
    {
        var date = LifeDate.Year(1984);
        date.Precision.Should().Be(TemporalPrecision.Year);
        date.Start!.Value.Year.Should().Be(1984);
        date.End!.Value.Month.Should().Be(12);
    }

    [Fact]
    public void Constructor_Rejects_Inverted_Range()
    {
        var act = () => new LifeDate(new DateOnly(2000, 1, 1), new DateOnly(1999, 1, 1), TemporalPrecision.ExactDay);
        act.Should().Throw<ArgumentException>();
    }
}

public class ArchiveTests
{
    [Fact]
    public void Create_Requires_Name_And_Owner()
    {
        var act = () => Archive.Create(" ", "user-1");
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_Sets_Encrypted_Flag()
    {
        var archive = Archive.Create("My Life", "user-1", "Alex");
        archive.Name.Should().Be("My Life");
        archive.IsEncryptedAtRest.Should().BeFalse();
        archive.SubjectDisplayName.Should().Be("Alex");
    }

    [Fact]
    public void CompleteFirstRun_Is_Idempotent_And_Stores_Topics()
    {
        var archive = Archive.Create("My Life", "user-1", "Alex");
        archive.FirstRunWizardCompleted.Should().BeFalse();
        archive.CompleteFirstRun(["childhood", "family", "work", "extra"]);
        archive.FirstRunWizardCompleted.Should().BeTrue();
        archive.FirstRunTopicKeys.Should().Be("childhood,family,work");
        archive.CompleteFirstRun();
        archive.FirstRunWizardCompleted.Should().BeTrue();
        archive.FirstRunTopicKeys.Should().Be("childhood,family,work");
    }
}

public class BeliefEvolutionTests
{
    [Fact]
    public void Evolve_Creates_New_Version_And_Supersedes_Prior()
    {
        var archiveId = Guid.NewGuid();
        var original = Belief.Create(archiveId, "Retirement", "I want to retire at 55", LifeDate.Year(2010));
        var evolved = original.Evolve("I want to keep working as long as I enjoy it", LifeDate.Year(2024));

        original.IsCurrent.Should().BeFalse();
        evolved.IsCurrent.Should().BeTrue();
        evolved.Version.Should().Be(2);
        evolved.PreviousBeliefId.Should().Be(original.Id);
        evolved.Topic.Should().Be("Retirement");
    }

    [Fact]
    public void Evolve_Fails_On_Non_Current()
    {
        var archiveId = Guid.NewGuid();
        var original = Belief.Create(archiveId, "Topic", "A", LifeDate.Year(2010));
        original.Evolve("B", LifeDate.Year(2020));
        var act = () => original.Evolve("C", LifeDate.Year(2021));
        act.Should().Throw<InvalidOperationException>();
    }
}

public class ConversationTests
{
    [Fact]
    public void Interview_Lifecycle_Builds_Transcript()
    {
        var conversation = Conversation.Create(Guid.NewGuid(), "Photo interview");
        conversation.Start();
        conversation.AddTurn("assistant", "Who is in this photo?");
        conversation.AddTurn("user", "That's my grandpa in 1972.");
        conversation.Complete("Grandpa photo story");

        conversation.Status.Should().Be(InterviewStatus.Completed);
        conversation.Turns.Should().HaveCount(2);
        conversation.Transcript.Should().Contain("grandpa");
        conversation.Summary.Should().Be("Grandpa photo story");
    }

    [Fact]
    public void Cannot_Start_Completed_Conversation()
    {
        var conversation = Conversation.Create(Guid.NewGuid(), "Done");
        conversation.Complete();
        var act = () => conversation.Start();
        act.Should().Throw<InvalidOperationException>();
    }
}

public class LifeEventTests
{
    [Fact]
    public void Participants_And_Media_Are_Deduped()
    {
        var ev = LifeEvent.Create(Guid.NewGuid(), "Wedding", LifeDate.Year(2005));
        var personId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        ev.AddParticipant(personId);
        ev.AddParticipant(personId);
        ev.AttachMedia(mediaId);
        ev.AttachMedia(mediaId);

        ev.ParticipantIds.Should().HaveCount(1);
        ev.MediaAssetIds.Should().HaveCount(1);
    }

    [Fact]
    public void Significance_Must_Be_In_Range()
    {
        var ev = LifeEvent.Create(Guid.NewGuid(), "Trip", LifeDate.Year(2011));
        var act = () => ev.Update("Trip", null, null, LifeDate.Year(2011), null, 11);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}

public class RelationshipTests
{
    [Fact]
    public void Self_Relationship_Is_Rejected()
    {
        var id = Guid.NewGuid();
        var act = () => Relationship.Create(Guid.NewGuid(), id, id, RelationshipType.Friend);
        act.Should().Throw<ArgumentException>();
    }
}

public class EvidenceTests
{
    [Fact]
    public void Evidence_Retains_Provenance_Fields()
    {
        var evidence = Evidence.Create(Guid.NewGuid(), "Memory", Guid.NewGuid(), "Conversation", "We went fishing with Grandpa.", Guid.NewGuid(), 0.9);
        evidence.Excerpt.Should().Contain("fishing");
        evidence.Confidence.Should().Be(0.9);
    }
}

public class KnowledgeGapTests
{
    [Fact]
    public void Resolve_Marks_Gap_Closed()
    {
        var gap = KnowledgeGap.Create(Guid.NewGuid(), "1970s", "Sparse coverage", KnowledgeGapPriority.High, "What about the 1970s?");
        gap.Resolve();
        gap.IsResolved.Should().BeTrue();
        gap.ResolvedAt.Should().NotBeNull();
    }
}
