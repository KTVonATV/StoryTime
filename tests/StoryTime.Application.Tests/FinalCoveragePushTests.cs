using System.Reflection;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StoryTime.Application.DTOs;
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

public class FinalCoveragePushTests
{
    private sealed class EmptyAi : IAiTextProvider
    {
        public string ProviderName => "Empty";
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            Task.FromResult("   ");
        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default) =>
            new DeterministicAiProvider().EmbedAsync(text, ct);
    }

    private sealed class NoFactAi : IAiTextProvider
    {
        public string ProviderName => "NoFact";
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            Task.FromResult("no json here");
        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default) =>
            new DeterministicAiProvider().EmbedAsync(text, ct);
    }

    private static ServiceProvider Build(IAiTextProvider ai)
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
        services.AddSingleton(ai);
        services.AddSingleton<IMediaLibraryProvider, LocalDemoMediaProvider>();
        services.AddDistributedMemoryCache();
        services.AddApplication();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Remaining_Application_Branches()
    {
        await using var sp = Build(new EmptyAi());
        var archives = sp.GetRequiredService<ArchiveService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var places = sp.GetRequiredService<PlaceService>();
        var people = sp.GetRequiredService<PersonService>();
        var narratives = sp.GetRequiredService<NarrativeService>();
        var search = sp.GetRequiredService<SemanticSearchService>();
        var coverage = sp.GetRequiredService<ICoverageSnapshotRepository>();

        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));
        var place = await places.CreateAsync(archive.Id, new CreatePlaceRequest("Home"));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Wedding", Year: 2001, Month: 6, PlaceId: place.Id));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Exact day", Year: 2002, Month: 3, Day: 15));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Undated"));
        LifeEventService.ResolveLifeDate(null, null, null).Precision.Should().Be(TemporalPrecision.Unknown);
        LifeEventService.ResolveLifeDate(1990, 5, null).Precision.Should().Be(TemporalPrecision.Month);

        var subject = (await people.ListAsync(archive.Id)).First();
        var friend = await people.CreateAsync(archive.Id, new CreatePersonRequest("Jamie"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            people.CreateRelationshipAsync(archive.Id, new CreateRelationshipRequest(subject.Id, friend.Id, "NotAType")));

        foreach (var kind in new[] { "DocumentaryScript", "TravelJournal", "Custom" })
            (await narratives.GenerateAsync(archive.Id, new GenerateNarrativeRequest(kind, kind))).Content.Should().NotBeNullOrWhiteSpace();

        var conversations = sp.GetRequiredService<ConversationService>();
        var talk = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Campfire stories"));
        await conversations.AddTurnAsync(archive.Id, talk.Id, new AddTurnRequest("user", "We told Campfire stories under the stars."));
        await conversations.CompleteAsync(archive.Id, talk.Id, new CompleteConversationRequest("camp"));

        (await search.SearchAsync(archive.Id, new SearchRequest("Pat Home Wedding Campfire", 10))).Should().NotBeEmpty();
        await sp.GetRequiredService<CuriosityEngine>().MeasureCoverageAsync(archive.Id);
        (await coverage.GetLatestAsync(archive.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Curiosity_Empty_Heuristic_And_Person_Match()
    {
        await using var sp = Build(new NoFactAi());
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var people = sp.GetRequiredService<PersonService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));
        await people.CreateAsync(archive.Id, new CreatePersonRequest("Robert"));

        // Short transcript without year/heuristic → AI returns no JSON → Memory fallback block
        var c1 = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Short"));
        await conversations.AddTurnAsync(archive.Id, c1.Id, new AddTurnRequest("user", "Hello there friend."));
        await conversations.CompleteAsync(archive.Id, c1.Id, new CompleteConversationRequest("hi"));
        var r1 = await engine.ProcessInterviewAsync(archive.Id, c1.Id);
        r1.Facts.Should().NotBeEmpty();

        // Already completed + person name match path via longer heuristic
        var c2 = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Family"));
        await conversations.AddTurnAsync(archive.Id, c2.Id, new AddTurnRequest("user",
            "My father was named Robert and he taught me everything about patience and craft."));
        await conversations.CompleteAsync(archive.Id, c2.Id, new CompleteConversationRequest(null));
        var r2 = await engine.ProcessInterviewAsync(archive.Id, c2.Id);
        r2.Facts.Should().NotBeEmpty();

        // Incomplete conversation with empty transcript → Process completes it
        var c3 = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Blank"));
        await conversations.StartAsync(archive.Id, c3.Id);
        var r3 = await engine.ProcessInterviewAsync(archive.Id, c3.Id);
        r3.Should().NotBeNull();

        var c4 = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Live speech"));
        await conversations.StartAsync(archive.Id, c4.Id);
        var applied = await conversations.ApplyTranscriptAsync(archive.Id, c4.Id, "Spoken words from the interview audio.");
        applied!.Turns.Should().Contain(t => t.Content.Contains("Spoken words"));
        (await conversations.ApplyTranscriptAsync(archive.Id, Guid.NewGuid(), "x")).Should().BeNull();
    }

    [Fact]
    public void Provider_Names_And_LifeDate_Private_Ctor()
    {
        var ollama = new OllamaAiProvider(new HttpClient(), Options.Create(new AiOptions()));
        ollama.ProviderName.Should().Be("Ollama");

        var immich = new ImmichMediaProvider(
            new HttpClient(),
            Options.Create(new ImmichOptions()),
            NullLogger<ImmichMediaProvider>.Instance);
        immich.ProviderName.Should().Be("Immich");

        var ctor = typeof(LifeDate).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        ctor.Should().NotBeNull();
        var blank = (LifeDate)ctor!.Invoke(null)!;
        blank.Precision.Should().Be(default(TemporalPrecision));

        // Invalid year JSON → TryParseYear catch path via reflection-free public path through TemporalAnchor with bad payload
        var fact = ExtractedFact.Create(Guid.NewGuid(), Guid.NewGuid(), "TemporalAnchor", "bad", 0.5, "{not-json");
        fact.RawPayloadJson.Should().Contain("not-json");
    }
}
