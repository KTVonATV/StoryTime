using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

/// <summary>
/// With a real AI provider configured, the writing features must call it on the first request.
/// They used to check the provider's name before it was loaded and always fall back.
/// </summary>
public class LiveAiFeatureTests
{
    private const string Story = "We fished at Clear Lake with Dad until dusk, and he let me steer the boat home.";

    [Theory]
    [InlineData("story-drafts/chapter")]
    [InlineData("story-drafts/this-week")]
    public async Task Story_drafts_are_written_by_the_configured_ai(string path)
    {
        using var s = await SessionAsync("Dad let me steer.\n\nSources:\n- Clear Lake");
        var memory = await s.AddMemoryAsync();

        var draft = await s.PostAsync<StoryDraftDto>(path, new DraftChapterRequest([memory.Id]));

        draft.ProviderLimited.Should().BeFalse();
        draft.Content.Should().StartWith("Dad let me steer.");
        draft.ProviderName.Should().Be("ChatGPT (OpenAI)");
        s.Ai.Prompts.Should().ContainSingle().Which.Should().Contain("Clear Lake");
    }

    [Fact]
    public async Task Kid_retellings_are_written_by_the_configured_ai()
    {
        using var s = await SessionAsync("""{"title":"The boat ride","retelling":"Dad let me steer the boat!","simplified":[]}""");
        var memory = await s.AddMemoryAsync();

        var draft = await s.PostAsync<KidRetellingDraftDto>("kid-retellings/draft",
            new KidRetellingDraftRequest("Memory", memory.Id, "YoungChild"));

        draft.ProviderLimited.Should().BeFalse();
        draft.Content.Should().Be("Dad let me steer the boat!");
        s.Ai.Prompts.Should().ContainSingle();
    }

    [Fact]
    public async Task Family_safe_summaries_are_written_by_the_configured_ai()
    {
        using var s = await SessionAsync("A warm evening on the lake with Dad.");
        var memory = await s.AddMemoryAsync();

        var summary = await s.PostAsync<FamilySafeSummaryDto>("shares/family-safe-summary",
            new FamilySafeSummaryRequest("Memory", memory.Id));

        summary.AiDraftAvailable.Should().BeTrue();
        summary.SuggestedSummary.Should().Be("A warm evening on the lake with Dad.");
        s.Ai.Prompts.Should().ContainSingle();
    }

    [Fact]
    public async Task Memory_suggestions_come_from_the_configured_ai()
    {
        using var s = await SessionAsync("""{"title":"Steering the boat home","tags":[{"kind":"theme","label":"trust"}]}""");
        var memory = await s.AddMemoryAsync();

        var suggestions = await s.PostAsync<MemorySuggestionsDto>($"memories/{memory.Id}/suggestions", new { });

        suggestions.AiDraftAvailable.Should().BeTrue();
        suggestions.SuggestedTitle.Should().Be("Steering the boat home");
        suggestions.Tags.Should().Contain(t => t.Label == "trust");
        s.Ai.Prompts.Should().ContainSingle();
    }

    [Fact]
    public async Task Opening_a_memory_does_not_call_the_ai_but_offers_it()
    {
        using var s = await SessionAsync("{}");
        var memory = await s.AddMemoryAsync();

        var suggestions = await s.PostAsync<MemorySuggestionsDto>($"memories/{memory.Id}/suggestions?ai=false", new { });

        suggestions.AiOffered.Should().BeTrue();
        suggestions.AiDraftAvailable.Should().BeFalse();
        suggestions.AiNote.Should().BeNull();
        s.Ai.Prompts.Should().BeEmpty();
    }

    [Fact]
    public async Task Nothing_reaches_the_ai_after_the_trial()
    {
        using var s = await SessionAsync("Should never be used.", requireSubscription: true);
        var memory = await s.AddMemoryAsync();
        await s.Client.GetAsync("/api/me/ai-access"); // starts the trial
        s.Ai.Prompts.Clear();
        s.Clock.Offset = TimeSpan.FromDays(8);

        foreach (var (path, body) in new (string, object)[]
        {
            ("story-drafts/chapter", new DraftChapterRequest([memory.Id])),
            ("story-drafts/this-week", new { }),
            ("kid-retellings/draft", new KidRetellingDraftRequest("Memory", memory.Id, "YoungChild"))
        })
        {
            var refused = await s.Client.PostAsJsonAsync($"/api/archives/{s.ArchiveId}/{path}", body);
            refused.StatusCode.Should().Be(HttpStatusCode.PaymentRequired, path);
        }

        // Sharing and tidying a memory still work, without AI, and say why.
        var summary = await s.PostAsync<FamilySafeSummaryDto>("shares/family-safe-summary",
            new FamilySafeSummaryRequest("Memory", memory.Id));
        summary.AiDraftAvailable.Should().BeFalse();
        summary.OriginalExcerpt.Should().Contain("Clear Lake");
        summary.AiNote.Should().Contain("trial has ended");

        var suggestions = await s.PostAsync<MemorySuggestionsDto>($"memories/{memory.Id}/suggestions", new { });
        suggestions.AiDraftAvailable.Should().BeFalse();
        suggestions.AiOffered.Should().BeFalse();
        suggestions.AiNote.Should().Contain("trial has ended");

        s.Ai.Prompts.Should().BeEmpty();
    }

    private static async Task<Session> SessionAsync(string reply, bool requireSubscription = false)
    {
        var ai = new FakeAi(reply);
        var clock = new AiSubscriptionTests.ShiftedClock();
        var factory = new StoryTimeApiFactory();
        var host = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ai:Provider"] = "ChatGPT",
                ["Ai:BaseUrl"] = "http://ai.test",
                ["Ai:ApiKey"] = "test-key",
                ["Ai:RequireSubscription"] = requireSubscription ? "true" : "false"
            }));
            b.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.AddHttpClient("storytime-ai").ConfigurePrimaryHttpMessageHandler(() => ai);
            });
        });
        var client = host.CreateClient();
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, $"live_{Guid.NewGuid():N}@example.com", "Live Tester");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return new Session(factory, client, auth.DefaultArchiveId!.Value, ai, clock);
    }

    private sealed record Session(
        StoryTimeApiFactory Factory,
        HttpClient Client,
        Guid ArchiveId,
        FakeAi Ai,
        AiSubscriptionTests.ShiftedClock Clock) : IDisposable
    {
        public Task<MemoryDto> AddMemoryAsync() =>
            PostAsync<MemoryDto>("memories", new CreateMemoryRequest("Clear Lake", Story));

        public async Task<T> PostAsync<T>(string path, object body)
        {
            var response = await Client.PostAsJsonAsync($"/api/archives/{ArchiveId}/{path}", body);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        public void Dispose() => Factory.Dispose();
    }

    /// <summary>Stands in for the AI company's server and records the chat prompts it receives.</summary>
    private sealed class FakeAi(string reply) : HttpMessageHandler
    {
        public List<string> Prompts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("/chat/completions"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            Prompts.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { choices = new[] { new { message = new { content = reply } } } })
            };
        }
    }
}
