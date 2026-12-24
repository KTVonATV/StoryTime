using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class InterviewWorkerConfiguredFactory : WebApplicationFactory<Program>
{
    public const string WorkerKey = "st-test-interview-worker-key-aaaaaaaaaaaaaaaaaaaaaaaa";
    public const string LiveKitSecret = "example-livekit-secret-only-used-in-this-test";
    public const string CloudApiKey = "xai-cloud-key-MUST-NOT-LEAK-to-unauthorized";

    private readonly string _dbName = Guid.NewGuid().ToString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        InterviewWorkerTestHost.Configure(builder, _dbName, WorkerKey, LiveKitSecret, CloudApiKey, "Grok");
    }
}

public class InterviewWorkerEmptyKeyFactory : WebApplicationFactory<Program>
{
    public const string LiveKitSecret = InterviewWorkerConfiguredFactory.LiveKitSecret;
    public const string CloudApiKey = InterviewWorkerConfiguredFactory.CloudApiKey;

    private readonly string _dbName = Guid.NewGuid().ToString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        InterviewWorkerTestHost.Configure(builder, _dbName, "", LiveKitSecret, CloudApiKey, "Grok");
    }
}

internal static class InterviewWorkerTestHost
{
    public static void Configure(
        IWebHostBuilder builder,
        string dbName,
        string workerKey,
        string liveKitSecret,
        string interviewApiKey,
        string interviewProvider)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("UseInMemoryDatabase", "true");
        builder.UseSetting("InMemoryDatabaseName", dbName);
        builder.UseSetting("ConnectionStrings:Redis", "");
        builder.UseSetting("Ai:Provider", "Deterministic");
        builder.UseSetting("Ai:InterviewProvider", interviewProvider);
        builder.UseSetting("Ai:InterviewApiKey", interviewApiKey);
        builder.UseSetting("Ai:InterviewWorkerKey", workerKey);
        builder.UseSetting("LiveKit:ApiSecret", liveKitSecret);
        builder.UseSetting("Immich:Enabled", "false");
        builder.UseSetting("Jwt:SigningKey", "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!");
        builder.UseSetting("Site:Name", "");
        builder.UseSetting("Site:Domain", "");
        builder.UseSetting("Site:Tagline", "");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["UseInMemoryDatabase"] = "true",
                ["InMemoryDatabaseName"] = dbName,
                ["ConnectionStrings:Redis"] = "",
                ["Ai:Provider"] = "Deterministic",
                ["Ai:InterviewProvider"] = interviewProvider,
                ["Ai:InterviewApiKey"] = interviewApiKey,
                ["Ai:InterviewWorkerKey"] = workerKey,
                ["LiveKit:ApiSecret"] = liveKitSecret,
                ["Immich:Enabled"] = "false",
                ["Jwt:SigningKey"] = "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!",
                ["ASPNETCORE_ENVIRONMENT"] = "Testing",
                ["Site:Name"] = "",
                ["Site:Domain"] = "",
                ["Site:Tagline"] = ""
            });
        });
    }
}

public class InterviewWorkerKeyTests : IClassFixture<InterviewWorkerConfiguredFactory>
{
    private readonly InterviewWorkerConfiguredFactory _factory;
    public InterviewWorkerKeyTests(InterviewWorkerConfiguredFactory factory) => _factory = factory;

    [Fact]
    public async Task Dedicated_Worker_Key_Returns_Interview_Config()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-StoryTime-Worker-Key", InterviewWorkerConfiguredFactory.WorkerKey);
        var response = await client.GetAsync("/api/internal/interview-llm");
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<InterviewLlmWorkerDto>();
        dto.Should().NotBeNull();
        dto!.IsCloud.Should().BeTrue();
        dto.Provider.Should().Be("Grok");
        dto.ApiKey.Should().Be(InterviewWorkerConfiguredFactory.CloudApiKey);
        dto.BaseUrl.Should().Contain("x.ai");
        dto.ChatModel.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task LiveKit_Secret_Does_Not_Authorize_Internal_Interview_Llm()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-StoryTime-Worker-Key", InterviewWorkerConfiguredFactory.LiveKitSecret);
        var response = await client.GetAsync("/api/internal/interview-llm");
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain(InterviewWorkerConfiguredFactory.CloudApiKey);
        body.Should().NotContain("MUST-NOT-LEAK");
        body.Should().NotContain("apiKey");
    }

    [Fact]
    public async Task Wrong_Worker_Key_Same_Length_Is_Unauthorized()
    {
        var client = _factory.CreateClient();
        var wrong = "x" + InterviewWorkerConfiguredFactory.WorkerKey[1..];
        wrong.Should().HaveLength(InterviewWorkerConfiguredFactory.WorkerKey.Length);
        client.DefaultRequestHeaders.Add("X-StoryTime-Worker-Key", wrong);
        var response = await client.GetAsync("/api/internal/interview-llm");
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain(InterviewWorkerConfiguredFactory.CloudApiKey);
    }
}

public class InterviewWorkerEmptyKeyTests : IClassFixture<InterviewWorkerEmptyKeyFactory>
{
    private readonly InterviewWorkerEmptyKeyFactory _factory;
    public InterviewWorkerEmptyKeyTests(InterviewWorkerEmptyKeyFactory factory) => _factory = factory;

    [Fact]
    public async Task Empty_Worker_Key_Fails_Closed_Even_With_LiveKit_Secret()
    {
        var anon = _factory.CreateClient();
        var missing = await anon.GetAsync("/api/internal/interview-llm");
        missing.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        (await missing.Content.ReadAsStringAsync()).Should().NotContain(InterviewWorkerEmptyKeyFactory.CloudApiKey);

        var liveKit = _factory.CreateClient();
        liveKit.DefaultRequestHeaders.Add("X-StoryTime-Worker-Key", InterviewWorkerEmptyKeyFactory.LiveKitSecret);
        var withLiveKit = await liveKit.GetAsync("/api/internal/interview-llm");
        withLiveKit.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        var body = await withLiveKit.Content.ReadAsStringAsync();
        body.Should().NotContain(InterviewWorkerEmptyKeyFactory.CloudApiKey);
        body.Should().NotContain("MUST-NOT-LEAK");
        body.Should().NotContain("apiKey");
    }

}

public class InterviewWorkerNoCloudKeyFactory : WebApplicationFactory<Program>
{
    public const string WorkerKey = InterviewWorkerConfiguredFactory.WorkerKey;
    private readonly string _dbName = Guid.NewGuid().ToString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        InterviewWorkerTestHost.Configure(
            builder,
            _dbName,
            WorkerKey,
            InterviewWorkerConfiguredFactory.LiveKitSecret,
            interviewApiKey: "",
            interviewProvider: "Grok");
    }
}

public class InterviewWorkerNoCloudKeyTests : IClassFixture<InterviewWorkerNoCloudKeyFactory>
{
    private readonly InterviewWorkerNoCloudKeyFactory _factory;
    public InterviewWorkerNoCloudKeyTests(InterviewWorkerNoCloudKeyFactory factory) => _factory = factory;

    [Fact]
    public async Task Grok_Without_Interview_Api_Key_Is_Not_Cloud()
    {
        var admin = _factory.CreateClient();
        var login = await admin.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("admin@storytime.local", "Admin!Passw0rd"));
        login.EnsureSuccessStatusCode();
        var adminAuth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);

        var publicDto = await admin.GetFromJsonAsync<InterviewLlmPublicDto>("/api/me/interview-llm");
        publicDto.Should().NotBeNull();
        publicDto!.IsCloud.Should().BeFalse();
        publicDto.Provider.Should().Be("Local");
        publicDto.ConsentCopy.Should().BeNull();

        var worker = _factory.CreateClient();
        worker.DefaultRequestHeaders.Add("X-StoryTime-Worker-Key", InterviewWorkerNoCloudKeyFactory.WorkerKey);
        var dto = await worker.GetFromJsonAsync<InterviewLlmWorkerDto>("/api/internal/interview-llm");
        dto.Should().NotBeNull();
        dto!.IsCloud.Should().BeFalse();
        dto.Provider.Should().Be("Local");
        dto.ApiKey.Should().BeEmpty();
    }
}
