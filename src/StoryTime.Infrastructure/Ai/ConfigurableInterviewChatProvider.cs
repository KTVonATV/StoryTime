using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Application;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Ai;

/// <summary>
/// Interview-only chat. Grok/ChatGPT overrides never apply to embeddings or search.
/// Default <c>Local</c> stays on Ollama (or Deterministic in tests).
/// </summary>
public sealed class ConfigurableInterviewChatProvider : IInterviewChatProvider
{
    private readonly AiSettingsService _settings;
    private readonly AiAccessService _access;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILoggerFactory _loggerFactory;
    private string _providerName = "Local (Ollama)";
    private bool _isCloud;

    public ConfigurableInterviewChatProvider(
        AiSettingsService settings,
        AiAccessService access,
        IHttpClientFactory httpFactory,
        ILoggerFactory loggerFactory)
    {
        _settings = settings;
        _access = access;
        _httpFactory = httpFactory;
        _loggerFactory = loggerFactory;
    }

    public string ProviderName => _providerName;

    public bool IsCloud => _isCloud;

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        await _access.EnsureAllowedAsync(ct);
        var runtime = await _settings.GetInterviewRuntimeAsync(ct);
        _providerName = runtime.DisplayName;
        _isCloud = runtime.IsCloud;
        var provider = Create(runtime);
        return await provider.CompleteAsync(systemPrompt, userPrompt, ct);
    }

    public async Task<string> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<(string Role, string Content)> conversationTurns,
        string followUpInstruction,
        CancellationToken ct = default)
    {
        await _access.EnsureAllowedAsync(ct);
        var runtime = await _settings.GetInterviewRuntimeAsync(ct);
        _providerName = runtime.DisplayName;
        _isCloud = runtime.IsCloud;
        var provider = Create(runtime);

        if (runtime.UseDeterministic || provider is DeterministicAiProvider)
        {
            return await provider.CompleteAsync(
                systemPrompt,
                AriaInterviewPrompt.UserPrompt(conversationTurns, followUpInstruction),
                ct);
        }

        var messages = AriaInterviewPrompt.ToChatMessages(conversationTurns, followUpInstruction);
        return provider switch
        {
            OpenAiCompatibleAiProvider openai => await openai.CompleteAsync(systemPrompt, messages, ct),
            OllamaAiProvider ollama => await ollama.CompleteAsync(systemPrompt, messages, ct),
            _ => await provider.CompleteAsync(systemPrompt, AriaInterviewPrompt.UserPrompt(conversationTurns, followUpInstruction), ct)
        };
    }

    private IAiTextProvider Create(InterviewLlmRuntime runtime)
    {
        if (runtime.UseDeterministic)
            return new DeterministicAiProvider();

        if (!runtime.IsCloud)
        {
            var client = CreateClient(runtime.BaseUrl);
            return new OllamaAiProvider(client, Options.Create(runtime.ToAiOptions()));
        }

        var cloud = CreateClient(runtime.BaseUrl);
        return new OpenAiCompatibleAiProvider(
            cloud,
            Options.Create(runtime.ToAiOptions()),
            _loggerFactory.CreateLogger<OpenAiCompatibleAiProvider>());
    }

    private HttpClient CreateClient(string baseUrl)
    {
        var client = _httpFactory.CreateClient("storytime-interview");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromMinutes(5);
        return client;
    }
}
