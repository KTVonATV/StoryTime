using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Tests;

public class KidFriendlyRetellingServiceTests
{
    [Fact]
    public async Task Draft_Deterministic_Explains_Failure_Without_Inventing()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var retellings = sp.GetRequiredService<KidFriendlyRetellingService>();
        var ai = sp.GetRequiredService<IAiTextProvider>();
        ai.ProviderName.Should().ContainEquivalentOf("Deterministic");

        var archive = await archives.CreateAsync("owner-59", new CreateArchiveRequest("Archive", "Pat"));
        var memory = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Fishing with Grandpa",
            "Every summer Grandpa took me fishing at Clear Lake until the sun went down over the water."));

        var draft = await retellings.DraftAsync(
            archive.Id,
            new KidRetellingDraftRequest("Memory", memory.Id, "YoungChild"));

        draft.ProviderLimited.Should().BeTrue();
        draft.Content.Should().BeNull();
        draft.SuggestedTitle.Should().BeNull();
        draft.Note.Should().NotBeNullOrWhiteSpace();
        draft.Note.Should().Contain("will not invent");
        draft.SourceTitle.Should().Be("Fishing with Grandpa");
    }

    [Fact]
    public async Task Draft_Flags_Difficult_Themes_For_Owner_Review()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var retellings = sp.GetRequiredService<KidFriendlyRetellingService>();

        var archive = await archives.CreateAsync("owner-59b", new CreateArchiveRequest("Archive", "Pat"));
        var memory = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Hard year",
            "After the hospital diagnosis we said goodbye at the funeral, and the family fought about what came next."));

        var draft = await retellings.DraftAsync(
            archive.Id,
            new KidRetellingDraftRequest("Memory", memory.Id, "OlderKid"));

        draft.Simplifications.Select(s => s.Code).Should().Contain(c => c == "illness" || c == "loss" || c == "conflict");
    }

    [Fact]
    public async Task Accept_Saves_ChildrensStory_Linked_To_Source_Memory()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var evidence = sp.GetRequiredService<IEvidenceRepository>();
        var retellings = sp.GetRequiredService<KidFriendlyRetellingService>();

        var archive = await archives.CreateAsync("owner-59c", new CreateArchiveRequest("Archive", "Pat"));
        var memory = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Campfire songs",
            "We sang by the campfire until the marshmallows melted and Grandpa told us about the lake."));

        // Owner-edited retelling (simulates accepting a provider draft).
        var saved = await retellings.AcceptAsync(
            archive.Id,
            new AcceptKidRetellingRequest(
                "Memory",
                memory.Id,
                "YoungChild",
                "Grandpa’s campfire song",
                "Grandpa sang by the fire. We toasted marshmallows and listened to his lake story.",
                SimplificationNotes: ["Kept the warm campfire; left out nothing hard."]));

        saved.Kind.Should().Be(nameof(NarrativeKind.ChildrensStory));
        saved.Audience.Should().Contain("young");
        saved.Content.Should().Contain("Original story:");
        saved.Content.Should().Contain(memory.Id.ToString("D"));

        var trail = await evidence.ListForTargetAsync(archive.Id, "Narrative", saved.Id);
        trail.Should().Contain(e => e.SourceType == "Memory" && e.SourceId == memory.Id);
    }

    [Fact]
    public async Task Accept_From_Narrative_Source_Also_Links_Evidence()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var narratives = sp.GetRequiredService<NarrativeService>();
        var evidence = sp.GetRequiredService<IEvidenceRepository>();
        var retellings = sp.GetRequiredService<KidFriendlyRetellingService>();

        var archive = await archives.CreateAsync("owner-59d", new CreateArchiveRequest("Archive", "Pat"));
        var source = await narratives.GenerateAsync(
            archive.Id,
            new GenerateNarrativeRequest("Memoir", "Lake summers", "family", "Clear Lake fishing with Grandpa"));

        var saved = await retellings.AcceptAsync(
            archive.Id,
            new AcceptKidRetellingRequest(
                "Narrative",
                source.Id,
                "OlderKid",
                "Summers at the lake",
                "Each summer we went to the lake with Grandpa and cast our lines together.",
                null));

        saved.Kind.Should().Be(nameof(NarrativeKind.ChildrensStory));
        saved.Audience.Should().Contain("older");
        var trail = await evidence.ListForTargetAsync(archive.Id, "Narrative", saved.Id);
        trail.Should().Contain(e => e.SourceType == "Narrative" && e.SourceId == source.Id);
    }
}
