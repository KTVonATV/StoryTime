using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Security;
using StoryTime.Application.Services;
using StoryTime.Application.Validation;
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

public class RemainingCoverageTests
{
    private sealed class BeliefContradictionAi : IAiTextProvider
    {
        public string ProviderName => "BeliefAi";
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            Task.FromResult("""
                [
                  {"factType":"Belief","statement":"I do not love politics forever","confidence":0.9},
                  {"factType":"Person","statement":"Named Robert Smith lived nearby","confidence":0.85},
                  {"factType":"Place","statement":"Lived in Denver for years","confidence":0.8},
                  {"factType":"Event","statement":"Graduated high school in town","confidence":0.7},
                  {"factType":"Memory","statement":"Remember fishing at dawn","confidence":0.75}
                ]
                """);
        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default) =>
            new DeterministicAiProvider().EmbedAsync(text, ct);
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
        if (ai is null) services.AddSingleton<IAiTextProvider, DeterministicAiProvider>();
        else services.AddSingleton(ai);
        services.AddSingleton<StoryTime.Domain.Services.IRecordingStore, InMemoryRecordingStore>();
        services.AddSingleton<IMediaLibraryProvider, LocalDemoMediaProvider>();
        services.AddDistributedMemoryCache();
        services.AddApplication();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Repository_Specialized_Queries_Are_Covered()
    {
        await using var sp = Build();
        var archives = sp.GetRequiredService<ArchiveService>();
        var archive = await archives.CreateAsync("owner-z", new CreateArchiveRequest("Z", "Zed"));
        (await archives.ListForOwnerAsync("owner-z")).Should().ContainSingle();
        (await archives.GetAsync(archive.Id)).Should().NotBeNull();

        var people = sp.GetRequiredService<PersonService>();
        var subject = (await people.ListAsync(archive.Id)).First();
        (await people.GetAsync(archive.Id, subject.Id)).Should().NotBeNull();
        var friend = await people.CreateAsync(archive.Id, new CreatePersonRequest("Riley"));
        await people.CreateRelationshipAsync(archive.Id, new CreateRelationshipRequest(subject.Id, friend.Id, "Friend", "Pal"));

        var peopleRepo = sp.GetRequiredService<IPersonRepository>();
        (await peopleRepo.FindByNameAsync(archive.Id, "Riley")).Should().NotBeNull();

        var relRepo = sp.GetRequiredService<IRelationshipRepository>();
        (await relRepo.ListForPersonAsync(archive.Id, subject.Id)).Should().NotBeEmpty();
        (await relRepo.GetByIdAsync(archive.Id, (await relRepo.ListAsync(archive.Id))[0].Id)).Should().NotBeNull();

        var places = sp.GetRequiredService<PlaceService>();
        await places.CreateAsync(archive.Id, new CreatePlaceRequest("Boise"));
        var placeRepo = sp.GetRequiredService<IPlaceRepository>();
        (await placeRepo.FindByNameAsync(archive.Id, "Boise")).Should().NotBeNull();
        (await placeRepo.GetByIdAsync(archive.Id, (await placeRepo.ListAsync(archive.Id))[0].Id)).Should().NotBeNull();

        var orgs = sp.GetRequiredService<OrganizationService>();
        await orgs.CreateAsync(archive.Id, new CreateOrganizationRequest("School"));
        var orgRepo = sp.GetRequiredService<IOrganizationRepository>();
        (await orgRepo.GetByIdAsync(archive.Id, (await orgRepo.ListAsync(archive.Id))[0].Id)).Should().NotBeNull();

        var events = sp.GetRequiredService<LifeEventService>();
        await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Trip", Year: 1995));
        (await events.ListAsync(archive.Id)).Should().NotBeEmpty();
        var eventRepo = sp.GetRequiredService<ILifeEventRepository>();
        (await eventRepo.ListByYearAsync(archive.Id, 1995)).Should().NotBeEmpty();
        (await eventRepo.GetByIdAsync(archive.Id, (await eventRepo.ListAsync(archive.Id))[0].Id)).Should().NotBeNull();

        var beliefs = sp.GetRequiredService<BeliefService>();
        var belief = await beliefs.CreateAsync(archive.Id, new CreateBeliefRequest("Hope", "Hope matters", 0.9, 2001));
        await beliefs.EvolveAsync(archive.Id, belief.Id, new EvolveBeliefRequest("Hope matters more", 0.95, 2010));
        var beliefRepo = sp.GetRequiredService<IBeliefRepository>();
        (await beliefRepo.ListByTopicAsync(archive.Id, "Hope")).Should().HaveCountGreaterThanOrEqualTo(2);
        (await beliefRepo.GetByIdAsync(archive.Id, belief.Id)).Should().NotBeNull();

        var goals = sp.GetRequiredService<GoalService>();
        await goals.CreateAsync(archive.Id, new CreateGoalRequest("Run"));
        var goalRepo = sp.GetRequiredService<IGoalRepository>();
        (await goalRepo.GetByIdAsync(archive.Id, (await goalRepo.ListAsync(archive.Id))[0].Id)).Should().NotBeNull();

        var memories = sp.GetRequiredService<MemoryService>();
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Dawn", "Soft light", "Calm", 1990));
        (await memories.ListAsync(archive.Id)).Should().NotBeEmpty();
        var memoryRepo = sp.GetRequiredService<IMemoryRepository>();
        (await memoryRepo.GetByIdAsync(archive.Id, (await memoryRepo.ListAsync(archive.Id))[0].Id)).Should().NotBeNull();

        var conversations = sp.GetRequiredService<ConversationService>();
        var media = sp.GetRequiredService<MediaService>();
        var asset = await media.ImportLocalAsync(archive.Id, "photo-1", "Camp", null, new DateTimeOffset(1988, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Camp talk", asset.Id));
        await conversations.StartAsync(archive.Id, conversation.Id);
        (await conversations.GetAsync(archive.Id, conversation.Id))!.Status.Should().Be("InProgress");
        (await conversations.ListAsync(archive.Id)).Should().NotBeEmpty();
        var mediaRepo = sp.GetRequiredService<IMediaAssetRepository>();
        (await mediaRepo.GetByIdAsync(archive.Id, asset.Id))!.UsedInInterview.Should().BeFalse();
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "We spent that week at camp by the lake."));
        (await mediaRepo.GetByIdAsync(archive.Id, asset.Id))!.UsedInInterview.Should().BeTrue();

        var narratives = sp.GetRequiredService<NarrativeService>();
        await narratives.GenerateAsync(archive.Id, new GenerateNarrativeRequest("Custom", "Custom draft"));
        (await narratives.ListAsync(archive.Id)).Should().NotBeEmpty();

        var evidenceRepo = sp.GetRequiredService<IEvidenceRepository>();
        var narrative = (await narratives.ListAsync(archive.Id))[0];
        (await evidenceRepo.ListForTargetAsync(archive.Id, "Narrative", narrative.Id)).Should().NotBeEmpty();

        var access = sp.GetRequiredService<ArchiveAccessService>();
        var owner = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "owner-z")], "t"));
        await access.EnsureOwnsAsync(owner, archive.Id);
    }

    [Fact]
    public async Task Curiosity_Belief_Contradiction_And_Entity_Resolve()
    {
        await using var sp = Build(new BeliefContradictionAi());
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var beliefs = sp.GetRequiredService<IBeliefRepository>();
        var places = sp.GetRequiredService<IPlaceRepository>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var facts = sp.GetRequiredService<IExtractedFactRepository>();

        var archive = await archives.CreateAsync("o", new CreateArchiveRequest("Life", "Pat"));
        await beliefs.AddAsync(Belief.Create(archive.Id, "politics", "I love politics forever", LifeDate.Year(1990)));
        await places.AddAsync(Place.Create(archive.Id, "Denver"));
        await beliefs.SaveChangesAsync();
        await places.SaveChangesAsync();

        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Views"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "This is a long enough transcript about how my views changed after many years of reflection on politics and places."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("views"));

        var result = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        result.Facts.Should().Contain(f => f.FactType == "Belief");
        result.Facts.Should().Contain(f => f.IsContradiction);
        (await facts.ListForConversationAsync(archive.Id, conversation.Id)).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Validators_Full_Matrix()
    {
        (await new AuthRegisterRequestValidator().ValidateAsync(new AuthRegisterRequest("ab", "Test", "User", "bad", "123", "short"))).IsValid.Should().BeFalse();
        (await new AuthRegisterRequestValidator().ValidateAsync(new AuthRegisterRequest("pat_user", "Pat", "Lee", "ok@ex.com", "5551234567", "Password1!!"))).IsValid.Should().BeTrue();
        (await new AuthLoginRequestValidator().ValidateAsync(new AuthLoginRequest("", ""))).IsValid.Should().BeFalse();
        (await new CreateArchiveRequestValidator().ValidateAsync(new CreateArchiveRequest(new string('x', 201), null))).IsValid.Should().BeFalse();
        (await new SearchRequestValidator().ValidateAsync(new SearchRequest("q", 101))).IsValid.Should().BeFalse();
        (await new SearchRequestValidator().ValidateAsync(new SearchRequest("q", 10))).IsValid.Should().BeTrue();
        (await new AddTurnRequestValidator().ValidateAsync(new AddTurnRequest("system", "ok"))).IsValid.Should().BeFalse();
        (await new AddTurnRequestValidator().ValidateAsync(new AddTurnRequest("user", "ok"))).IsValid.Should().BeTrue();
        (await new CreateLifeEventRequestValidator().ValidateAsync(new CreateLifeEventRequest("Ok", Year: 1990))).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Domain_Service_Records_And_Provider_Names()
    {
        var item = new ExternalMediaItem("id", "t", "d", "image/jpeg", "th", "or", DateTimeOffset.UtcNow, "loc");
        item.ExternalId.Should().Be("id");
        var q = new MediaSearchQuery(1999, "Home", "Pat", 5);
        q.Take.Should().Be(5);
        new DeterministicAiProvider().ProviderName.Should().Be("Deterministic");
        new LocalDemoMediaProvider().ProviderName.Should().Be("Local");
        new PlaceholderTtsProvider().ProviderName.Should().Be("Placeholder");
        new WhisperCompatibleSttProvider(new HttpClient(), Microsoft.Extensions.Options.Options.Create(new SpeechOptions())).ProviderName.Should().Be("WhisperCompatible");
        CuriosityEngine.TryParseYear(null, out _).Should().BeFalse();
        CuriosityEngine.TryParseYear("{bad", out _).Should().BeFalse();
        CuriosityEngine.TryParseYear("{}", out _).Should().BeFalse();
        CuriosityEngine.TryParseYear("{\"year\":\"nope\"}", out _).Should().BeFalse();
        CuriosityEngine.TryParseYear("{\"year\":1972}", out var year).Should().BeTrue();
        year.Should().Be(1972);
        CuriosityEngine.SuggestDomainQuestion("people").Should().Contain("day");
        CuriosityEngine.SuggestDomainQuestion("events").Should().Contain("year");
        CuriosityEngine.SuggestDomainQuestion("memories").Should().Contain("memory");
        CuriosityEngine.SuggestDomainQuestion("beliefs").Should().Contain("conviction");
        CuriosityEngine.SuggestDomainQuestion("conversations").Should().Contain("story");
        CuriosityEngine.SuggestDomainQuestion("relationships").Should().Contain("relationship");
        CuriosityEngine.SuggestDomainQuestion("custom-domain").Should().Contain("custom-domain");
    }
}
