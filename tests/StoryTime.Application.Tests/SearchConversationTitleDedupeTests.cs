using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;

namespace StoryTime.Application.Tests;

/// <summary>#73: sessions with the same generated title must stay separate, distinguishable rows; only true same-id duplicates collapse.</summary>
public class SearchConversationTitleDedupeTests
{
    static async Task<Guid> SeedInterviewAsync(ConversationService conversations, Guid archiveId, string title, string userText)
    {
        var c = await conversations.CreateAsync(archiveId, new CreateConversationRequest(title));
        await conversations.AddTurnAsync(archiveId, c.Id, new AddTurnRequest("assistant", "Tell me about a time you moved house."));
        await conversations.AddTurnAsync(archiveId, c.Id, new AddTurnRequest("user", userText));
        await conversations.CompleteAsync(archiveId, c.Id, new CompleteConversationRequest(userText));
        return c.Id;
    }

    [Fact]
    public async Task Distinct_sessions_with_the_same_title_stay_as_distinguishable_rows()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var search = sp.GetRequiredService<SemanticSearchService>();
        var archive = await archives.CreateAsync("owner-73", new CreateArchiveRequest("Archive", "Jordan"));

        var topics = new[] { "the lake house", "grandpa's workshop", "the county fair", "moving to Denver", "our first dog" };
        var ids = new List<Guid>();
        foreach (var topic in topics)
            ids.Add(await SeedInterviewAsync(conversations, archive.Id, "Aria · Seed interview",
                $"My family spent summers at {topic}, and we talked about it for years."));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("family", 30));
        var seed = hits.Where(h => h.EntityType.Equals("Conversation", StringComparison.OrdinalIgnoreCase)
                                   && h.Title == "Aria · Seed interview").ToList();

        // Five separate sessions are five rows (not collapsed by their shared title).
        seed.Select(h => h.EntityId).Should().BeEquivalentTo(ids);
        // Each row carries its session date and a snippet of its own, so they are distinguishable.
        seed.Should().OnlyContain(h => h.At != null);
        seed.Select(h => h.Snippet).Should().OnlyHaveUniqueItems();

        var rows = SearchResultDisplay.DistinctHits(hits)
            .Where(h => h.EntityType.Equals("Conversation", StringComparison.OrdinalIgnoreCase)
                        && h.Title == "Aria · Seed interview").ToList();
        rows.Should().HaveCount(5);
    }

    [Fact]
    public async Task A_true_duplicate_with_the_same_entity_id_shows_once()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var search = sp.GetRequiredService<SemanticSearchService>();
        var archive = await archives.CreateAsync("owner-73c", new CreateArchiveRequest("Archive", "Jordan"));

        for (var i = 0; i < 3; i++)
            await SeedInterviewAsync(conversations, archive.Id, "Aria · Seed interview", $"Family story number {i} about the old farm.");

        var hits = (await search.SearchAsync(archive.Id, new SearchRequest("family", 30))).ToList();
        var first = hits.First(h => h.EntityType.Equals("Conversation", StringComparison.OrdinalIgnoreCase));

        // The same session listed twice (same type + id) is one row; the other sessions are untouched.
        var withDuplicate = hits.Concat([first with { Score = first.Score - 0.1 }]).ToList();
        var rows = SearchResultDisplay.DistinctHits(withDuplicate)
            .Where(h => h.EntityType.Equals("Conversation", StringComparison.OrdinalIgnoreCase)).ToList();
        rows.Count(h => h.EntityId == first.EntityId).Should().Be(1);
        rows.Should().HaveCount(3);
    }

    [Fact]
    public async Task Non_conversation_hits_are_not_collapsed_by_title()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var search = sp.GetRequiredService<SemanticSearchService>();
        var archive = await archives.CreateAsync("owner-73b", new CreateArchiveRequest("Archive", "Jordan"));

        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Family picnic", "Family picnic by the lake in June.", Year: 1990));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Family picnic", "Family picnic at the park in July.", Year: 1992));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("family picnic", 30));
        SearchResultDisplay.DistinctHits(hits)
            .Count(h => h.EntityType.Equals("Memory", StringComparison.OrdinalIgnoreCase) && h.Title == "Family picnic")
            .Should().Be(2);
    }
}
