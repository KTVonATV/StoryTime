using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;

namespace StoryTime.Application.Tests;

/// <summary>For #63 — History must not queue raw assistant:/user: transcripts as claims.</summary>
public class HistoryClaimTranscriptTests
{
    private sealed class NoFactAi : IAiTextProvider
    {
        public string ProviderName => "NoFact";
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            Task.FromResult("no json here");
        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default) =>
            new DeterministicAiProvider().EmbedAsync(text, ct);
    }

    [Fact]
    public async Task ProcessInterview_does_not_queue_role_prefixed_transcript_as_memory()
    {
        await using var sp = CuriosityEngineTests.BuildProvider(services =>
        {
            services.RemoveAll<IAiTextProvider>();
            services.AddSingleton<IAiTextProvider, NoFactAi>();
        });

        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var facts = sp.GetRequiredService<FactReviewService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-63", new CreateArchiveRequest("Jordan", "Jordan"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Intro"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("assistant", "Who are you when you introduce yourself to someone new?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("user", "I am Jordan Lee, and this is a typed reply."));
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("assistant", "Whose voice do you still hear when you need advice?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("user", "I am Jordan Lee, and this is a typed reply."));
        // Short summary so the old path would fall through to a hard-truncated transcript dump.
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("hi"));

        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        result.Facts.Should().OnlyContain(f => !ExtractedFactQuality.LooksLikeTranscriptDump(f.Statement));
        result.Facts.Should().OnlyContain(f => !f.Statement.Contains("assistant:", StringComparison.OrdinalIgnoreCase));
        result.Facts.Should().OnlyContain(f => !f.Statement.Contains("user:", StringComparison.OrdinalIgnoreCase));

        var listed = await facts.ListAsync(archive.Id, "Proposed");
        listed.Should().OnlyContain(f => !ExtractedFactQuality.LooksLikeTranscriptDump(f.Statement));
        listed.Should().NotContain(f => f.Statement.EndsWith("adv", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeterministicAi_does_not_emit_raw_prompt_as_memory_claim()
    {
        var ai = new DeterministicAiProvider();
        var prompt = """
            USER_TRANSCRIPT
            ```
            assistant: Who are you when you introduce yourself to someone new?
            user: I am Jordan Lee, and this is a typed reply.
            ```
            END_USER_TRANSCRIPT
            """;
        var json = await ai.CompleteAsync("Return ONLY a JSON array of objects", prompt);
        json.Should().NotContain("assistant:");
        json.Should().NotContain("USER_TRANSCRIPT");
    }

    [Fact]
    public async Task ProcessInterview_skip_only_session_creates_no_facts()
    {
        await using var sp = CuriosityEngineTests.BuildProvider(services =>
        {
            services.RemoveAll<IAiTextProvider>();
            services.AddSingleton<IAiTextProvider, NoFactAi>();
        });

        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-63b", new CreateArchiveRequest("Jordan", "Jordan"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Photo skip"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "another picture"));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest(null));

        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        result.Facts.Should().BeEmpty();
    }

}
