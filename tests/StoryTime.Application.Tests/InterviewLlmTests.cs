using FluentAssertions;
using Microsoft.Extensions.Configuration;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Auth;

namespace StoryTime.Application.Tests;

public class InterviewLlmTests
{
    private sealed class MemorySettings : ISystemSettingRepository
    {
        private readonly List<SystemSetting> _items = [];

        public Task<SystemSetting?> GetByKeyAsync(string key, CancellationToken ct = default) =>
            Task.FromResult(_items.FirstOrDefault(s => s.Key == key));

        public Task<IReadOnlyList<SystemSetting>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SystemSetting>>(_items.ToList());

        public Task AddAsync(SystemSetting setting, CancellationToken ct = default)
        {
            _items.Add(setting);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;

        public void Put(string key, string value) =>
            _items.Add(SystemSetting.Create(key, System.Text.Json.JsonSerializer.Serialize(value)));
    }

    private static AiSettingsService Service(MemorySettings settings, Dictionary<string, string?> config) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(config).Build(), settings);

    [Fact]
    public async Task Default_Interview_Stays_Local_Even_When_Global_Is_Grok()
    {
        var settings = new MemorySettings();
        var svc = Service(settings, new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "Grok",
            ["Ai:BaseUrl"] = "https://api.x.ai",
            ["Ai:ApiKey"] = "sk-global-SHOULD-NOT-BE-USED-FOR-INTERVIEW",
            ["Ai:ChatModel"] = "grok-2-latest",
            ["Ai:InterviewProvider"] = "Local"
        });

        var global = await svc.GetEffectiveAsync();
        global.Provider.Should().Be("Grok");
        global.ApiKey.Should().Contain("SHOULD-NOT-BE-USED");

        var interview = await svc.GetInterviewRuntimeAsync();
        interview.Provider.Should().Be("Local");
        interview.IsCloud.Should().BeFalse();
        interview.DisplayName.Should().Be("Local (Ollama)");
        interview.ApiKey.Should().BeEmpty();
        interview.BaseUrl.Should().NotContain("x.ai");
        interview.BaseUrl.Should().Contain("11434");
    }

    [Fact]
    public async Task Grok_Interview_Does_Not_Move_Embeddings_Off_Ollama()
    {
        var settings = new MemorySettings();
        settings.Put(SystemSettingKeys.AiDefaultProvider, "Ollama");
        settings.Put(SystemSettingKeys.AiBaseUrl, "http://ollama.internal:11434");
        settings.Put(SystemSettingKeys.AiChatModel, "llama3.2:3b");
        settings.Put(SystemSettingKeys.AiEmbeddingModel, "nomic-embed-text");
        settings.Put(SystemSettingKeys.AiInterviewProvider, "Grok");
        settings.Put(SystemSettingKeys.AiInterviewApiKey, "xai-secret-INTERVIEW-ONLY");
        settings.Put(SystemSettingKeys.AiInterviewChatModel, "grok-2-latest");

        var svc = Service(settings, new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "Ollama",
            ["Ai:BaseUrl"] = "http://ollama.internal:11434"
        });

        var global = await svc.GetEffectiveAsync();
        global.Provider.Should().Be("Ollama");
        global.BaseUrl.Should().Contain("ollama.internal");
        global.EmbeddingModel.Should().Be("nomic-embed-text");
        global.ApiKey.Should().BeEmpty();

        var interview = await svc.GetInterviewRuntimeAsync();
        interview.IsCloud.Should().BeTrue();
        interview.Provider.Should().Be("Grok");
        interview.DisplayName.Should().Be("Grok (xAI)");
        interview.BaseUrl.Should().Contain("api.x.ai");
        interview.ChatModel.Should().Be("grok-2-latest");
        interview.ApiKey.Should().Be("xai-secret-INTERVIEW-ONLY");
        interview.BaseUrl.Should().NotContain("ollama");
    }

    [Fact]
    public async Task ChatGPT_Interview_Uses_OpenAI_And_Keeps_Search_Local()
    {
        var settings = new MemorySettings();
        var svc = Service(settings, new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "Ollama",
            ["Ai:BaseUrl"] = "http://localhost:11434",
            ["Ai:EmbeddingModel"] = "nomic-embed-text",
            ["Ai:InterviewProvider"] = "ChatGPT",
            ["Ai:InterviewApiKey"] = "sk-openai-interview",
        });

        var global = await svc.GetEffectiveAsync();
        global.Provider.Should().Be("Ollama");
        global.EmbeddingModel.Should().Be("nomic-embed-text");

        var interview = await svc.GetInterviewRuntimeAsync();
        interview.Provider.Should().Be("ChatGPT");
        interview.DisplayName.Should().Be("ChatGPT (OpenAI)");
        interview.BaseUrl.Should().Contain("api.openai.com");
        interview.ApiKey.Should().Be("sk-openai-interview");
        AiProviderCatalog.InterviewConsentCopy(interview.Provider).Should().Contain("OpenAI");
        AiProviderCatalog.InterviewConsentCopy(interview.Provider).Should().Contain("does not train");
    }

    [Fact]
    public async Task Deterministic_Local_Interview_Used_In_Tests()
    {
        var svc = Service(new MemorySettings(), new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "Deterministic"
        });
        var interview = await svc.GetInterviewRuntimeAsync();
        interview.UseDeterministic.Should().BeTrue();
        interview.IsCloud.Should().BeFalse();
        interview.DisplayName.Should().Be("Local (Deterministic)");
        interview.ApiKey.Should().BeEmpty();
    }

    [Fact]
    public void Public_Dto_And_Admin_List_Do_Not_Serialize_Keys()
    {
        var publicDto = new InterviewLlmPublicDto("Grok", "Grok (xAI)", true, AiProviderCatalog.InterviewConsentCopy("Grok"));
        var json = System.Text.Json.JsonSerializer.Serialize(publicDto);
        json.Should().NotContain("ApiKey");
        json.Should().NotContain("sk-");
        json.Should().Contain("does not train");

        AdminSettingsService.IsSecretSetting(SystemSettingKeys.AiApiKey).Should().BeTrue();
        AdminSettingsService.IsSecretSetting(SystemSettingKeys.AiInterviewApiKey).Should().BeTrue();
        AdminSettingsService.RedactSettingValue(SystemSettingKeys.AiInterviewApiKey, "\"sk-secret\"")
            .Should().Be("\"\"");
        AdminSettingsService.RedactSettingValue("Ai.ChatModel", "\"llama3.2\"").Should().Be("\"llama3.2\"");
    }

    [Fact]
    public void InterviewChatAdapter_Is_Not_Cloud()
    {
        var adapter = new InterviewChatFromTextProvider(new DeterministicAiProvider());
        adapter.IsCloud.Should().BeFalse();
        adapter.ProviderName.Should().Be("Deterministic");
    }

    [Fact]
    public async Task InterviewChatAdapter_Follows_The_Told_Scene()
    {
        var adapter = new InterviewChatFromTextProvider(new DeterministicAiProvider());
        var question = await adapter.CompleteAsync(
            AriaInterviewPrompt.SystemInstructions("Seed"),
            [
                ("assistant", "When did you last move?"),
                ("user", "We left the yellow house on Oak Street in June of 1987. My brother and I packed the truck until dusk, then sat on the porch with lemonade.")
            ],
            AriaInterviewPrompt.FollowUpInstruction("Seed", false));
        question.Should().Be("What happened next in that scene?");
    }

    [Fact]
    public async Task Grok_Without_Api_Key_Is_Not_Cloud()
    {
        var svc = Service(new MemorySettings(), new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "Ollama",
            ["Ai:BaseUrl"] = "http://localhost:11434",
            ["Ai:InterviewProvider"] = "Grok",
            ["Ai:InterviewApiKey"] = ""
        });

        var interview = await svc.GetInterviewRuntimeAsync();
        interview.IsCloud.Should().BeFalse();
        interview.Provider.Should().Be("Local");
        interview.ApiKey.Should().BeEmpty();
        interview.DisplayName.Should().Be("Local (Ollama)");
    }

    [Fact]
    public async Task ChatGPT_Without_Api_Key_Is_Not_Cloud()
    {
        var svc = Service(new MemorySettings(), new Dictionary<string, string?>
        {
            ["Ai:InterviewProvider"] = "ChatGPT",
            ["Ai:InterviewApiKey"] = "   "
        });

        var interview = await svc.GetInterviewRuntimeAsync();
        interview.IsCloud.Should().BeFalse();
        interview.Provider.Should().Be("Local");
        interview.ApiKey.Should().BeEmpty();
    }

    [Fact]
    public void Dedicated_Worker_Key_Matches_Constant_Time_And_Rejects_LiveKit_Fallback()
    {
        const string dedicated = "st-test-interview-worker-key-aaaaaaaaaaaaaaaaaaaaaaaa";
        InterviewWorkerAuth.Matches(dedicated, dedicated).Should().BeTrue();
        InterviewWorkerAuth.Matches("  " + dedicated + "  ", dedicated).Should().BeTrue();
        InterviewWorkerAuth.Matches(dedicated, "wrong-key-same-ish-length-bbbbbbbbbbbbbbbbbbbb").Should().BeFalse();
        InterviewWorkerAuth.Matches(dedicated, "short").Should().BeFalse();
        InterviewWorkerAuth.Matches("", dedicated).Should().BeFalse();
        InterviewWorkerAuth.Matches("   ", dedicated).Should().BeFalse();
        InterviewWorkerAuth.Matches(null, dedicated).Should().BeFalse();
        InterviewWorkerAuth.Matches(dedicated, "").Should().BeFalse();
        InterviewWorkerAuth.Matches(dedicated, null).Should().BeFalse();
        InterviewWorkerAuth.Matches("example-livekit-secret-only-used-in-this-test",
            "example-livekit-secret-only-used-in-this-test").Should().BeTrue();

        var svc = Service(new MemorySettings(), new Dictionary<string, string?>
        {
            ["Ai:InterviewWorkerKey"] = "",
            ["LiveKit:ApiSecret"] = "example-livekit-secret-only-used-in-this-test"
        });
        svc.ResolveWorkerKey(new AiOptions { InterviewWorkerKey = "" }).Should().BeNull();
        svc.ResolveWorkerKey(new AiOptions { InterviewWorkerKey = "   " }).Should().BeNull();
        svc.ResolveWorkerKey(new AiOptions { InterviewWorkerKey = dedicated }).Should().Be(dedicated);
    }

    [Fact]
    public void Interview_Agent_And_Compose_Wire_Api_Base_And_Dedicated_Worker_Key()
    {
        var root = RepoRoot();
        var agent = File.ReadAllText(Path.Combine(root, "agents", "interview", "agent.py"));
        agent.Should().Contain("STORYTIME_API_BASE_URL");
        agent.Should().Contain("STORYTIME_WORKER_KEY");
        agent.Should().NotContain("LIVEKIT_API_SECRET");
        agent.Should().Contain("openai.LLM(model=model, base_url=base_url, api_key=api_key)");

        var compose = File.ReadAllText(Path.Combine(root, "docker-compose.yml"));
        compose.Should().Contain("Ai__InterviewWorkerKey: ${AI_INTERVIEW_WORKER_KEY:-}", "an unset key must stay empty and fail closed");

        var envExample = File.ReadAllText(Path.Combine(root, ".env.example"));
        envExample.Should().Contain("AI_INTERVIEW_WORKER_KEY=");
        envExample.Should().Contain("openssl rand -hex 32");
        envExample.Should().Contain("no LiveKit secret fallback");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "docker-compose.yml"))
                && File.Exists(Path.Combine(dir.FullName, "agents", "interview", "agent.py")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate storytime repo root.");
    }
}
