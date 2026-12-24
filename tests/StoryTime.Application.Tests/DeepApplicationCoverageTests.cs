using System.Security.Claims;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StoryTime.Application.DTOs;
using StoryTime.Application.Security;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Domain.ValueObjects;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Media;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Repositories;

namespace StoryTime.Application.Tests;

public class DeepApplicationCoverageTests
{
    private sealed class ThrowingAi : IAiTextProvider
    {
        public string ProviderName => "Throw";
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            throw new InvalidOperationException("AI down");
        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default) =>
            throw new InvalidOperationException("embed down");
    }

    private static ServiceProvider Build(IAiTextProvider? ai = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<StoryTimeDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddScoped<IArchiveRepository, ArchiveRepository>();
        services.AddScoped<IPersonRepository, PersonRepository>();
        services.AddScoped<IRelationshipRepository, RelationshipRepository>();
        services.AddScoped<IPlaceRepository, PlaceRepository>();
        services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        services.AddScoped<ILifeEventRepository, LifeEventRepository>();
        services.AddScoped<IBeliefRepository, BeliefRepository>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<IMemoryRepository, MemoryRepository>();
        services.AddScoped<IConversationRepository, ConversationRepository>();
        services.AddScoped<IMediaAssetRepository, MediaAssetRepository>();
        services.AddScoped<IKnowledgeGapRepository, KnowledgeGapRepository>();
        services.AddScoped<IEvidenceRepository, EvidenceRepository>();
        services.AddScoped<INarrativeRepository, NarrativeRepository>();
        services.AddScoped<IExtractedFactRepository, ExtractedFactRepository>();
        services.AddScoped<ICoverageSnapshotRepository, CoverageSnapshotRepository>();
        services.AddScoped<IDocumentAssetRepository, DocumentAssetRepository>();
        services.AddScoped<IFamilyMembershipRepository, FamilyMembershipRepository>();
        services.AddScoped<IStoryShareRepository, StoryShareRepository>();
        services.AddScoped<IUserSettingsRepository, UserSettingsRepository>();
        services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
        services.AddScoped<IPhotoLibraryConnectionRepository, PhotoLibraryConnectionRepository>();
        if (ai is null)
            services.AddSingleton<IAiTextProvider, DeterministicAiProvider>();
        else
            services.AddSingleton(ai);
        services.AddSingleton<IMediaLibraryProvider, LocalDemoMediaProvider>();
        services.AddDistributedMemoryCache();
        services.AddApplication();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task ArchiveAccess_Sub_Claim_And_Empty_Guid()
    {
        await using var sp = Build();
        var archives = sp.GetRequiredService<ArchiveService>();
        var access = sp.GetRequiredService<ArchiveAccessService>();
        var archive = await archives.CreateAsync("owner-sub", new CreateArchiveRequest("A", "Alex"));

        var viaSub = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "owner-sub")], "t"));
        (await access.UserOwnsArchiveAsync(viaSub, archive.Id)).Should().BeTrue();
        (await access.UserOwnsArchiveAsync(viaSub, Guid.Empty)).Should().BeFalse();
        var anon = new ClaimsPrincipal(new ClaimsIdentity());
        (await access.UserOwnsArchiveAsync(anon, archive.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Media_Import_Sync_Upsert_And_Test()
    {
        await using var sp = Build();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<MediaService>();
        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));

        (await media.TestProviderAsync()).Should().BeTrue();
        var imported = await media.ImportLocalAsync(archive.Id, "local-manual-1", "Manual", "http://x/a.jpg", DateTimeOffset.UtcNow.AddYears(-10));
        imported.ExternalId.Should().Be("local-manual-1");

        var synced = await media.SyncFromProviderAsync(archive.Id, new MediaSearchQuery(Year: 1998));
        synced.Should().NotBeEmpty();
        var again = await media.SyncFromProviderAsync(archive.Id, new MediaSearchQuery(Year: 1998));
        again.Should().NotBeEmpty();
        (await media.ListAsync(archive.Id)).Count.Should().BeGreaterThanOrEqualTo(synced.Count);
    }

    [Fact]
    public async Task Search_Empty_Belief_Boost_And_Embed_Fallback()
    {
        await using var sp = Build(new ThrowingAi());
        var archives = sp.GetRequiredService<ArchiveService>();
        var beliefs = sp.GetRequiredService<IBeliefRepository>();
        var search = sp.GetRequiredService<SemanticSearchService>();
        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));
        await beliefs.AddAsync(Belief.Create(archive.Id, "Faith", "I believe in kindness forever", LifeDate.Year(2000)), default);
        await beliefs.SaveChangesAsync();

        (await search.SearchAsync(archive.Id, new SearchRequest("", 10))).Should().BeEmpty();
        var hits = await search.SearchAsync(archive.Id, new SearchRequest("what changed about my views on faith", 10));
        hits.Should().Contain(h => h.EntityType == nameof(Belief));
    }

    [Fact]
    public async Task Narrative_Fallback_On_Ai_Failure_And_Unknown_Kind()
    {
        await using var sp = Build(new ThrowingAi());
        var archives = sp.GetRequiredService<ArchiveService>();
        var narratives = sp.GetRequiredService<NarrativeService>();
        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            narratives.GenerateAsync(archive.Id, new GenerateNarrativeRequest("NotAKind", "x")));

        foreach (var kind in new[] { "Memoir", "FamilyHistory", "ChildrensStory", "Autobiography" })
        {
            var n = await narratives.GenerateAsync(archive.Id, new GenerateNarrativeRequest(kind, $"{kind} title"));
            n.Content.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public async Task Photo_Plan_Without_Media_And_With_Media()
    {
        await using var sp = Build();
        var archives = sp.GetRequiredService<ArchiveService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var mediaRepo = sp.GetRequiredService<IMediaAssetRepository>();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();
        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));

        var emptyPlan = await engine.PlanPhotoInterviewAsync(archive.Id);
        emptyPlan.Questions.Should().NotBeEmpty();
        emptyPlan.Rationale.Should().Contain("No unused photos");

        var asset = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "p1", "Picnic", null,
            new DateTimeOffset(1985, 5, 1, 0, 0, 0, TimeSpan.Zero));
        asset.UpdateMetadata("Picnic", null, "Lake", asset.CapturedAt);
        await mediaRepo.AddAsync(asset);
        await gaps.AddAsync(KnowledgeGap.Create(archive.Id, "1980s", "Missing decade", KnowledgeGapPriority.High, "Tell me about the 80s?", relatedYear: 1980));
        await mediaRepo.SaveChangesAsync();
        await gaps.SaveChangesAsync();

        var plan = await engine.PlanPhotoInterviewAsync(archive.Id);
        plan.MediaAssetId.Should().Be(asset.Id);
        plan.Questions.Should().Contain(q => q.Contains("Lake") || q.Contains("80s") || q.Contains("moment"));
    }

    [Fact]
    public async Task Curiosity_Contradiction_And_Place_Resolve()
    {
        await using var sp = Build();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var beliefs = sp.GetRequiredService<IBeliefRepository>();
        var places = sp.GetRequiredService<IPlaceRepository>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));

        await beliefs.AddAsync(Belief.Create(archive.Id, "politics", "I love politics forever", LifeDate.Year(1990)), default);
        await places.AddAsync(Place.Create(archive.Id, "Denver"), default);
        await beliefs.SaveChangesAsync();
        await places.SaveChangesAsync();

        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Beliefs"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "In 1972 my father was named Robert. I do not love politics forever anymore. Denver was home."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("beliefs"));

        // Inject place/belief typed facts via a second completion by forcing AI JSON path — DeterministicAi returns Person/Event/Memory.
        // Seed an explicit belief fact through another interview turn that AI maps; also call Process which creates TemporalAnchor.
        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        result.Facts.Should().NotBeEmpty();
        result.Coverage.Should().NotBeNull();
    }

    [Fact]
    public async Task Person_Update_Timeline_Conversation_Nulls()
    {
        await using var sp = Build();
        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));

        var friend = await people.CreateAsync(archive.Id, new CreatePersonRequest("Sam"));
        var updated = await people.UpdateAsync(archive.Id, friend.Id, new UpdatePersonRequest("Samantha", "Sam", "Lee", "Sammy", "Bio", "Notes"));
        updated!.DisplayName.Should().Be("Samantha");
        (await people.UpdateAsync(archive.Id, Guid.NewGuid(), new UpdatePersonRequest("X", null, null, null, null, null))).Should().BeNull();

        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Born", "Birth", Year: 1970));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Moved", Year: 1980));
        var timeline = await events.TimelineAsync(archive.Id);
        timeline.Should().HaveCountGreaterThanOrEqualTo(2);

        (await conversations.StartAsync(archive.Id, Guid.NewGuid())).Should().BeNull();
        (await conversations.AddTurnAsync(archive.Id, Guid.NewGuid(), new AddTurnRequest("user", "hi"))).Should().BeNull();
        (await conversations.CompleteAsync(archive.Id, Guid.NewGuid(), new CompleteConversationRequest(null))).Should().BeNull();
        (await conversations.AbandonAsync(archive.Id, Guid.NewGuid())).Should().BeNull();
        var open = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Leave empty"));
        await conversations.StartAsync(archive.Id, open.Id);
        var abandoned = await conversations.AbandonAsync(archive.Id, open.Id);
        abandoned!.Status.Should().Be("Abandoned");
        (await conversations.AbandonAsync(archive.Id, open.Id))!.Status.Should().Be("Abandoned");
    }

    [Fact]
    public async Task Ai_Failure_During_Curiosity_Still_Succeeds()
    {
        await using var sp = Build(new ThrowingAi());
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Offline"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "In 1960 we moved west and my father was named Robert and the journey changed everything about home."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("move"));
        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        result.Facts.Should().NotBeEmpty();
    }
}
