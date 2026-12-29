using System.Security.Claims;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Security;
using StoryTime.Application.Services;
using StoryTime.Application.Validation;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Media;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Repositories;

namespace StoryTime.Application.Tests;

public class ExtendedCoverageTests
{
    private static ServiceProvider BuildProvider()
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
        services.AddSingleton<StoryTime.Domain.Services.IMediaContentReader, CuriosityEngineTests.EmptyMediaContentReader>();
        services.AddSingleton<StoryTime.Domain.Services.IRecordingStore, InMemoryRecordingStore>();
        services.AddSingleton<IAiTextProvider, DeterministicAiProvider>();
        services.AddSingleton<IMediaLibraryProvider, LocalDemoMediaProvider>();
        services.AddDistributedMemoryCache();
        services.AddApplication();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task ArchiveAccess_Allows_Owner_Only()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var access = sp.GetRequiredService<ArchiveAccessService>();
        var archive = await archives.CreateAsync("owner-a", new CreateArchiveRequest("A", "Alex"));

        var owner = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "owner-a")], "test"));
        var other = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "owner-b")], "test"));

        (await access.UserOwnsArchiveAsync(owner, archive.Id)).Should().BeTrue();
        (await access.UserOwnsArchiveAsync(other, archive.Id)).Should().BeFalse();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.EnsureOwnsAsync(other, archive.Id));
    }

    [Fact]
    public async Task Empty_Subject_Falls_Back_To_Archive_Name()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var archive = await archives.CreateAsync("owner", new CreateArchiveRequest("Family Archive", "  "));
        var list = await people.ListAsync(archive.Id);
        list.Should().Contain(p => p.IsSubject && p.DisplayName == "Family Archive");
    }

    [Fact]
    public async Task Places_Orgs_Goals_Relationships_RoundTrip()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var places = sp.GetRequiredService<PlaceService>();
        var orgs = sp.GetRequiredService<OrganizationService>();
        var goals = sp.GetRequiredService<GoalService>();
        var people = sp.GetRequiredService<PersonService>();

        var archive = await archives.CreateAsync("owner", new CreateArchiveRequest("Life", "Pat"));
        await places.CreateAsync(archive.Id, new CreatePlaceRequest("Denver", "Denver", "CO", "USA"));
        await orgs.CreateAsync(archive.Id, new CreateOrganizationRequest("Acme", "Employer", "Work"));
        await goals.CreateAsync(archive.Id, new CreateGoalRequest("Retire", "Someday"));
        var subject = (await people.ListAsync(archive.Id)).First(p => p.IsSubject);
        var friend = await people.CreateAsync(archive.Id, new CreatePersonRequest("Sam Friend"));
        await people.CreateRelationshipAsync(archive.Id, new CreateRelationshipRequest(subject.Id, friend.Id, "Friend"));

        (await places.ListAsync(archive.Id)).Should().NotBeEmpty();
        (await orgs.ListAsync(archive.Id)).Should().NotBeEmpty();
        (await goals.ListAsync(archive.Id)).Should().NotBeEmpty();
        (await people.ListRelationshipsAsync(archive.Id)).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Gaps_Can_Be_Resolved()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var gaps = sp.GetRequiredService<KnowledgeGapService>();

        var archive = await archives.CreateAsync("owner", new CreateArchiveRequest("Life", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Talk"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "In 1960 we moved west."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("move"));
        await engine.ProcessInterviewAsync(archive.Id, conversation.Id);

        var open = await gaps.ListOpenAsync(archive.Id);
        if (open.Count > 0)
        {
            var resolved = await gaps.ResolveAsync(archive.Id, open[0].Id);
            resolved!.IsResolved.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Export_Includes_All_Domains()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var places = sp.GetRequiredService<PlaceService>();
        var export = sp.GetRequiredService<ExportService>();
        var archive = await archives.CreateAsync("owner", new CreateArchiveRequest("Life", "Pat"));
        await places.CreateAsync(archive.Id, new CreatePlaceRequest("Home"));
        var json = await export.ExportJsonAsync(archive.Id);
        json.Should().Contain("storytime.lifegraph.v2");
        json.Should().Contain("places");
        json.Should().Contain("relationships");
        json.Should().Contain("goals");
        json.Should().Contain("media");

        using var ms = new MemoryStream();
        await export.WriteZipAsync(archive.Id, ms);
        ms.Position = 0;
        using var archiveZip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read);
        archiveZip.Entries.Should().Contain(e => e.FullName == "lifegraph.json");
    }

    [Fact]
    public async Task Fact_Review_Promote_Ensures_Resolution()
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var review = sp.GetRequiredService<FactReviewService>();

        var archive = await archives.CreateAsync("owner", new CreateArchiveRequest("Life", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Values"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "I believe honesty matters more than comfort. My sister Nora always told me that near Clear Lake."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Honesty"));
        var processed = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        processed.Facts.Should().NotBeEmpty();
        processed.Facts.Should().OnlyContain(f => !f.IsResolved);

        var proposed = await review.ListAsync(archive.Id, "Proposed");
        proposed.Should().NotBeEmpty();
        var toPromote = proposed[0];

        var promoted = await review.ReviewAsync(archive.Id, toPromote.Id, new ReviewFactRequest("promote", "Approved for graph"));
        promoted.Should().NotBeNull();
        promoted!.ReviewStatus.Should().Be("Promoted");
        promoted.ReviewNotes.Should().Be("Approved for graph");
        promoted.IsResolved.Should().BeTrue();

        if (proposed.Count > 1)
        {
            var rejected = await review.ReviewAsync(archive.Id, proposed[1].Id, new ReviewFactRequest("reject", "Not useful"));
            rejected.Should().NotBeNull();
            rejected!.ReviewStatus.Should().Be("Rejected");
            (await review.ListAsync(archive.Id, "Rejected")).Should().Contain(f => f.Id == proposed[1].Id);
        }
    }

    [Theory]
    [InlineData("Autobiography")]
    [InlineData("DocumentaryScript")]
    [InlineData("TravelJournal")]
    public async Task Narrative_Kinds(string kind)
    {
        await using var sp = BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var narratives = sp.GetRequiredService<NarrativeService>();
        var archive = await archives.CreateAsync("owner", new CreateArchiveRequest("Life", "Pat"));
        var n = await narratives.GenerateAsync(archive.Id, new GenerateNarrativeRequest(kind, $"{kind} draft"));
        n.Kind.Should().Be(kind);
        (await narratives.GetAsync(archive.Id, n.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task All_Request_Validators_Covered()
    {
        (await new CreateArchiveRequestValidator().ValidateAsync(new CreateArchiveRequest("", null))).IsValid.Should().BeFalse();
        (await new CreatePersonRequestValidator().ValidateAsync(new CreatePersonRequest(""))).IsValid.Should().BeFalse();
        (await new CreateLifeEventRequestValidator().ValidateAsync(new CreateLifeEventRequest("Ok", Year: 500))).IsValid.Should().BeFalse();
        (await new GenerateNarrativeRequestValidator().ValidateAsync(new GenerateNarrativeRequest("", ""))).IsValid.Should().BeFalse();
        (await new CreateConversationRequestValidator().ValidateAsync(new CreateConversationRequest(""))).IsValid.Should().BeFalse();
        (await new AuthLoginRequestValidator().ValidateAsync(new AuthLoginRequest("a@b.com", "x"))).IsValid.Should().BeTrue();
    }
}
