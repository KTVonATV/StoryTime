using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Ai;

/// <summary>
/// Routes AI calls to the provider selected in admin settings or configuration.
/// </summary>
public sealed class ConfigurableAiProvider : IAiTextProvider
{
    private readonly AiSettingsService _settings;
    private readonly AiAccessService _access;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILoggerFactory _loggerFactory;
    private string _providerName = "Deterministic";

    public ConfigurableAiProvider(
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

    public async Task<AiTextAvailability> GetAvailabilityAsync(CancellationToken ct = default)
    {
        var options = await _settings.GetEffectiveAsync(ct);
        _providerName = AiProviderCatalog.DisplayName(options.Provider);
        if (!IsRealAi(options.Provider))
            return AiTextAvailability.NotConfigured;
        return await _access.IsAllowedAsync(ct)
            ? AiTextAvailability.Ready
            : AiTextAvailability.SubscriptionRequired;
    }

    /// <summary>Unknown provider names run offline, as in <see cref="ResolveAsync"/>.</summary>
    private static bool IsRealAi(string provider) =>
        provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase)
        || provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase)
        || AiProviderCatalog.UsesOpenAiApi(provider);

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        var provider = await ResolveAsync(ct);
        return await provider.CompleteAsync(systemPrompt, userPrompt, ct);
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        var provider = await ResolveAsync(ct);
        return await provider.EmbedAsync(text, ct);
    }

    private async Task<IAiTextProvider> ResolveAsync(CancellationToken ct)
    {
        // Callers already fall back to non-AI results when a provider call fails.
        await _access.EnsureAllowedAsync(ct);
        var options = await _settings.GetEffectiveAsync(ct);
        _providerName = AiProviderCatalog.DisplayName(options.Provider);

        if (AiProviderCatalog.IsDeterministic(options.Provider))
            return new DeterministicAiProvider();

        if (options.Provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            var client = CreateClient(options.BaseUrl);
            return new OllamaAiProvider(client, Options.Create(options));
        }

        if (options.Provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            var client = CreateClient(options.BaseUrl);
            return new GeminiAiProvider(
                client,
                Options.Create(options),
                _loggerFactory.CreateLogger<GeminiAiProvider>());
        }

        if (AiProviderCatalog.UsesOpenAiApi(options.Provider))
        {
            var client = CreateClient(options.BaseUrl);
            return new OpenAiCompatibleAiProvider(
                client,
                Options.Create(options),
                _loggerFactory.CreateLogger<OpenAiCompatibleAiProvider>());
        }

        _providerName = AiProviderCatalog.DisplayName("Deterministic");
        return new DeterministicAiProvider();
    }

    private HttpClient CreateClient(string baseUrl)
    {
        var client = _httpFactory.CreateClient("storytime-ai");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromMinutes(5);
        return client;
    }
}
