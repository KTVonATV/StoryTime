using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;

namespace StoryTime.Application.Tests;

public class SessionStoryServiceTests
{
    [Fact]
    public async Task Completing_a_real_session_creates_a_memory_in_the_list()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var people = sp.GetRequiredService<PersonService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var stories = sp.GetRequiredService<SessionStoryService>();

        var archive = await archives.CreateAsync("owner-28", new CreateArchiveRequest("Life of Sam", "Sam"));
        await people.CreateAsync(archive.Id, new CreatePersonRequest("Grandpa Joe"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · Seed interview"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant", "Tell me about a day that still matters."));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "In 1972 Grandpa Joe and I went fishing at Clear Lake. My father was named Robert."));

        var first = await stories.SaveAsync(archive.Id, conversation.Id);
        first.Should().NotBeNull();
        first!.Saved.Should().BeTrue();
        first.WasWorthSaving.Should().BeTrue();
        first.Story.Should().NotBeNull();
        first.Story!.Title.Should().NotBeNullOrWhiteSpace();
        first.Story.Title.Should().NotContain("claim");
        first.Story.People.Select(p => p.Name).Should().Contain(n => n.Contains("Robert") || n.Contains("Grandpa"));
        first.Story.PeriodLabel.Should().Contain("1972");

        var listed = await memories.ListAsync(archive.Id);
        listed.Should().Contain(m => m.Id == first.Story.MemoryId);
        listed.Should().Contain(m => m.SourceConversationId == conversation.Id);

        var again = await stories.SaveAsync(archive.Id, conversation.Id);
        again!.Story!.MemoryId.Should().Be(first.Story.MemoryId);
        listed = await memories.ListAsync(archive.Id);
        listed.Count(m => m.SourceConversationId == conversation.Id).Should().Be(1);
    }

    [Fact]
    public async Task Thin_session_does_not_save_unless_forced()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var stories = sp.GetRequiredService<SessionStoryService>();

        var archive = await archives.CreateAsync("owner-28b", new CreateArchiveRequest("Archive", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · Seed interview"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant", "Who are you?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "I'm done"));

        var skipped = await stories.SaveAsync(archive.Id, conversation.Id, force: false);
        skipped!.Saved.Should().BeFalse();
        skipped.WasWorthSaving.Should().BeFalse();
        skipped.Story.Should().BeNull();
        (await memories.ListAsync(archive.Id)).Should().BeEmpty();

        var forced = await stories.SaveAsync(archive.Id, conversation.Id, force: true);
        forced!.Saved.Should().BeTrue();
        forced.Story.Should().NotBeNull();
        (await memories.ListAsync(archive.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task Title_can_be_edited_on_the_saved_memory()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var stories = sp.GetRequiredService<SessionStoryService>();

        var archive = await archives.CreateAsync("owner-28c", new CreateArchiveRequest("Archive", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · Seed interview"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "We packed the QA-tester cabin and drove to Clear Lake before sunrise."));
        var saved = await stories.SaveAsync(archive.Id, conversation.Id);
        var updated = await memories.UpdateAsync(archive.Id, saved!.Story!.MemoryId, new UpdateMemoryRequest("Clear Lake sunrise"));
        updated!.Title.Should().Be("Clear Lake sunrise");
        (await memories.GetAsync(archive.Id, saved.Story.MemoryId))!.Title.Should().Be("Clear Lake sunrise");
    }

    [Fact]
    public async Task Save_returns_a_story_payload_for_typed_answers()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var stories = sp.GetRequiredService<SessionStoryService>();

        var archive = await archives.CreateAsync("owner-28-typed", new CreateArchiveRequest("Typed Life", "Ada"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · typed session"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant", "What day still matters?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "We typed this whole story about Clear Lake in 1972 with Grandpa Joe."));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "I'm done"));

        var saved = await stories.SaveAsync(archive.Id, conversation.Id);
        saved.Should().NotBeNull();
        saved!.Saved.Should().BeTrue();
        saved.Story.Should().NotBeNull();
        saved.Story!.MemoryId.Should().NotBe(Guid.Empty);
        saved.Story.Title.Should().NotBeNullOrWhiteSpace();
        (await memories.ListAsync(archive.Id)).Should().Contain(m => m.Id == saved.Story.MemoryId);
    }

    [Fact]
    public async Task Save_returns_story_before_background_enrichment()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var stories = sp.GetRequiredService<SessionStoryService>();

        var archive = await archives.CreateAsync("owner-28-fast", new CreateArchiveRequest("Fast Life", "Bea"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · typed finish"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant", "What still matters?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "QA finish-path Clear Lake evenings with family and lanterns on the water."));

        var saved = await stories.SaveAsync(archive.Id, conversation.Id);
        saved.Should().NotBeNull();
        saved!.Saved.Should().BeTrue();
        saved.Story.Should().NotBeNull();
        (await memories.ListAsync(archive.Id)).Should().Contain(m => m.Id == saved.Story!.MemoryId);

        await stories.EnrichSavedStoryAsync(archive.Id, conversation.Id);
        (await memories.ListAsync(archive.Id)).Count(m => m.SourceConversationId == conversation.Id).Should().Be(1);
    }

    // For #174
    [Fact]
    public async Task Typed_gate_choice_alone_does_not_save_a_story()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var stories = sp.GetRequiredService<SessionStoryService>();

        var archive = await archives.CreateAsync("owner-174a", new CreateArchiveRequest("Archive", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · typed session"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant", "Tell me about a day that still matters."));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "start a new one"));

        var skipped = await stories.SaveAsync(archive.Id, conversation.Id, force: false);
        skipped!.Saved.Should().BeFalse();
        skipped.WasWorthSaving.Should().BeFalse();
        skipped.Story.Should().BeNull();
        (await memories.ListAsync(archive.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task Typed_gate_choice_then_a_real_story_saves_without_the_choice()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var stories = sp.GetRequiredService<SessionStoryService>();

        var archive = await archives.CreateAsync("owner-174b", new CreateArchiveRequest("Archive", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Aria · typed session"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "Start a new one."));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant", "Tell me about a day that still matters."));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "We bought a new one in 1965 and drove it to Clear Lake."));

        var saved = await stories.SaveAsync(archive.Id, conversation.Id);
        saved!.Saved.Should().BeTrue();
        saved.WasWorthSaving.Should().BeTrue();
        saved.Story!.Title.Should().Contain("We bought a new one in 1965");
        saved.Story.Title.Should().NotContainEquivalentOf("start a new one");
        saved.Story.Content.Should().NotContainEquivalentOf("start a new one");
        saved.Story.Content.Should().Contain("drove it to Clear Lake");
    }
}
