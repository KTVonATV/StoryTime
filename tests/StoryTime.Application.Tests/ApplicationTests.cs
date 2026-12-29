using System.Diagnostics;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Media;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Repositories;

namespace StoryTime.Application.Tests;

public class CuriosityEngineTests
{
    internal static ServiceProvider BuildProvider(Action<IServiceCollection>? extra = null)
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
        services.AddSingleton<IAiTextProvider, DeterministicAiProvider>();
        services.AddSingleton<IAiVisionProvider, UnavailableAiVisionProvider>();
        services.AddSingleton<IMediaContentReader, EmptyMediaContentReader>();
        services.AddSingleton<StoryTime.Domain.Services.IRecordingStore, InMemoryRecordingStore>();
        services.AddSingleton<IMediaLibraryProvider, LocalDemoMediaProvider>();
        services.AddDistributedMemoryCache();
        services.AddApplication();
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task ProcessInterview_Extracts_Facts_And_Creates_Gaps()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Life of Sam", "Sam"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Childhood"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "In 1972 my father was named Robert and we went fishing every summer near the lake."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Fishing with dad"));

        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);

        result.Facts.Should().NotBeEmpty();
        result.Coverage.ConversationsCount.Should().BeGreaterThan(0);
        result.SuggestedInterviewQuestions.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Belief_Evolution_Preserves_History()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var beliefs = sp.GetRequiredService<BeliefService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var created = await beliefs.CreateAsync(archive.Id, new CreateBeliefRequest("Work", "I will retire early", 0.8, 2005));
        var evolved = await beliefs.EvolveAsync(archive.Id, created.Id, new EvolveBeliefRequest("I love my craft too much to stop", 0.9, 2020));

        evolved.Should().NotBeNull();
        evolved!.Version.Should().Be(2);
        var current = await beliefs.ListCurrentAsync(archive.Id);
        current.Should().ContainSingle(b => b.Topic == "Work" && b.Version == 2);
    }

    [Fact]
    public async Task SemanticSearch_Finds_Grandpa_Stories()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var people = sp.GetRequiredService<PersonService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        await people.CreateAsync(archive.Id, new CreatePersonRequest("Grandpa Joe"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Fishing trip", "Every story involving Grandpa Joe includes fishing.", Year: 1988));

        var hits = await search.SearchAsync(archive.Id, new SearchRequest("Tell me every story involving Grandpa"));
        hits.Should().NotBeEmpty();
        hits.Any(h => h.Title.Contains("Grandpa", StringComparison.OrdinalIgnoreCase) || h.Snippet.Contains("Grandpa", StringComparison.OrdinalIgnoreCase))
            .Should().BeTrue();
    }

    [Fact]
    public async Task Search_Returns_Lexical_Hits_When_Embeddings_Hang()
    {
        await using var sp = BuildProvider(s =>
        {
            s.RemoveAll<IAiTextProvider>();
            s.AddSingleton<IAiTextProvider, HangingAiProvider>();
        });
        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var places = sp.GetRequiredService<PlaceService>();
        var search = sp.GetRequiredService<SemanticSearchService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Jordan"));
        await people.CreateAsync(archive.Id, new CreatePersonRequest("Jordan Lee"));
        await places.CreateAsync(archive.Id, new CreatePlaceRequest("Clear Lake", "Clear Lake", "Iowa"));

        var sw = Stopwatch.StartNew();
        var lakeHits = await search.SearchAsync(archive.Id, new SearchRequest("Clear Lake"));
        var jordanHits = await search.SearchAsync(archive.Id, new SearchRequest("Jordan"));
        sw.Stop();

        lakeHits.Should().Contain(h => h.Title.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase));
        jordanHits.Should().Contain(h => h.Title.Contains("Jordan", StringComparison.OrdinalIgnoreCase));
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8));
    }


    private sealed class UnavailableAiVisionProvider : IAiVisionProvider
    {
        public string ProviderName => "Deterministic";
        public Task<AiVisionResult> DescribeAsync(AiVisionRequest request, CancellationToken ct = default) =>
            Task.FromResult(new AiVisionResult(false, null, "Vision needs a live AI provider."));
    }

    internal sealed class EmptyMediaContentReader : IMediaContentReader
    {
        public Task<MediaContentBytes?> GetContentAsync(Guid archiveId, Guid mediaId, CancellationToken ct = default) =>
            Task.FromResult<MediaContentBytes?>(null);
    }

    private sealed class HangingAiProvider : IAiTextProvider
    {
        public string ProviderName => "Hang";

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            Task.Delay(Timeout.InfiniteTimeSpan).ContinueWith(_ => "", CancellationToken.None);

        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default) =>
            Task.Delay(Timeout.InfiniteTimeSpan).ContinueWith(_ => Array.Empty<float>(), CancellationToken.None);
    }

    [Fact]
    public async Task Narrative_Generation_Produces_Evidence_Backed_Draft()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var narratives = sp.GetRequiredService<NarrativeService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Moved to Denver", "Started a new chapter", 1999, 8, 1, "Transition", PlaceId: null));

        var narrative = await narratives.GenerateAsync(archive.Id, new GenerateNarrativeRequest("Memoir", "Early chapters", "family", "childhood to adulthood"));
        narrative.Content.Should().NotBeNullOrWhiteSpace();
        narrative.Kind.Should().Be("Memoir");
    }

    [Fact]
    public async Task PhotoInterview_Plan_Uses_Synced_Media()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<MediaService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        await media.SyncFromProviderAsync(archive.Id, new MediaSearchQuery(Year: 1998));

        var plan = await engine.PlanPhotoInterviewAsync(archive.Id);
        plan.Questions.Should().NotBeEmpty();
        plan.MediaAssetId.Should().NotBeNull();
    }

    [Fact]
    public async Task Export_Is_Portable_Json()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var export = sp.GetRequiredService<ExportService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var json = await export.ExportJsonAsync(archive.Id);
        json.Should().Contain(archive.Id.ToString());
        json.Should().Contain("people");
    }
}
