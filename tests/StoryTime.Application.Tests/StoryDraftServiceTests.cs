using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;

namespace StoryTime.Application.Tests;

public class StoryDraftServiceTests
{
    [Fact]
    public async Task Deterministic_DraftChapter_FailsHonestly_WithCollageAndSources()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var drafts = sp.GetRequiredService<StoryDraftService>();
        var ai = sp.GetRequiredService<IAiTextProvider>();
        ai.ProviderName.Should().ContainEquivalentOf("Deterministic");

        var archive = await archives.CreateAsync("owner-draft-1", new CreateArchiveRequest("Life of Ada", "Ada"));
        var lake = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Summers at the lake", "We fished until dusk with Dad.", Year: 1972));
        var porch = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Porch paint day", "The roller stuck and we laughed.", Year: 1974));

        var draft = await drafts.DraftChapterAsync(archive.Id, new DraftChapterRequest([lake.Id, porch.Id], Title: "Lake summers"));

        draft.Kind.Should().Be(StoryDraftService.KindChapter);
        draft.ProviderLimited.Should().BeTrue();
        draft.GapNote.Should().NotBeNullOrWhiteSpace();
        draft.Content.Should().Contain("ungenerated collage");
        draft.Content.Should().Contain("Summers at the lake");
        draft.Content.Should().Contain("Porch paint day");
        draft.Sources.Should().HaveCount(2);
        draft.Sources.Select(s => s.MemoryId).Should().BeEquivalentTo([lake.Id, porch.Id]);
    }

    [Fact]
    public async Task Accept_CreatesNarrative_WithEvidencePerSource()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var drafts = sp.GetRequiredService<StoryDraftService>();
        var narratives = sp.GetRequiredService<INarrativeRepository>();
        var evidence = sp.GetRequiredService<IEvidenceRepository>();

        var archive = await archives.CreateAsync("owner-draft-2", new CreateArchiveRequest("Life of Sam", "Sam"));
        var m1 = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("First bike", "Training wheels off by the oak.", Year: 1968));
        var m2 = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Second bike", "Raced around the block.", Year: 1969));

        var draft = await drafts.DraftChapterAsync(archive.Id, new DraftChapterRequest([m1.Id, m2.Id], Title: "Two bikes"));
        var accepted = await drafts.AcceptAsync(archive.Id, new AcceptStoryDraftRequest(
            draft.Kind,
            "Two bikes (edited)",
            draft.Content + "\n\nI still remember the oak.",
            draft.Sources.Select(s => s.MemoryId).ToList()));

        accepted.Title.Should().Be("Two bikes (edited)");
        accepted.Kind.Should().Be("Memoir");
        accepted.Status.Should().Be("Draft");
        accepted.Content.Should().Contain("I still remember the oak.");

        var stored = await narratives.GetByIdAsync(archive.Id, accepted.Id);
        stored.Should().NotBeNull();
        stored!.Prompt.Should().Contain("AI-assisted");

        var links = await evidence.ListForTargetAsync(archive.Id, nameof(Narrative), accepted.Id);
        links.Should().HaveCount(2);
        links.Select(e => e.SourceId).Should().BeEquivalentTo([m1.Id, m2.Id]);
    }

    [Fact]
    public async Task ThisWeek_UsesRecentMemories_AndClustersGroupSharedPeople()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var people = sp.GetRequiredService<PersonService>();
        var drafts = sp.GetRequiredService<StoryDraftService>();

        var archive = await archives.CreateAsync("owner-draft-3", new CreateArchiveRequest("Life of Jordan", "Jordan"));
        var dad = await people.CreateAsync(archive.Id, new CreatePersonRequest("Dad", IsSubject: false));
        var a = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Fishing with Dad", "Caught a perch.", Year: 1971, PersonIds: [dad.Id]));
        var b = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Camping with Dad", "Tents by the creek.", Year: 1972, PersonIds: [dad.Id]));

        (await drafts.HasRecentMaterialAsync(archive.Id)).Should().BeTrue();

        var week = await drafts.DraftThisWeekAsync(archive.Id);
        week.Kind.Should().Be(StoryDraftService.KindThisWeek);
        week.Sources.Should().NotBeEmpty();
        week.ProviderLimited.Should().BeTrue();

        var clusters = await drafts.ListClustersAsync(archive.Id);
        clusters.Should().Contain(c => c.Label.Contains("Dad") && c.MemoryIds.Count >= 2);
    }

    [Fact]
    public async Task DraftChapter_NoSelection_Throws()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var drafts = sp.GetRequiredService<StoryDraftService>();
        var archive = await archives.CreateAsync("owner-draft-4", new CreateArchiveRequest("Empty", "E"));

        var act = async () => await drafts.DraftChapterAsync(archive.Id, new DraftChapterRequest());
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Select at least one memory*");
    }
}
