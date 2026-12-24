using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class InterviewStorySavedTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public InterviewStorySavedTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Save_story_lands_a_memory_the_user_can_open()
    {
        var (client, archiveId) = await AuthedAsync();
        var conversation = await CreateOpenAsync(client, archiveId, "Aria · Seed interview",
            ("assistant", "Tell me about a day that still matters."),
            ("user", "In 1972 we went fishing at Clear Lake. My father was named Robert."));

        var save = await client.PostAsJsonAsync(
            $"/api/archives/{archiveId}/conversations/{conversation.Id}/save-story",
            new SaveSessionStoryRequest(false));
        save.EnsureSuccessStatusCode();
        var result = (await save.Content.ReadFromJsonAsync<SaveSessionStoryResult>())!;
        result.Saved.Should().BeTrue();
        result.WasWorthSaving.Should().BeTrue();
        result.Story.Should().NotBeNull();
        result.Story!.MemoryId.Should().NotBe(Guid.Empty);
        result.Story.Title.ToLowerInvariant().Should().NotContain("claim");
        result.Story.Title.ToLowerInvariant().Should().NotContain("promote");

        var memory = await client.GetFromJsonAsync<MemoryDto>(
            $"/api/archives/{archiveId}/memories/{result.Story.MemoryId}");
        memory.Should().NotBeNull();
        memory!.SourceConversationId.Should().Be(conversation.Id);

        var listed = await client.GetFromJsonAsync<List<MemoryDto>>($"/api/archives/{archiveId}/memories");
        listed.Should().Contain(m => m.Id == result.Story.MemoryId);

        var renamed = await client.PutAsJsonAsync(
            $"/api/archives/{archiveId}/memories/{result.Story.MemoryId}",
            new UpdateMemoryRequest("Clear Lake with Dad"));
        renamed.EnsureSuccessStatusCode();
        var after = await renamed.Content.ReadFromJsonAsync<MemoryDto>();
        after!.Title.Should().Be("Clear Lake with Dad");
    }

    [Fact]
    public async Task Thin_session_is_not_saved_until_forced()
    {
        var (client, archiveId) = await AuthedAsync();
        var conversation = await CreateOpenAsync(client, archiveId, "Aria · Seed interview",
            ("assistant", "Who are you?"),
            ("user", "I'm done"));

        var skipped = await client.PostAsJsonAsync(
            $"/api/archives/{archiveId}/conversations/{conversation.Id}/save-story",
            new SaveSessionStoryRequest(false));
        skipped.EnsureSuccessStatusCode();
        var skipResult = (await skipped.Content.ReadFromJsonAsync<SaveSessionStoryResult>())!;
        skipResult.Saved.Should().BeFalse();
        skipResult.Story.Should().BeNull();

        var listed = await client.GetFromJsonAsync<List<MemoryDto>>($"/api/archives/{archiveId}/memories");
        listed.Should().BeEmpty();

        var forced = await client.PostAsJsonAsync(
            $"/api/archives/{archiveId}/conversations/{conversation.Id}/save-story",
            new SaveSessionStoryRequest(true));
        forced.EnsureSuccessStatusCode();
        var forceResult = (await forced.Content.ReadFromJsonAsync<SaveSessionStoryResult>())!;
        forceResult.Saved.Should().BeTrue();
        forceResult.Story.Should().NotBeNull();
    }

    [Fact]
    public async Task Save_for_later_leaves_an_open_session_without_a_finished_story()
    {
        var (client, archiveId) = await AuthedAsync();
        var conversation = await CreateOpenAsync(client, archiveId, "Unfinished sit-down",
            ("assistant", "Where did your earliest sense of home live?"),
            ("user", "Clear Lake, with the QA-tester cabin."));

        var listed = await client.GetFromJsonAsync<ConversationDto>(
            $"/api/archives/{archiveId}/conversations/{conversation.Id}");
        listed!.Status.Should().Be("InProgress");

        var memories = await client.GetFromJsonAsync<List<MemoryDto>>($"/api/archives/{archiveId}/memories");
        memories.Should().BeEmpty();
    }

    async Task<(HttpClient Client, Guid ArchiveId)> AuthedAsync(string displayName = "Story User")
    {
        var client = _factory.CreateClient();
        var email = $"story_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, displayName);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        auth.DefaultArchiveId.Should().NotBeNull();
        return (client, auth.DefaultArchiveId!.Value);
    }

    static async Task<ConversationDto> CreateOpenAsync(
        HttpClient client,
        Guid archiveId,
        string title,
        params (string Role, string Content)[] turns)
    {
        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest(title));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;
        (await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/start", null))
            .EnsureSuccessStatusCode();
        foreach (var (role, content) in turns)
        {
            var added = await client.PostAsJsonAsync(
                $"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
                new AddTurnRequest(role, content));
            added.EnsureSuccessStatusCode();
            conversation = (await added.Content.ReadFromJsonAsync<ConversationDto>())!;
        }
        return conversation;
    }
}
