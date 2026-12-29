using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Tests;

public class MemorySuggestionServiceTests
{
    [Fact]
    public async Task Suggest_Offers_Title_And_Tags_Without_Overwriting()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var suggestions = sp.GetRequiredService<MemorySuggestionService>();

        var archive = await archives.CreateAsync("owner-58", new CreateArchiveRequest("Archive", "Pat"));
        var grandpa = Domain.Entities.Person.Create(archive.Id, "Grandpa Lee");
        await people.AddAsync(grandpa);
        await people.SaveChangesAsync();

        var memory = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Untitled",
            "Every summer Grandpa Lee took me fishing at Clear Lake until the sun went down."));

        var dto = await suggestions.SuggestAsync(archive.Id, memory.Id);
        dto.TitleLooksGeneric.Should().BeTrue();
        dto.SuggestedTitle.Should().NotBeNullOrWhiteSpace();
        dto.SuggestedTitle.Should().NotBe("Untitled");
        dto.Tags.Should().Contain(t => t.Kind == "person" && t.Label.Contains("Grandpa", StringComparison.OrdinalIgnoreCase));
        dto.Tags.Should().Contain(t => t.Kind == "theme" && t.Label == "Outdoors");

        // Original title untouched until Accept.
        var still = await memories.GetAsync(archive.Id, memory.Id);
        still!.Title.Should().Be("Untitled");
    }

    [Fact]
    public async Task Accept_Applies_Title_Themes_And_People_Only_When_Confirmed()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var suggestions = sp.GetRequiredService<MemorySuggestionService>();

        var archive = await archives.CreateAsync("owner-58b", new CreateArchiveRequest("Archive", "Pat"));
        var memory = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Memory",
            "We camped by Clear Lake in 1988 with family."));

        var updated = await suggestions.AcceptAsync(
            archive.Id,
            memory.Id,
            new AcceptMemorySuggestionsRequest(
                Title: "Camping at Clear Lake",
                ThemeTags: ["Outdoors", "Family"],
                AddPersonNames: ["Jordan"],
                Year: 1988));

        updated.Title.Should().Be("Camping at Clear Lake");
        updated.PeriodLabel.Should().Contain("1988");
        updated.Topics.Should().Contain(t => t.Contains("Outdoors", StringComparison.OrdinalIgnoreCase));
        updated.PersonNames.Should().Contain(n => n.Contains("Jordan", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Suggest_Finds_NearDuplicate_And_Merge_Keeps_Audit_Trail()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var evidence = sp.GetRequiredService<IEvidenceRepository>();
        var suggestions = sp.GetRequiredService<MemorySuggestionService>();

        var archive = await archives.CreateAsync("owner-58c", new CreateArchiveRequest("Archive", "Pat"));
        var a = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Fishing with Grandpa",
            "Every summer Grandpa took me fishing at Clear Lake. We caught bluegill until dusk."));
        var b = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Fishing with Grandpa again",
            "Every summer Grandpa took me fishing at Clear Lake. We caught bluegill until the sun set."));

        var dto = await suggestions.SuggestAsync(archive.Id, a.Id);
        dto.Duplicates.Should().Contain(d => d.OtherMemoryId == b.Id);

        var merged = await suggestions.MergeAsync(
            archive.Id,
            new MergeMemoriesRequest(a.Id, b.Id, IncludeSecondaryContent: true));

        merged.Primary.Id.Should().Be(a.Id);
        merged.MergedAwayMemoryId.Should().Be(b.Id);
        merged.Primary.Content.Should().Contain("Also told this way");
        (await memories.GetAsync(archive.Id, b.Id)).Should().BeNull();

        var trail = await evidence.ListForTargetAsync(archive.Id, "Memory", a.Id);
        trail.Should().Contain(e => e.SourceType == "MemoryMerge");
    }

    [Fact]
    public async Task Merge_Keeps_The_Recordings_Of_Both_Memories()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archive = await sp.GetRequiredService<ArchiveService>().CreateAsync("owner-rec", new CreateArchiveRequest("Archive", "Pat"));
        var memories = sp.GetRequiredService<MemoryService>();
        Task<MemoryDto> Import(string name) => memories.ImportRecordingAsync(archive.Id, new CreateMemoryRequest(name, "Imported."),
            name, (".mp3", "audio/mpeg"), new MemoryStream([1, 2, 3]));
        var a = await Import("a.mp3");
        var b = await Import("b.mp3");

        await sp.GetRequiredService<MemorySuggestionService>().MergeAsync(archive.Id, new MergeMemoriesRequest(a.Id, b.Id));

        var recordings = (await memories.GetDetailAsync(archive.Id, a.Id))!.Recordings!;
        recordings.Select(r => r.FileName).Should().Equal("a.mp3", "b.mp3");
        foreach (var recording in recordings)
            (await memories.OpenRecordingAsync(archive.Id, a.Id, recording.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Merge_Calls_Out_Period_Conflicts_Without_Averaging()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var suggestions = sp.GetRequiredService<MemorySuggestionService>();

        var archive = await archives.CreateAsync("owner-58d", new CreateArchiveRequest("Archive", "Pat"));
        var a = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Lake weekend",
            "We spent the weekend at Clear Lake with the whole family laughing on the dock.",
            Year: 1988));
        var b = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Lake weekend retold",
            "We spent the weekend at Clear Lake with the whole family laughing on the dock until night.",
            Year: 1992));

        var dto = await suggestions.SuggestAsync(archive.Id, a.Id);
        var dup = dto.Duplicates.Should().ContainSingle(d => d.OtherMemoryId == b.Id).Subject;
        dup.Conflicts.Should().Contain(c => c.Contains("1988") && c.Contains("1992"));

        var merged = await suggestions.MergeAsync(
            archive.Id,
            new MergeMemoriesRequest(a.Id, b.Id, PreferPrimaryPeriod: true));
        merged.Notes.Should().Contain(n => n.Contains("1988") || n.Contains("period", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Different periods"));
        merged.Primary.PeriodLabel.Should().Contain("1988");
    }
}
