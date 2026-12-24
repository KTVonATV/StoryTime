using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Tests;

public class UiLabelCopyTests
{
    [Fact]
    public async Task ProcessInterview_creates_plain_language_domain_gaps()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Life of Sam", "Sam"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Childhood"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "In 1972 my father was named Robert and we went fishing every summer near the lake."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Fishing with dad"));

        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);

        result.NewGaps.Should().NotBeEmpty();
        result.NewGaps.Should().OnlyContain(g =>
            !g.Topic.Contains("Sparse domain", StringComparison.OrdinalIgnoreCase));
        result.NewGaps.Should().Contain(g =>
            g.Topic == KnowledgeGapCopy.SparseDomainTopic("relationships"));
    }

    [Fact]
    public async Task Coverage_queue_humanizes_legacy_sparse_domain_topics()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();
        var queue = sp.GetRequiredService<KnowledgeGapService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Life of Sam", "Sam"));
        await gaps.AddAsync(KnowledgeGap.Create(
            archive.Id,
            "Sparse domain: relationships",
            "The Life Graph has limited relationships coverage (13 %).",
            KnowledgeGapPriority.Medium,
            "How did your closest relationship begin? What happened that day?"));
        await gaps.SaveChangesAsync();

        var dto = await queue.GetQueueAsync(archive.Id);
        dto.Next.Should().NotBeNull();
        dto.Next!.Topic.Should().Be("Your closest relationships");
        dto.Next.Topic.Should().NotContain("Sparse");
        dto.Active.Should().Contain(g => g.Topic == "Your closest relationships");
    }

    [Fact]
    public async Task ProcessInterview_twice_keeps_a_single_conversations_gap()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Life of Sam", "Sam"));

        async Task ProcessAsync(string title, string turn)
        {
            var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest(title));
            await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", turn));
            await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest(title));
            await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        }

        await ProcessAsync("Childhood",
            "In 1972 my father was named Robert and we went fishing every summer near the lake.");
        await ProcessAsync("School",
            "In 1980 I started high school and made friends in the marching band.");

        var open = await gaps.ListOpenAsync(archive.Id);
        var conversationsTopic = KnowledgeGapCopy.SparseDomainTopic("conversations");
        // Two completed interviews stay well under the conversations coverage floor (25).
        open.Count(g => string.Equals(
                KnowledgeGapCopy.HumanizeTopic(g.Topic),
                conversationsTopic,
                StringComparison.OrdinalIgnoreCase))
            .Should().Be(1, "Stories still untold must not be re-queued on every interview");
        open.Should().Contain(g => g.Topic == conversationsTopic);
    }

    [Fact]
    public async Task ProcessInterview_respects_legacy_sparse_domain_conversations_gap()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var gapRepo = sp.GetRequiredService<IKnowledgeGapRepository>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Life of Sam", "Sam"));
        await gapRepo.AddAsync(KnowledgeGap.Create(
            archive.Id,
            "Sparse domain: conversations",
            "The Life Graph has limited conversations coverage (4 %).",
            KnowledgeGapPriority.Medium,
            CuriosityEngine.SuggestDomainQuestion("conversations")));
        await gapRepo.SaveChangesAsync();

        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Childhood"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "In 1972 my father was named Robert and we went fishing every summer near the lake."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Fishing with dad"));
        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);

        result.NewGaps.Should().NotContain(g =>
            string.Equals(g.Topic, KnowledgeGapCopy.SparseDomainTopic("conversations"), StringComparison.OrdinalIgnoreCase));

        var open = await gapRepo.ListOpenAsync(archive.Id);
        open.Count(g => string.Equals(
                KnowledgeGapCopy.HumanizeTopic(g.Topic),
                KnowledgeGapCopy.SparseDomainTopic("conversations"),
                StringComparison.OrdinalIgnoreCase))
            .Should().Be(1);
    }
}
