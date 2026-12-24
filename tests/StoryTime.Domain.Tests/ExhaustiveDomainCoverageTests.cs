using FluentAssertions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Tests;

/// <summary>
/// Exhaustive domain method/branch coverage for Life Graph entities.
/// </summary>
public class ExhaustiveDomainCoverageTests
{
    private static Guid Aid => Guid.NewGuid();

    [Fact]
    public void Archive_Create_Rename_SetSubject_And_Validation()
    {
        Assert.Throws<ArgumentException>(() => Archive.Create("", "owner"));
        Assert.Throws<ArgumentException>(() => Archive.Create("Name", " "));
        var archive = Archive.Create("Life", "owner-1", "  Pat  ", "America/Denver");
        archive.Name.Should().Be("Life");
        archive.SubjectDisplayName.Should().Be("Pat");
        archive.IsEncryptedAtRest.Should().BeFalse();
        archive.Rename("Memoir");
        archive.Name.Should().Be("Memoir");
        Assert.Throws<ArgumentException>(() => archive.Rename(" "));
        archive.SetSubject("Alex");
        archive.SubjectDisplayName.Should().Be("Alex");
        archive.SetSubject(null);
        archive.SubjectDisplayName.Should().BeNull();
    }

    [Fact]
    public void Person_Full_Lifecycle_And_Validation()
    {
        Assert.Throws<ArgumentException>(() => Person.Create(Guid.Empty, "X"));
        Assert.Throws<ArgumentException>(() => Person.Create(Aid, " "));
        var person = Person.Create(Aid, "Pat Lee", false, "Pat", "Lee", "P");
        person.UpdateProfile("Patricia Lee", "Patricia", "Lee", "Trish", "Bio", "Notes");
        person.DisplayName.Should().Be("Patricia Lee");
        Assert.Throws<ArgumentException>(() => person.UpdateProfile(" ", null, null, null, null, null));
        person.SetDeathDate(LifeDate.Year(2099));
        person.DeathDate!.Precision.Should().Be(TemporalPrecision.Year);
        person.AddAlias("  ");
        person.Aliases.Should().BeEmpty();
        person.AddAlias("Trish");
        person.Aliases.Should().Contain("Trish");
    }

    [Fact]
    public void LifeEvent_Links_Participants_And_Validation()
    {
        Assert.Throws<ArgumentException>(() => LifeEvent.Create(Aid, "", LifeDate.Unknown()));
        var ev = LifeEvent.Create(Aid, "Moved west", LifeDate.Year(1960), "Family move", "Migration");
        ev.Update("Moved west", "Summary", "Detail", LifeDate.Year(1961), "Migration", 8);
        Assert.Throws<ArgumentException>(() => ev.Update(" ", null, null, LifeDate.Unknown(), null, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ev.Update("Ok", null, null, LifeDate.Unknown(), null, 0));
        var place = Guid.NewGuid();
        var org = Guid.NewGuid();
        var person = Guid.NewGuid();
        var media = Guid.NewGuid();
        ev.LinkPlace(place);
        ev.LinkOrganization(org);
        ev.AddParticipant(person);
        ev.AddParticipant(person);
        ev.AttachMedia(media);
        ev.AttachMedia(media);
        ev.RemoveParticipant(person);
        ev.ParticipantIds.Should().BeEmpty();
        ev.PlaceId.Should().Be(place);
        ev.OrganizationId.Should().Be(org);
        ev.MediaAssetIds.Should().ContainSingle();
    }

    [Fact]
    public void Memory_Belief_Goal_Relationship_Paths()
    {
        Assert.Throws<ArgumentException>(() => Memory.Create(Aid, "", "c"));
        Assert.Throws<ArgumentException>(() => Memory.Create(Aid, "t", ""));
        var memory = Memory.Create(Aid, "Lake", "Fishing with grandpa", LifeDate.Decade(1990));
        memory.Update("Lake day", "Content", LifeDate.Year(1992), "Warm");
        Assert.Throws<ArgumentException>(() => memory.Update("", "c", null, null));
        var eventId = Guid.NewGuid();
        var conversationId = Guid.NewGuid();
        var personId = Guid.NewGuid();
        memory.LinkEvent(eventId);
        memory.LinkConversation(conversationId);
        memory.AddPerson(personId);
        memory.AddPerson(personId);
        memory.PersonIds.Should().ContainSingle();

        Assert.Throws<ArgumentException>(() => Belief.Create(Aid, "", "s", LifeDate.Unknown()));
        Assert.Throws<ArgumentException>(() => Belief.Create(Aid, "t", "", LifeDate.Unknown()));
        Assert.Throws<ArgumentOutOfRangeException>(() => Belief.Create(Aid, "t", "s", LifeDate.Unknown(), 1.5));
        var belief = Belief.Create(Aid, "Faith", "I believe in kindness", LifeDate.Year(2000));
        Assert.Throws<ArgumentException>(() => belief.Evolve(" ", LifeDate.Year(2010)));
        var next = belief.Evolve("Kindness matters more than dogma", LifeDate.Year(2010), 0.9);
        belief.IsCurrent.Should().BeFalse();
        next.Version.Should().Be(2);
        Assert.Throws<InvalidOperationException>(() => belief.Evolve("Again", LifeDate.Year(2011)));

        Assert.Throws<ArgumentException>(() => Goal.Create(Aid, ""));
        var goal = Goal.Create(Aid, "Write book", "Memoir");
        goal.Update("Write memoir", "Finish chapters", "Active", LifeDate.Year(2027));
        goal.Title.Should().Be("Write memoir");

        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var rel = Relationship.Create(Aid, a, b, RelationshipType.Friend, "Best friend");
        rel.Update(RelationshipType.Colleague, "Worked together", LifeDate.Year(1995), LifeDate.Year(2000), "Notes");
        rel.Type.Should().Be(RelationshipType.Colleague);
        Assert.Throws<ArgumentException>(() => Relationship.Create(Aid, a, a, RelationshipType.Friend));
    }

    [Fact]
    public void Place_Org_Media_Evidence_Gap_Narrative_Conversation()
    {
        Assert.Throws<ArgumentException>(() => Place.Create(Aid, ""));
        var place = Place.Create(Aid, "Denver");
        place.SetCoordinates(39.7, -104.9);
        Assert.Throws<ArgumentException>(() => place.Update("", null, null, null, null, null, null));
        place.Update("Denver CO", "Home", "Denver", "CO", "USA", 39.7, -104.9);

        Assert.Throws<ArgumentException>(() => Organization.Create(Aid, ""));
        var org = Organization.Create(Aid, "Acme");
        Assert.Throws<ArgumentException>(() => org.Update("", null, null, null, null));
        org.Update("Acme Inc", "Employer", "Tech", LifeDate.Year(2010), null);

        Assert.Throws<ArgumentException>(() => MediaAsset.Create(Aid, MediaProviderKind.Local, "", "t"));
        var media = MediaAsset.Create(Aid, MediaProviderKind.Immich, "ext-9", "Picnic", "image/jpeg",
            new DateTimeOffset(1999, 1, 1, 0, 0, 0, TimeSpan.Zero));
        media.UpdateMetadata("Picnic Day", "Family", "Park", new DateTimeOffset(1999, 1, 1, 0, 0, 0, TimeSpan.Zero));
        media.Title.Should().Be("Picnic Day");

        Assert.Throws<ArgumentException>(() => Evidence.Create(Aid, "", Guid.NewGuid(), "src", "ex"));
        Assert.Throws<ArgumentException>(() => Evidence.Create(Aid, "Person", Guid.NewGuid(), "", "ex"));
        Assert.Throws<ArgumentException>(() => Evidence.Create(Aid, "Person", Guid.NewGuid(), "src", ""));
        Assert.Throws<ArgumentOutOfRangeException>(() => Evidence.Create(Aid, "Person", Guid.NewGuid(), "src", "ex", confidence: 2));
        var evidence = Evidence.Create(Aid, "Person", Guid.NewGuid(), "Interview", "Said so", confidence: 0.8);
        evidence.Confidence.Should().Be(0.8);

        Assert.Throws<ArgumentException>(() => KnowledgeGap.Create(Aid, "", "d", KnowledgeGapPriority.Medium));
        Assert.Throws<ArgumentException>(() => KnowledgeGap.Create(Aid, "t", "", KnowledgeGapPriority.Medium));
        var gap = KnowledgeGap.Create(Aid, "1960s", "Missing decade", KnowledgeGapPriority.Low, "What happened in the 60s?");
        gap.RaisePriority(KnowledgeGapPriority.Low);
        gap.Priority.Should().Be(KnowledgeGapPriority.Low);
        gap.RaisePriority(KnowledgeGapPriority.High);
        gap.Priority.Should().Be(KnowledgeGapPriority.High);

        Assert.Throws<ArgumentException>(() => Narrative.Create(Aid, NarrativeKind.Memoir, "", "c"));
        Assert.Throws<ArgumentException>(() => Narrative.Create(Aid, NarrativeKind.Memoir, "t", ""));
        var narrative = Narrative.Create(Aid, NarrativeKind.Autobiography, "Title", "Body");
        Assert.Throws<ArgumentException>(() => narrative.Revise("", "c"));
        Assert.Throws<ArgumentException>(() => narrative.Revise("t", ""));
        narrative.Revise("Revised", "New body");
        narrative.Title.Should().Be("Revised");

        Assert.Throws<ArgumentException>(() => Conversation.Create(Aid, ""));
        var conversation = Conversation.Create(Aid, "Interview", Guid.NewGuid(), Guid.NewGuid());
        conversation.AddTurn("user", "Hello");
        conversation.Status.Should().Be(InterviewStatus.InProgress);
        Assert.Throws<ArgumentException>(() => conversation.AddTurn("", "x"));
        Assert.Throws<ArgumentException>(() => conversation.AddTurn("user", ""));
        conversation.SetTranscript("Full transcript");
        conversation.Transcript.Should().Be("Full transcript");
        conversation.Complete("Done");
        conversation.Status.Should().Be(InterviewStatus.Completed);
        Assert.Throws<InvalidOperationException>(() => conversation.Start());

        var abandoned = Conversation.Create(Aid, "Abort");
        abandoned.Abandon();
        Assert.Throws<InvalidOperationException>(() => abandoned.Start());
    }

    [Fact]
    public void ExtractedFact_And_LifeDate_Equality()
    {
        Assert.Throws<ArgumentException>(() => ExtractedFact.Create(Aid, Guid.NewGuid(), "", "s", 0.5));
        Assert.Throws<ArgumentException>(() => ExtractedFact.Create(Aid, Guid.NewGuid(), "Person", "", 0.5));
        var fact = ExtractedFact.Create(Aid, Guid.NewGuid(), "Place", "Lived in Denver", 1.5);
        fact.Confidence.Should().BeLessThanOrEqualTo(1);

        var a = LifeDate.Exact(new DateOnly(2000, 1, 1));
        var b = LifeDate.Exact(new DateOnly(2000, 1, 1));
        a.Equals(b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
        a.ToString().Should().Contain("2000");
        Assert.Throws<ArgumentException>(() => new LifeDate(new DateOnly(2001, 1, 1), new DateOnly(2000, 1, 1), TemporalPrecision.ExactDay));

        var entity = Archive.Create("Touch", "owner");
        var before = entity.UpdatedAt;
        Thread.Sleep(5);
        entity.Rename("Touched");
        entity.UpdatedAt.Should().BeAfter(before);
    }

    [Fact]
    public void Remaining_Domain_Edges()
    {
        var turn = new ConversationTurn();
        turn.Sequence.Should().Be(0);
        var turn2 = new ConversationTurn(1, "user", "hi", Guid.NewGuid());
        turn2.Role.Should().Be("user");

        var goal = Goal.Create(Guid.NewGuid(), "x");
        Assert.Throws<ArgumentException>(() => goal.Update("", null, "Active", null));

        var memory = Memory.Create(Guid.NewGuid(), "t", "c");
        Assert.Throws<ArgumentException>(() => memory.Update("t", "", null, null));

        var unknown = LifeDate.Unknown();
        unknown.Equals(null).Should().BeFalse();
        unknown.Equals((object?)null).Should().BeFalse();
        unknown.ToString().Should().Be(TemporalPrecision.Unknown.ToString());

        var item = new StoryTime.Domain.Services.ExternalMediaItem("e", null, null, null, null, null, null, null);
        item.Title.Should().BeNull();
        var q = new StoryTime.Domain.Services.MediaSearchQuery();
        q.Take.Should().Be(20);

        var ctor = typeof(LifeDate).GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, Type.EmptyTypes, null);
        ctor.Should().NotBeNull();
        ((LifeDate)ctor!.Invoke(null)!).Precision.Should().Be(default(TemporalPrecision));
    }

    [Fact]
    public void ExtractedFact_Review_Pipeline_And_Document()
    {
        var archiveId = Guid.NewGuid();
        var fact = ExtractedFact.Create(archiveId, Guid.NewGuid(), "Memory", "A quiet morning", 0.7);
        fact.ReviewStatus.Should().Be(ClaimReviewStatus.Shadow);
        fact.Propose();
        fact.ReviewStatus.Should().Be(ClaimReviewStatus.Proposed);
        fact.MarkReviewed("looks good");
        fact.Promote();
        fact.ReviewStatus.Should().Be(ClaimReviewStatus.Promoted);
        Assert.Throws<InvalidOperationException>(() => fact.Reject());

        var proposedOnly = ExtractedFact.Create(archiveId, Guid.NewGuid(), "Memory", "Not reviewed yet", 0.6);
        proposedOnly.Propose();
        Assert.Throws<InvalidOperationException>(() => proposedOnly.Promote());

        var rejected = ExtractedFact.Create(archiveId, Guid.NewGuid(), "Event", "Something else", 0.5);
        rejected.Reject("duplicate");
        rejected.ReviewStatus.Should().Be(ClaimReviewStatus.Rejected);

        var doc = DocumentAsset.Create(archiveId, "Birth certificate", "Scan", "County clerk", "file://local/bc.pdf");
        doc.Link(Guid.NewGuid(), Guid.NewGuid());
        doc.Update("Birth certificate (certified)", "Updated", "Scan");
        doc.Title.Should().Contain("certified");

        var conversation = Conversation.Create(archiveId, "Seed talk", pass: InterviewPass.Spine, cognitiveSupport: true);
        conversation.Pass.Should().Be(InterviewPass.Spine);
        conversation.CognitiveSupportEnabled.Should().BeTrue();
    }
}
