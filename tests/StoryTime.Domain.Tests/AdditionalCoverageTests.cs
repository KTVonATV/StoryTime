using FluentAssertions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Tests;

public class AdditionalDomainCoverageTests
{
    [Fact]
    public void Place_Organization_Goal_Media_Update_Paths()
    {
        var archiveId = Guid.NewGuid();
        var place = Place.Create(archiveId, "Clear Lake", "Town", "MN", "USA");
        place.Update("Clear Lake", "Favorite fishing spot", "Town", "MN", "USA", 45.1, -93.2);
        place.Latitude.Should().Be(45.1);

        var org = Organization.Create(archiveId, "North High", "School");
        org.Update("North High", "School", "Public", LifeDate.Year(1980), null);
        org.Description.Should().Be("Public");

        var goal = Goal.Create(archiveId, "Write memoir");
        goal.MarkAchieved(LifeDate.Year(2026));
        goal.Status.Should().Be("Achieved");

        var media = MediaAsset.Create(archiveId, MediaProviderKind.Local, "ext-1", "Picnic");
        media.UpdateUrls("/t.jpg", "/o.jpg");
        media.TagPerson(Guid.NewGuid());
        media.MarkUsedInInterview();
        media.UsedInInterview.Should().BeTrue();
        media.TaggedPersonIds.Should().HaveCount(1);
    }

    [Fact]
    public void Narrative_And_ExtractedFact_Resolution()
    {
        var archiveId = Guid.NewGuid();
        var narrative = Narrative.Create(archiveId, NarrativeKind.Memoir, "Title", "Body text");
        narrative.AttachEvidence(Guid.NewGuid());
        narrative.Publish();
        narrative.Status.Should().Be("Published");
        narrative.EvidenceIds.Should().HaveCount(1);

        var fact = ExtractedFact.Create(archiveId, Guid.NewGuid(), "Person", "Named Alex", 0.8);
        fact.Resolve(nameof(Person), Guid.NewGuid());
        fact.IsResolved.Should().BeTrue();
        fact.MarkContradiction(Guid.NewGuid());
        fact.IsContradiction.Should().BeTrue();
    }

    [Fact]
    public void CoverageSnapshot_Clamps_Score()
    {
        var snap = CoverageSnapshot.Create(Guid.NewGuid(), 1, 2, 3, 4, 5, 6, 1.5, "{}", "{}");
        snap.OverallCoverageScore.Should().Be(1);
    }

    [Fact]
    public void Person_Alias_And_Dates()
    {
        var person = Person.Create(Guid.NewGuid(), "Alex Rivera", true, "Alex", "Rivera", "Al");
        person.AddAlias("Alex R.");
        person.AddAlias("alex r.");
        person.SetBirthDate(LifeDate.Year(1975));
        person.Aliases.Should().HaveCount(1);
        person.BirthDate!.Precision.Should().Be(TemporalPrecision.Year);
    }

    [Fact]
    public void LifeDate_Decade_And_Approximate()
    {
        var decade = LifeDate.Decade(1990);
        decade.Label.Should().Be("1990s");
        LifeDate.Approximate("childhood").Precision.Should().Be(TemporalPrecision.Approximate);
        LifeDate.Unknown().Precision.Should().Be(TemporalPrecision.Unknown);
    }

    [Fact]
    public void Conversation_Abandon_And_Audio()
    {
        var c = Conversation.Create(Guid.NewGuid(), "Session");
        c.Start();
        c.SetAudioUri("file://local.wav");
        c.Abandon();
        c.Status.Should().Be(InterviewStatus.Abandoned);
        c.AudioUri.Should().NotBeNull();

        var done = Conversation.Create(Guid.NewGuid(), "Finished");
        done.Start();
        done.Complete("ok");
        done.Abandon();
        done.Status.Should().Be(InterviewStatus.Completed);
    }

    [Fact]
    public void New_session_is_a_separate_conversation_id()
    {
        var archiveId = Guid.NewGuid();
        var prior = Conversation.Create(archiveId, "QA leftover");
        prior.Start();
        prior.AddTurn("assistant", "Tell me about Clear Lake.");
        prior.AddTurn("user", "QA-tester weekend.");

        var fresh = Conversation.Create(archiveId, "New sit-down");
        fresh.Start();
        fresh.AddTurn("assistant", "Who are you when you introduce yourself to someone new?");

        fresh.Id.Should().NotBe(prior.Id);
        fresh.Turns.Should().HaveCount(1);
        prior.Turns.Should().HaveCount(2);
        prior.Turns.Should().Contain(t => t.Content.Contains("QA-tester"));
        fresh.Turns.Should().NotContain(t => t.Content.Contains("QA-tester"));
        prior.Status.Should().Be(InterviewStatus.InProgress);
        fresh.Status.Should().Be(InterviewStatus.InProgress);
    }
}
