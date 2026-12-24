using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Tests;

public class FamilySafeSummaryServiceTests
{
    [Fact]
    public void DetectSensitiveFlags_Finds_Health_Money_Contact()
    {
        var text = "After the hospital diagnosis we owed debt on the mortgage. Call me at 208-555-0199 or jane@example.com.";
        var flags = FamilySafeSummaryService.DetectSensitiveFlags(text);
        flags.Select(f => f.Code).Should().Contain(["health", "finances", "contact"]);
    }

    [Fact]
    public void DetectSensitiveFlags_Quiet_Story_Is_Clean()
    {
        var flags = FamilySafeSummaryService.DetectSensitiveFlags(
            "We roasted marshmallows by the lake and sang until dusk.");
        flags.Should().BeEmpty();
    }

    [Fact]
    public async Task DraftAsync_Deterministic_Leaves_Manual_Excerpt_With_Flags()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var memories = sp.GetRequiredService<IMemoryRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var summaries = sp.GetRequiredService<FamilySafeSummaryService>();
        var ai = sp.GetRequiredService<IAiTextProvider>();
        ai.ProviderName.Should().ContainEquivalentOf("Deterministic");

        const string ownerId = "owner-safe-1";
        await userSettings.AddAsync(UserSettings.CreateDefault(ownerId));
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        await archives.SaveChangesAsync();

        var memory = Memory.Create(
            personal.Id,
            "Hard year",
            "The hospital diagnosis shook us, and the debt piled up while we waited.");
        await memories.AddAsync(memory);
        await memories.SaveChangesAsync();

        var dto = await summaries.DraftAsync(
            ownerId,
            personal.Id,
            new FamilySafeSummaryRequest("Memory", memory.Id));

        dto.AiSharingEnabled.Should().BeTrue();
        dto.AiDraftAvailable.Should().BeFalse();
        dto.SuggestedSummary.Should().BeNull();
        dto.OriginalExcerpt.Should().Contain("hospital");
        dto.Flags.Should().NotBeEmpty();
        dto.Flags.Select(f => f.Code).Should().Contain(c => c == "health" || c == "finances");
        dto.AiNote.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task DraftAsync_Respects_AiShareSuggestions_Off()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var memories = sp.GetRequiredService<IMemoryRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var summaries = sp.GetRequiredService<FamilySafeSummaryService>();

        const string ownerId = "owner-safe-off";
        var settings = UserSettings.CreateDefault(ownerId);
        settings.Update("Seed", "nova", false, true, aiShareSuggestionsEnabled: false, false, true, true);
        await userSettings.AddAsync(settings);
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        await archives.SaveChangesAsync();

        var memory = Memory.Create(personal.Id, "Campfire", "We told stories by the campfire.");
        await memories.AddAsync(memory);
        await memories.SaveChangesAsync();

        var dto = await summaries.DraftAsync(
            ownerId,
            personal.Id,
            new FamilySafeSummaryRequest("Memory", memory.Id));

        dto.AiSharingEnabled.Should().BeFalse();
        dto.AiDraftAvailable.Should().BeFalse();
        dto.SuggestedSummary.Should().BeNull();
        dto.AiNote.Should().Contain("off");
    }

    [Fact]
    public async Task ShareAsync_Honors_ExcerptOverride_For_Family_Feed()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var memories = sp.GetRequiredService<IMemoryRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-safe-share";
        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var family = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(family);
        await archives.SaveChangesAsync();
        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        await memberships.SaveChangesAsync();

        var memory = Memory.Create(
            personal.Id,
            "Hard year",
            "The hospital diagnosis shook us, and private details stayed in the personal archive forever.");
        await memories.AddAsync(memory);
        await memories.SaveChangesAsync();

        const string safe = "We had a difficult year and leaned on family.";
        var created = await shares.ShareAsync(
            ownerId,
            personal.Id,
            new CreateStoryShareRequest("Memory", memory.Id, [family.Id], ExcerptOverride: safe));

        created.Should().ContainSingle();
        created[0].ExcerptSnapshot.Should().Be(safe);
        created[0].ExcerptSnapshot.Should().NotContain("hospital");
    }
}
