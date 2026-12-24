using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Tests;

public class CoveragePromptsTests
{
    [Fact]
    public void SelectThinDecades_OnlyFlagsHolesInsideDatedSpan()
    {
        var coverage = new Dictionary<string, double>
        {
            ["1940s"] = 0,
            ["1950s"] = 0,
            ["1960s"] = 0.8,
            ["1970s"] = 0.1,
            ["1980s"] = 0.7,
            ["1990s"] = 0,
            ["2000s"] = 0,
            ["2010s"] = 0,
            ["2020s"] = 0
        };

        var thin = CuriosityEngine.SelectThinDecades(coverage);
        thin.Select(t => t.Key).Should().Contain("1970s");
        // Far-empty decades outside the span (+/- 1) should not all appear as nags.
        thin.Select(t => t.Key).Should().NotContain("1940s");
        thin.Select(t => t.Key).Should().NotContain("2010s");
    }

    [Fact]
    public void SelectThinDecades_EmptyArchive_ReturnsNone()
    {
        var coverage = Enumerable.Range(1940, 9).ToDictionary(d => $"{d}s", _ => 0.0);
        CuriosityEngine.SelectThinDecades(coverage).Should().BeEmpty();
    }

    [Fact]
    public void SelectThinDomains_RequiresSomeSubstanceElsewhere()
    {
        var allThin = new Dictionary<string, double>
        {
            ["people"] = 0.05,
            ["events"] = 0.05,
            ["memories"] = 0.05,
            ["beliefs"] = 0.05,
            ["conversations"] = 0.05,
            ["relationships"] = 0.05
        };
        CuriosityEngine.SelectThinDomains(allThin).Should().BeEmpty();

        var uneven = new Dictionary<string, double>
        {
            ["people"] = 0.9,
            ["events"] = 0.1,
            ["memories"] = 0.8,
            ["beliefs"] = 0.05,
            ["conversations"] = 0.7,
            ["relationships"] = 0.2
        };
        var thin = CuriosityEngine.SelectThinDomains(uneven);
        thin.Select(t => t.Key).Should().Contain("events");
        thin.Select(t => t.Key).Should().Contain("beliefs");
        thin.Select(t => t.Key).Should().NotContain("people");
    }

    [Fact]
    public async Task Refresh_CreatesRelativeDecadeGap_AndEvenCoverageStopsNagging()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-cov-1", new CreateArchiveRequest("Life of Ada", "Ada"));

        // Empty → no decade nag flood
        var empty = await engine.RefreshCoveragePromptsAsync(archive.Id);
        empty.MissingDecades.Should().BeEmpty();
        (await gaps.ListOpenAsync(archive.Id)).Count(g => g.Topic.Contains("decade", StringComparison.OrdinalIgnoreCase))
            .Should().Be(0);

        // Dated span 1960s + 1980s — 1970s should surface
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("School play", "I forgot my lines.", Year: 1965));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("First apartment", "Painted the kitchen yellow.", Year: 1982));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Graduation", "Walked the stage.", Year: 1968, Category: "Education", Significance: 8));

        var prompts = await engine.RefreshCoveragePromptsAsync(archive.Id);
        prompts.MissingDecades.Should().Contain(p => p.Label.Contains("1970"));
        prompts.MissingDecades.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.NextPrompt));
        prompts.MissingDecades.Should().OnlyContain(p => p.InterviewPath != null && p.InterviewPath.Contains(p.GapId.ToString("D")));

        // Fill 1970s enough that the decade gap can auto-resolve on refresh
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Lake cabin", "Dad taught me to fish.", Year: 1972));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Porch paint", "The roller stuck.", Year: 1974));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Bike race", "Around the block.", Year: 1976));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Camp songs", "We sang until dark.", Year: 1978));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Fair night", "Won a blue ribbon.", Year: 1979));

        var after = await engine.RefreshCoveragePromptsAsync(archive.Id);
        after.MissingDecades.Should().NotContain(p => p.Label == "1970s");
    }

    [Fact]
    public async Task Refresh_DoesNotDuplicateOpenDecadeGaps()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-cov-2", new CreateArchiveRequest("Life of Sam", "Sam"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("A", "Story a", Year: 1960));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("B", "Story b", Year: 1980));

        await engine.RefreshCoveragePromptsAsync(archive.Id);
        await engine.RefreshCoveragePromptsAsync(archive.Id);
        var decadeGaps = (await gaps.ListOpenAsync(archive.Id))
            .Where(g => g.Topic.Contains("decade", StringComparison.OrdinalIgnoreCase))
            .ToList();
        decadeGaps.GroupBy(g => g.RelatedYear).Should().OnlyContain(g => g.Count() == 1);
    }
}
