using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;

namespace StoryTime.Api.Tests;

/// <summary>AI is free for 7 days, then for subscribers only, when the site requires a subscription.</summary>
public class AiSubscriptionTests : IClassFixture<AiSubscriptionTests.PaidAiFactory>
{
    public sealed class ShiftedClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;
    }

    public sealed class PaidAiFactory : StoryTimeApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Ai:RequireSubscription", "true");
        }
    }

    private readonly PaidAiFactory _factory;
    public AiSubscriptionTests(PaidAiFactory factory) => _factory = factory;

    [Fact]
    public async Task Trial_starts_on_first_use_and_lasts_seven_days()
    {
        var s = await SessionAsync();

        var access = await s.AccessAsync();

        access.Should().Match<AiAccessDto>(a => a.Allowed && a.Status == AiAccessStatus.Trial);
        access.TrialEndsAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(7), TimeSpan.FromMinutes(1));
        (await s.StartInterviewAsync()).StatusCode.Should().Be(HttpStatusCode.OK);

        s.Clock.Offset = TimeSpan.FromDays(3);
        (await s.AccessAsync()).TrialEndsAt.Should().Be(access.TrialEndsAt, "the trial must not restart");
    }

    [Theory]
    [InlineData("conversations", """{"title":"New sit-down"}""")]
    [InlineData("search/ask", """{"question":"Who taught me to swim?"}""")]
    [InlineData("narratives/generate", """{"kind":"Memoir","title":"My life"}""")]
    [InlineData("story-drafts/chapter", "{}")]
    [InlineData("story-drafts/this-week", "{}")]
    [InlineData("kid-retellings/draft", "{}")]
    [InlineData("speech/synthesize", """{"text":"Hello"}""")]
    [InlineData("interview/livekit-token", """{"conversationId":"7a0f7e0e-3c56-4c3f-9a50-6d6b6a7f0001"}""")]
    public async Task Ai_features_are_refused_after_the_trial(string path, string json)
    {
        var s = await SessionAsync();
        await s.AccessAsync();
        s.Clock.Offset = TimeSpan.FromDays(8);

        var response = await s.Client.PostAsync($"/api/archives/{s.ArchiveId}/{path}",
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        (await response.Content.ReadAsStringAsync()).Should().Contain("ai_subscription_required");
        (await s.AccessAsync()).Should().Match<AiAccessDto>(a => !a.Allowed && a.Status == AiAccessStatus.Ended);
    }

    [Fact]
    public async Task Transcription_is_refused_after_the_trial()
    {
        var s = await SessionAsync();
        await s.AccessAsync();
        s.Clock.Offset = TimeSpan.FromDays(8);
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent([1, 2, 3]), "file", "turn.wav" }
        };

        var response = await s.Client.PostAsync($"/api/archives/{s.ArchiveId}/speech/transcribe", form);

        response.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
    }

    [Fact]
    public async Task Free_account_keeps_writing_searching_and_exporting()
    {
        var s = await SessionAsync();
        await s.AccessAsync();
        s.Clock.Offset = TimeSpan.FromDays(30);
        var root = $"/api/archives/{s.ArchiveId}";

        (await s.Client.PostAsJsonAsync($"{root}/memories",
            new CreateMemoryRequest("Clear Lake", "We swam at Clear Lake every summer."))).EnsureSuccessStatusCode();
        var search = await s.Client.PostAsJsonAsync($"{root}/search", new SearchRequest("Clear Lake"));
        search.EnsureSuccessStatusCode();
        (await search.Content.ReadFromJsonAsync<List<SearchHitDto>>())!
            .Should().Contain(h => h.Title == "Clear Lake", "search falls back to matching words");
        (await s.Client.GetAsync($"{root}/coverage/prompts")).EnsureSuccessStatusCode();
        (await s.Client.PostAsync($"{root}/coverage/prompts/refresh", null)).EnsureSuccessStatusCode();
        (await s.Client.GetAsync($"{root}/memoir")).EnsureSuccessStatusCode();
        (await s.Client.GetAsync($"{root}/export")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Interview_under_way_when_the_trial_ends_can_be_finished_and_saved()
    {
        var s = await SessionAsync();
        await s.AccessAsync();
        var conversation = (await (await s.StartInterviewAsync()).Content.ReadFromJsonAsync<ConversationDto>())!;
        var root = $"/api/archives/{s.ArchiveId}/conversations/{conversation.Id}";

        s.Clock.Offset = TimeSpan.FromDays(7) + TimeSpan.FromHours(1);
        (await s.AccessAsync()).Allowed.Should().BeFalse("no new interview is offered");
        (await s.Client.PostAsync($"{root}/next-question", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        s.Clock.Offset = TimeSpan.FromDays(9);
        (await s.Client.PostAsync($"{root}/next-question", null)).StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        (await s.Client.PostAsJsonAsync($"{root}/turns",
            new AddTurnRequest("user", "We painted the porch in 1974 and Dad laughed all day."))).EnsureSuccessStatusCode();
        var saved = await s.Client.PostAsJsonAsync($"{root}/save-story", new SaveSessionStoryRequest(true));
        saved.EnsureSuccessStatusCode();
        (await saved.Content.ReadFromJsonAsync<SaveSessionStoryResult>())!.Saved.Should().BeTrue();
    }

    [Fact]
    public async Task Admin_can_turn_a_subscription_on_and_off()
    {
        var s = await SessionAsync();
        await s.AccessAsync();
        s.Clock.Offset = TimeSpan.FromDays(8);
        var admin = await s.AdminAsync();
        var users = (await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users"))!;
        var url = $"/api/admin/users/{users.Single(u => u.Email == s.Email).Id}/ai-subscription";

        (await s.Client.PutAsJsonAsync(url, new UpdateAiSubscriptionRequest(true)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "people cannot subscribe themselves");

        (await admin.PutAsJsonAsync(url, new UpdateAiSubscriptionRequest(true))).EnsureSuccessStatusCode();
        (await s.AccessAsync()).Status.Should().Be(AiAccessStatus.Subscribed);
        (await s.StartInterviewAsync()).StatusCode.Should().Be(HttpStatusCode.OK);

        (await admin.PutAsJsonAsync(url, new UpdateAiSubscriptionRequest(false))).EnsureSuccessStatusCode();
        (await s.StartInterviewAsync()).StatusCode.Should().Be(HttpStatusCode.PaymentRequired);

        (await admin.GetFromJsonAsync<AiAccessDto>("/api/me/ai-access"))!.Status.Should().Be(AiAccessStatus.Unlimited);
    }

    [Fact]
    public async Task Admin_switch_applies_without_a_restart()
    {
        using var factory = new StoryTimeApiFactory();
        var s = await SessionAsync(factory);
        (await s.AccessAsync()).Status.Should().Be(AiAccessStatus.Unlimited, "self-hosters are not limited by default");
        (await s.Client.GetFromJsonAsync<AuthFeaturesDto>("/api/auth/features"))!.AiRequiresSubscription.Should().BeFalse();

        var admin = await s.AdminAsync();
        // The admin page sends Ai.* values as JSON strings.
        (await admin.PutAsJsonAsync("/api/admin/settings", new UpsertSystemSettingsRequest(
            new Dictionary<string, string> { ["Ai.RequireSubscription"] = "\"true\"" }))).EnsureSuccessStatusCode();

        (await s.AccessAsync()).Status.Should().Be(AiAccessStatus.Trial);
        (await s.Client.GetFromJsonAsync<AuthFeaturesDto>("/api/auth/features"))!.AiRequiresSubscription.Should().BeTrue();
    }

    [Fact]
    public async Task Providers_refuse_when_no_account_is_known()
    {
        using var scope = _factory.Services.CreateScope();
        var ai = scope.ServiceProvider.GetRequiredService<IAiTextProvider>();

        await ai.Invoking(p => p.EmbedAsync("anything")).Should().ThrowAsync<AiSubscriptionRequiredException>();
    }

    private Task<Session> SessionAsync() => SessionAsync(_factory);

    private static async Task<Session> SessionAsync(StoryTimeApiFactory factory)
    {
        var clock = new ShiftedClock();
        var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(clock)));
        var client = host.CreateClient();
        var email = $"ai_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Ai Tester");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return new Session(host, client, auth.DefaultArchiveId!.Value, email, clock);
    }

    private sealed record Session(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Host,
        HttpClient Client,
        Guid ArchiveId,
        string Email,
        ShiftedClock Clock)
    {
        public async Task<AiAccessDto> AccessAsync() =>
            (await Client.GetFromJsonAsync<AiAccessDto>("/api/me/ai-access"))!;

        public Task<HttpResponseMessage> StartInterviewAsync() =>
            Client.PostAsJsonAsync($"/api/archives/{ArchiveId}/conversations", new CreateConversationRequest("Sit-down"));

        public async Task<HttpClient> AdminAsync()
        {
            var admin = Host.CreateClient();
            var login = await admin.PostAsJsonAsync("/api/auth/login",
                new AuthLoginRequest("admin@storytime.local", "Admin!Passw0rd"));
            login.EnsureSuccessStatusCode();
            var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
            admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
            return admin;
        }
    }
}
