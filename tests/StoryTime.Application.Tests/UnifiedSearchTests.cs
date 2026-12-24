using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Infrastructure.Ai;
using StoryTime.Domain.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Application.Services;
using StoryTime.Application.Validation;

namespace StoryTime.Application.Tests;

public class UnifiedSearchTests
{
    [Fact]
    public async Task Archive_Type_And_Decade_Facets_Narrow_And_Clear()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-31", new CreateArchiveRequest("Archive", "Pat"));
        await people.CreateAsync(archive.Id, new CreatePersonRequest("Grandpa Joe"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Fishing with Grandpa", "Lake trip with Grandpa Joe", Year: 1988));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Wedding", "Married at the campfire", Year: 1995, Significance: 9));

        var all = await search.SearchAsync(archive.Id, new SearchRequest("Grandpa campfire Wedding Fishing", 20));
        all.Should().NotBeEmpty();

        var peopleOnly = await search.SearchAsync(archive.Id, new SearchRequest("Grandpa", 20, EntityType: "people"));
        peopleOnly.Should().OnlyContain(h => h.EntityType.Equals("Person", StringComparison.OrdinalIgnoreCase));

        var events1990 = await search.SearchAsync(archive.Id, new SearchRequest("Wedding campfire", 20, EntityType: "events", Decade: 1990));
        events1990.Should().Contain(h => h.Title.Contains("Wedding", StringComparison.OrdinalIgnoreCase));
        events1990.Should().OnlyContain(h => h.Decade == 1990);

        var cleared = await search.SearchAsync(archive.Id, new SearchRequest("Wedding campfire", 20));
        cleared.Count.Should().BeGreaterThanOrEqualTo(events1990.Count);
    }

    [Fact]
    public async Task Family_Feeds_Scope_Finds_Shared_Stories()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var archiveRepo = sp.GetRequiredService<IArchiveRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var shares = sp.GetRequiredService<IStoryShareRepository>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var personal = await archives.CreateAsync("owner-31", new CreateArchiveRequest("Pat Archive", "Pat"));
        var familyArchive = Archive.Create("Campfire Kin", "owner-31", kind: ArchiveKind.Family);
        await archiveRepo.AddAsync(familyArchive);
        await memberships.AddAsync(FamilyMembership.CreateOwner(familyArchive.Id, "owner-31"));
        await archiveRepo.SaveChangesAsync();

        var memory = await memories.CreateAsync(personal.Id, new CreateMemoryRequest("Shared campfire night", "We told stories by the campfire."));
        var share = StoryShare.Create(personal.Id, "Memory", memory.Id, familyArchive.Id, "owner-31", memory.Title, "We told stories by the campfire.");
        await shares.AddAsync(share);
        await shares.SaveChangesAsync();

        var hits = await search.SearchAsync(
            personal.Id,
            new SearchRequest("campfire", 20, Scope: "family"),
            userId: "owner-31");

        hits.Should().Contain(h =>
            h.Title.Contains("campfire", StringComparison.OrdinalIgnoreCase)
            && h.FamilyArchiveId == familyArchive.Id);
    }

    [Fact]
    public async Task Family_Scope_With_Decade_Does_Not_Wipe_Share_Hits()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var archiveRepo = sp.GetRequiredService<IArchiveRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var shares = sp.GetRequiredService<IStoryShareRepository>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var personal = await archives.CreateAsync("owner-31", new CreateArchiveRequest("Pat Archive", "Pat"));
        var familyArchive = Archive.Create("Campfire Kin", "owner-31", kind: ArchiveKind.Family);
        await archiveRepo.AddAsync(familyArchive);
        await memberships.AddAsync(FamilyMembership.CreateOwner(familyArchive.Id, "owner-31"));
        await archiveRepo.SaveChangesAsync();

        var memory = await memories.CreateAsync(personal.Id, new CreateMemoryRequest("Shared campfire night", "We told stories by the campfire."));
        var share = StoryShare.Create(personal.Id, "Memory", memory.Id, familyArchive.Id, "owner-31", memory.Title, "We told stories by the campfire.");
        await shares.AddAsync(share);
        await shares.SaveChangesAsync();

        var withoutDecade = await search.SearchAsync(
            personal.Id,
            new SearchRequest("campfire", 20, Scope: "family"),
            userId: "owner-31");
        withoutDecade.Should().Contain(h =>
            h.Title.Contains("campfire", StringComparison.OrdinalIgnoreCase)
            && h.FamilyArchiveId == familyArchive.Id
            && h.Decade == null);

        // Decade chips are hidden for family, but a Decade on the request must not empty matches
        // (share snapshots always have Decade=null and FinalizeHits equality would wipe them).
        var withDecade = await search.SearchAsync(
            personal.Id,
            new SearchRequest("campfire", 20, Scope: "family", Decade: 1990),
            userId: "owner-31");
        withDecade.Should().Contain(h =>
            h.Title.Contains("campfire", StringComparison.OrdinalIgnoreCase)
            && h.FamilyArchiveId == familyArchive.Id);
        withDecade.Count.Should().Be(withoutDecade.Count);
    }

    [Fact]
    public async Task Media_And_Documents_Scopes_Return_Matching_Assets()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<MediaService>();
        var documents = sp.GetRequiredService<DocumentService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-31", new CreateArchiveRequest("Archive", "Pat"));
        await media.ImportLocalAsync(archive.Id, "photo-1", "Campfire sunset", "http://example/sunset.jpg", new DateTimeOffset(1998, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await documents.CreateAsync(archive.Id, new CreateDocumentRequest("Campfire recipe", "Note", "Grandpa's chili by the fire"));

        var mediaHits = await search.SearchAsync(archive.Id, new SearchRequest("Campfire sunset", 10, Scope: "media"));
        mediaHits.Should().Contain(h => h.Title.Contains("Campfire", StringComparison.OrdinalIgnoreCase));
        mediaHits.Should().OnlyContain(h => h.EntityType.Equals(nameof(Domain.Entities.MediaAsset), StringComparison.OrdinalIgnoreCase)
            || h.EntityType.Equals("MediaAsset", StringComparison.OrdinalIgnoreCase));

        var docHits = await search.SearchAsync(archive.Id, new SearchRequest("recipe chili", 10, Scope: "documents"));
        docHits.Should().Contain(h => h.Title.Contains("recipe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Ask_Your_Archive_Returns_Cited_Story_Snippets()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-31", new CreateArchiveRequest("Archive", "Pat"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Fishing with Grandpa", "Every summer Grandpa took me fishing at Clear Lake."));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Lake stories"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "Grandpa and I caught bluegill at Clear Lake in 1988."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Clear Lake with Grandpa"));

        var asked = await search.AskAsync(archive.Id, new AskArchiveRequest("Tell me about Grandpa and Clear Lake"));
        asked.Found.Should().BeTrue();
        asked.Citations.Should().NotBeEmpty();
        asked.Citations.Should().Contain(c =>
            c.Title.Contains("Grandpa", StringComparison.OrdinalIgnoreCase)
            || c.Snippet.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase)
            || c.Snippet.Contains("Grandpa", StringComparison.OrdinalIgnoreCase));
        asked.Answer.Should().NotBeNullOrWhiteSpace();
        asked.Answer.Should().Contain("[1]");
        asked.Citations.Should().OnlyContain(c =>
            !c.Snippet.Contains("assistant:", StringComparison.OrdinalIgnoreCase)
            && !c.Snippet.Contains("user:", StringComparison.OrdinalIgnoreCase));
        // Deterministic compose must stay grounded — never invent a life biography.
        asked.Answer.Should().NotContain("Evidence-grounded draft");
        asked.Answer.Should().NotContain("--- ARCHIVE_EXCERPTS ---");

        var empty = await search.AskAsync(archive.Id, new AskArchiveRequest("quantum flux capacitor schematics"));
        empty.Found.Should().BeFalse();
        empty.Suggestions.Should().NotBeNullOrEmpty();
        empty.Answer.Should().NotContain("Based on the Life Graph");
    }

    [Fact]
    public async Task AskArchive_Unsupported_Question_Returns_NearMiss_Citations_Without_Inventing()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-57", new CreateArchiveRequest("Archive", "Pat"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Fishing with Grandpa",
            "Every summer Grandpa took me fishing at Clear Lake."));

        // Unrelated topic: retrieval may surface near-miss lake stories via broad seeding,
        // but Ask must not invent a supported answer.
        var asked = await search.AskAsync(archive.Id, new AskArchiveRequest(
            "What was the exact recipe for Martian hydroponic wheat bread?"));
        asked.Found.Should().BeFalse();
        asked.Answer.Should().NotBeNullOrWhiteSpace();
        asked.Answer.ToLowerInvariant().Should().NotContain("hydroponic");
        asked.Answer.Should().NotContain("Evidence-grounded draft");
        // Near-miss citations are OK when something was retrieved; inventing claims is not.
        if (asked.Citations.Count > 0)
        {
            asked.Citations.Should().OnlyContain(c =>
                !c.Snippet.Contains("assistant:", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task AskArchive_Includes_Photo_Citation_When_Media_Matches()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<MediaService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-57-media", new CreateArchiveRequest("Archive", "Pat"));
        await media.ImportLocalAsync(
            archive.Id,
            "photo-lake-1",
            "Clear Lake dock sunrise",
            "http://example/clear-lake.jpg",
            new DateTimeOffset(1988, 6, 1, 0, 0, 0, TimeSpan.Zero));

        var asked = await search.AskAsync(archive.Id, new AskArchiveRequest("Show photos of Clear Lake"));
        asked.Found.Should().BeTrue();
        asked.Citations.Should().Contain(c =>
            c.EntityType.Contains("Media", StringComparison.OrdinalIgnoreCase)
            || c.Title.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase)
            || c.Snippet.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SearchRequest_Validator_Accepts_Scopes_And_Rejects_Unknown()
    {
        var validator = new SearchRequestValidator();
        (await validator.ValidateAsync(new SearchRequest("q", Scope: "family"))).IsValid.Should().BeTrue();
        (await validator.ValidateAsync(new SearchRequest("q", Scope: "nope"))).IsValid.Should().BeFalse();
        (await new AskArchiveRequestValidator().ValidateAsync(new AskArchiveRequest("What happened?"))).IsValid.Should().BeTrue();
        (await new AskArchiveRequestValidator().ValidateAsync(new AskArchiveRequest(""))).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task Search_Skips_Empty_Photo_Conversations_And_Dedupes_Family_Noise()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-60", new CreateArchiveRequest("Archive", "Jordan"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "My family gathered at Hometown",
            "My family gathered at Hometown on a warm summer afternoon, and we spent the day laughing together in the yard.",
            Year: 1998));

        // Untold photo interviews: title matches "family" but body is empty — must not flood results.
        for (var i = 0; i < 5; i++)
            await conversations.CreateAsync(archive.Id, new CreateConversationRequest($"Photo: Family gathering 1998"));

        var told = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Photo: Family gathering 1998"));
        await conversations.AddTurnAsync(archive.Id, told.Id, new AddTurnRequest("user",
            "We posed on the porch for the family gathering in 1998."));
        await conversations.CompleteAsync(archive.Id, told.Id, new CompleteConversationRequest("Family gathering on the porch"));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("Tell me every story involving family", 20));
        hits.Should().Contain(h => h.Title.Contains("Hometown", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("Hometown", StringComparison.OrdinalIgnoreCase));
        hits.Where(h => h.EntityType.Equals("Conversation", StringComparison.OrdinalIgnoreCase))
            .Should().OnlyContain(h => !string.IsNullOrWhiteSpace(h.Snippet));
        hits.Count(h => h.Title.Contains("Photo: Family gathering 1998", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(h.Snippet))
            .Should().Be(0);
    }

    [Fact]
    public async Task Search_Snippets_Strip_Raw_Markdown()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var narratives = sp.GetRequiredService<INarrativeRepository>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-60", new CreateArchiveRequest("Archive", "Jordan"));
        await narratives.AddAsync(Narrative.Create(
            archive.Id,
            NarrativeKind.Memoir,
            "QA Retest Memoir",
            "**A Life of Validation and Love** As I sit down to write my memoir, I am filled with a sense of nostalgia and gratitude.",
            audience: "Family"));
        await narratives.SaveChangesAsync();

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("QA Retest Memoir validation love", 10));
        hits.Should().Contain(h => h.Title.Contains("QA Retest Memoir", StringComparison.OrdinalIgnoreCase));
        hits.Should().OnlyContain(h => !h.Snippet.Contains("**", StringComparison.Ordinal));
        hits.First(h => h.Title.Contains("QA Retest Memoir", StringComparison.OrdinalIgnoreCase))
            .Snippet.Should().Contain("A Life of Validation and Love");
    }

    [Fact]
    public async Task Fishing_Trip_Query_Finds_Lake_Stories_Via_Semantic_Pool()
    {
        await using var sp = CuriosityEngineTests.BuildProvider(s =>
        {
            s.RemoveAll<IAiTextProvider>();
            s.AddSingleton<IAiTextProvider, LakeTripEmbeddingAi>();
        });
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-60", new CreateArchiveRequest("Archive", "Jordan"));
        // No "fishing" token — the charter example must still reach lake/trip stories via semantic candidates.
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Lake day with Mom",
            "We swam until dusk at Clear Lake. Mom packed sandwiches and we listened to the loons.",
            Year: 1995));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest(
            "Clear Lake summers",
            "Elena and Jordan spent summers swimming until dusk.",
            Year: 1995,
            Significance: 8));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Unrelated school day",
            "Dad walked me to the bus stop on the first day of school.",
            Year: 1992));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("Show every fishing trip", 10));
        hits.Should().Contain(h =>
            h.Title.Contains("Lake", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase));
        hits.Should().NotContain(h => h.Title.Contains("school", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Fishing_Trip_Query_Surfaces_Lake_Despite_Unrelated_Trip_Hit()
    {
        await using var sp = CuriosityEngineTests.BuildProvider(s =>
        {
            s.RemoveAll<IAiTextProvider>();
            s.AddSingleton<IAiTextProvider, LakeTripEmbeddingAi>();
        });
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-60b", new CreateArchiveRequest("Archive", "Jordan"));
        // Lexical hit on "trip" that must not starve the semantic pool.
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Midwest road trip",
            "We packed snacks for a long road trip across Iowa with the radio on.",
            Year: 2004));
        // Clear Lake story with neither "fishing" nor "trip" — only reachable via lexical-zero semantic slots.
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Clear Lake dusk",
            "We swam until dusk at Clear Lake. Mom packed sandwiches and we listened to the loons.",
            Year: 1995));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("Show every fishing trip", 10));
        hits.Should().Contain(h =>
            h.Title.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase));
    }


    [Fact]
    public async Task Fishing_Trip_Query_Finds_Lake_Without_Special_Embeddings()
    {
        // Production Deterministic / weak bag-of-words embeddings score fishing↔lake at ~0.
        // Related-term expansion must still surface lake stories for the charter example.
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-60c", new CreateArchiveRequest("Archive", "Jordan"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Lake day with Mom",
            "We swam until dusk at Clear Lake. Mom packed sandwiches and we listened to the loons.",
            Year: 1995));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest(
            "Clear Lake summers",
            "Elena and Jordan spent summers swimming until dusk.",
            Year: 1995,
            Significance: 8));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Unrelated school day",
            "Dad walked me to the bus stop on the first day of school.",
            Year: 1992));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("Show every fishing trip", 10));
        hits.Should().Contain(h =>
            h.Title.Contains("Lake", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("swimming", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("swam", StringComparison.OrdinalIgnoreCase));
        hits.Should().NotContain(h => h.Title.Contains("school", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Search_Snippets_Strip_Assistant_User_Role_Prefixes()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-60d", new CreateArchiveRequest("Archive", "Jordan"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · Seed Interview"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant",
            "Who is in this picture, and what was happening that day at Hometown?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "My family gathered at Hometown on a warm summer afternoon, and we spent the day laughing."));
        // Empty summary so the search snippet comes from the role-prefixed Transcript.
        await conversations.CompleteAsync(archive.Id, conversation.Id,
            new CompleteConversationRequest(null));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("Tell me every story involving family", 20));
        var conversationHits = hits.Where(h => h.EntityType.Equals("Conversation", StringComparison.OrdinalIgnoreCase)).ToList();
        conversationHits.Should().NotBeEmpty();
        conversationHits.Should().OnlyContain(h =>
            !h.Snippet.Contains("assistant:", StringComparison.OrdinalIgnoreCase)
            && !h.Snippet.Contains("user:", StringComparison.OrdinalIgnoreCase));
        conversationHits.Should().Contain(h =>
            h.Snippet.Contains("family", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("Hometown", StringComparison.OrdinalIgnoreCase)
            || h.Snippet.Contains("porch", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SearchText_Strips_Role_Prefixes_And_Expands_Fishing_Tokens()
    {
        var snippet = SearchText.PlainSnippet(
            "assistant: Who is in this picture?\nuser: We swam at Clear Lake with family.\nassistant: What happened next?");
        snippet.Should().NotContain("assistant:");
        snippet.Should().NotContain("user:");
        snippet.Should().Contain("Clear Lake");
        snippet.Should().Contain("Who is in this picture");

        var inline = SearchText.PlainSnippet(
            "assistant: Tell me about a time you moved house. user: I remember painting the porch with my dad. assistant: Was the porch yours?");
        inline.Should().NotContain("assistant:");
        inline.Should().NotContain("user:");
        inline.Should().Contain("painting the porch");

        var tokens = SearchText.Tokens("Show every fishing trip");
        tokens.Should().Contain(t => t.Equals("fishing", StringComparison.OrdinalIgnoreCase));
        tokens.Should().Contain(t => t.Equals("lake", StringComparison.OrdinalIgnoreCase));
        tokens.Should().Contain(t => t.Equals("swim", StringComparison.OrdinalIgnoreCase)
            || t.Equals("swimming", StringComparison.OrdinalIgnoreCase)
            || t.Equals("swam", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Maps fishing/trip queries onto the same embedding axis as lake/swim stories.</summary>
    private sealed class LakeTripEmbeddingAi : IAiTextProvider
    {
        public string ProviderName => "LakeTripTest";

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            Task.FromResult("test");

        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
        {
            var t = text.ToLowerInvariant();
            var v = new float[8];
            if (ContainsAny(t, "fishing", "trip", "lake", "swim", "swam", "swimming", "loon"))
                v[0] = 1f;
            if (ContainsAny(t, "school", "bus"))
                v[1] = 1f;
            var norm = MathF.Sqrt(v.Sum(x => x * x));
            if (norm > 0)
            {
                for (var i = 0; i < v.Length; i++)
                    v[i] /= norm;
            }
            return Task.FromResult(v);
        }

        static bool ContainsAny(string text, params string[] needles) =>
            needles.Any(n => text.Contains(n, StringComparison.Ordinal));
    }
}
