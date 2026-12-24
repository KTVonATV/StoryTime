using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using StoryTime.Application.DTOs;

namespace StoryTime.E2E.Tests;

/// <summary>
/// End-to-end flows covering the charter evidence pipeline:
/// Audio/Transcript → Extracted Facts → Life Graph → Narratives
/// </summary>
public class E2EFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = $"e2e-{Guid.NewGuid()}";
    private readonly string _mediaRoot = Path.Combine(Path.GetTempPath(), $"storytime-e2e-test-media-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("UseInMemoryDatabase", "true");
        builder.UseSetting("InMemoryDatabaseName", _dbName);
        builder.UseSetting("ConnectionStrings:Redis", "");
        builder.UseSetting("Ai:Provider", "Deterministic");
        builder.UseSetting("Immich:Enabled", "false");
        builder.UseSetting("MediaStorage:RootPath", _mediaRoot);
        builder.UseSetting("Jwt:SigningKey", "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["UseInMemoryDatabase"] = "true",
                ["InMemoryDatabaseName"] = _dbName,
                ["ConnectionStrings:Redis"] = "",
                ["Ai:Provider"] = "Deterministic",
                ["Immich:Enabled"] = "false",
                ["MediaStorage:RootPath"] = _mediaRoot,
                ["Jwt:SigningKey"] = "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!",
                ["ASPNETCORE_ENVIRONMENT"] = "Testing"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_mediaRoot))
        {
            try { Directory.Delete(_mediaRoot, recursive: true); } catch { }
        }
    }
}

public class LifeArchiveE2ETests : IClassFixture<E2EFactory>
{
    private readonly E2EFactory _factory;
    public LifeArchiveE2ETests(E2EFactory factory) => _factory = factory;

    [Fact]
    public async Task Full_Life_Archive_Journey()
    {
        var client = _factory.CreateClient();
        var email = $"e2e_{Guid.NewGuid():N}@example.com";

        var register = await client.PostAsJsonAsync("/api/auth/register",
            new AuthRegisterRequest($"jordan_{Guid.NewGuid():N}"[..12], "Jordan", "Lee", email, "5551234567", "Str0ng!Pass99"));
        register.EnsureSuccessStatusCode();
        var pending = (await register.Content.ReadFromJsonAsync<AuthResponse>())!;
        AuthResponse auth;
        if (pending.RequiresEmailConfirmation)
        {
            var confirm = await client.PostAsJsonAsync("/api/auth/confirm-email",
                new ConfirmEmailRequest(pending.Email, pending.EmailConfirmationToken!));
            confirm.EnsureSuccessStatusCode();
            auth = (await confirm.Content.ReadFromJsonAsync<AuthResponse>())!;
        }
        else
        {
            auth = pending;
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        auth.DefaultArchiveId.Should().NotBeNull();
        var archive = (await client.GetFromJsonAsync<ArchiveDto>($"/api/archives/{auth.DefaultArchiveId}"))!;
        await client.PutAsJsonAsync($"/api/archives/{archive.Id}/settings",
            new UpdateArchiveSettingsRequest("Jordan's Life Archive", "Jordan Lee"));
        archive = archive with { Name = "Jordan's Life Archive", SubjectDisplayName = "Jordan Lee" };

        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/people",
            new CreatePersonRequest("Elena Lee", "Elena", "Lee", "Mom"));
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/places",
            new CreatePlaceRequest("Clear Lake", "Northern County", "Minnesota", "USA"));
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/organizations",
            new CreateOrganizationRequest("Northwind High", "School"));
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/events",
            new CreateLifeEventRequest("Graduation", "Walked across the stage", 2001, 6, 12, "Milestone"));
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/goals",
            new CreateGoalRequest("Write a memoir", "Capture the family stories"));
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/beliefs",
            new CreateBeliefRequest("Family", "Stories keep us close", 0.9, 2015));

        await client.PostAsync($"/api/archives/{archive.Id}/media/sync?year=1995", null);
        var plan = await client.GetFromJsonAsync<PhotoInterviewPlanDto>($"/api/archives/{archive.Id}/curiosity/photo-interview");
        plan!.Questions.Should().NotBeEmpty();
        plan.Questions.Should().Contain(q =>
            q.Contains("remember", StringComparison.OrdinalIgnoreCase) ||
            q.Contains("introduce", StringComparison.OrdinalIgnoreCase) ||
            q.Contains("photo", StringComparison.OrdinalIgnoreCase) ||
            q.Contains("home", StringComparison.OrdinalIgnoreCase));

        var conversationResponse = await client.PostAsJsonAsync($"/api/archives/{archive.Id}/conversations",
            new CreateConversationRequest("Photo interview", plan.MediaAssetId));
        var conversation = (await conversationResponse.Content.ReadFromJsonAsync<ConversationDto>())!;

        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/conversations/{conversation.Id}/start", new { });
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("assistant", plan.Questions.First()));
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("user",
                "In 1995 Mom Elena and I spent summers at Clear Lake. My father was named David. That trip changed how I saw home."));
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/conversations/{conversation.Id}/complete",
            new CompleteConversationRequest("Clear Lake summers"));

        var processed = await client.PostAsync($"/api/archives/{archive.Id}/conversations/{conversation.Id}/process", null);
        processed.EnsureSuccessStatusCode();
        var curiosity = (await processed.Content.ReadFromJsonAsync<CuriosityResultDto>())!;
        curiosity.Facts.Should().NotBeEmpty();
        curiosity.Coverage.OverallCoverageScore.Should().BeGreaterThan(0);
        curiosity.SuggestedInterviewQuestions.Should().NotBeEmpty();

        var grandpaSearch = await client.PostAsJsonAsync($"/api/archives/{archive.Id}/search",
            new SearchRequest("Tell me every story involving Elena"));
        grandpaSearch.EnsureSuccessStatusCode();

        var fishingSearch = await client.PostAsJsonAsync($"/api/archives/{archive.Id}/search",
            new SearchRequest("Show every fishing trip Clear Lake"));
        fishingSearch.EnsureSuccessStatusCode();

        var beliefs = await client.GetFromJsonAsync<List<BeliefDto>>($"/api/archives/{archive.Id}/beliefs");
        var familyBelief = beliefs!.First(b => b.Topic == "Family");
        await client.PostAsJsonAsync($"/api/archives/{archive.Id}/beliefs/{familyBelief.Id}/evolve",
            new EvolveBeliefRequest("Stories keep us close, and so does showing up", 0.95, 2024));

        var beliefSearch = await client.PostAsJsonAsync($"/api/archives/{archive.Id}/search",
            new SearchRequest("What changed about my views on Family?"));
        beliefSearch.EnsureSuccessStatusCode();

        foreach (var kind in new[] { "Autobiography", "Memoir", "FamilyHistory", "ChildrensStory", "DocumentaryScript", "TravelJournal" })
        {
            var narrative = await client.PostAsJsonAsync($"/api/archives/{archive.Id}/narratives/generate",
                new GenerateNarrativeRequest(kind, $"{kind} of Jordan", "family"));
            narrative.EnsureSuccessStatusCode();
        }

        var timeline = await client.GetFromJsonAsync<List<TimelineItemDto>>($"/api/archives/{archive.Id}/timeline");
        timeline.Should().NotBeEmpty();

        var coverage = await client.GetFromJsonAsync<CoverageDto>($"/api/archives/{archive.Id}/coverage");
        coverage!.PeopleCount.Should().BeGreaterThan(0);

        var export = await client.GetStringAsync($"/api/archives/{archive.Id}/export");
        export.Should().Contain("Jordan");
        export.Should().Contain("Clear Lake");
    }
}
