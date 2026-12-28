using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Auth;

namespace StoryTime.Infrastructure.Ai;

/// <summary>
/// Resolves effective AI settings from admin system settings, falling back to appsettings/env.
/// Interview chat is a separate override; everything else, including embeddings/search, uses the main provider.
/// </summary>
public sealed class AiSettingsService
{
    private readonly IConfiguration _configuration;
    private readonly ISystemSettingRepository _settings;

    public AiSettingsService(IConfiguration configuration, ISystemSettingRepository settings)
    {
        _configuration = configuration;
        _settings = settings;
    }

    public async Task<AiOptions> GetEffectiveAsync(CancellationToken ct = default)
    {
        var map = await LoadMapAsync(ct);
        var fromConfig = FromConfig();
        var options = new AiOptions
        {
            Provider = Pick(map, SystemSettingKeys.AiDefaultProvider, fromConfig.Provider),
            BaseUrl = Pick(map, SystemSettingKeys.AiBaseUrl, fromConfig.BaseUrl),
            ApiKey = Pick(map, SystemSettingKeys.AiApiKey, fromConfig.ApiKey),
            ChatModel = Pick(map, SystemSettingKeys.AiChatModel, fromConfig.ChatModel),
            EmbeddingModel = Pick(map, SystemSettingKeys.AiEmbeddingModel, fromConfig.EmbeddingModel),
            InterviewProvider = Pick(map, SystemSettingKeys.AiInterviewProvider, fromConfig.InterviewProvider),
            InterviewBaseUrl = Pick(map, SystemSettingKeys.AiInterviewBaseUrl, fromConfig.InterviewBaseUrl),
            InterviewApiKey = Pick(map, SystemSettingKeys.AiInterviewApiKey, fromConfig.InterviewApiKey),
            InterviewChatModel = Pick(map, SystemSettingKeys.AiInterviewChatModel, fromConfig.InterviewChatModel),
            InterviewWorkerKey = fromConfig.InterviewWorkerKey,
            RequireSubscription = string.Equals(
                Pick(map, SystemSettingKeys.AiRequireSubscription, fromConfig.RequireSubscription ? "true" : "false"),
                "true",
                StringComparison.OrdinalIgnoreCase)
        };

        AiProviderCatalog.ApplyDefaults(options);
        return options;
    }

    public async Task<InterviewLlmRuntime> GetInterviewRuntimeAsync(CancellationToken ct = default)
    {
        var options = await GetEffectiveAsync(ct);
        var interviewProvider = AiProviderCatalog.NormalizeInterviewProvider(options.InterviewProvider);

        if (AiProviderCatalog.IsCloudInterview(interviewProvider)
            && !string.IsNullOrWhiteSpace(options.InterviewApiKey))
        {
            return new InterviewLlmRuntime(
                interviewProvider,
                AiProviderCatalog.InterviewDisplayName(interviewProvider),
                IsCloud: true,
                UseDeterministic: false,
                options.InterviewBaseUrl,
                options.InterviewChatModel,
                options.InterviewApiKey);
        }

        // Local: never follow a cloud global provider. Tests use Deterministic.
        if (AiProviderCatalog.IsDeterministic(options.Provider))
        {
            return new InterviewLlmRuntime(
                "Local",
                AiProviderCatalog.InterviewDisplayName("Local", useDeterministic: true),
                IsCloud: false,
                UseDeterministic: true,
                BaseUrl: "",
                ChatModel: options.ChatModel,
                ApiKey: "");
        }

        var localUrl = options.Provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase)
            ? options.BaseUrl
            : "http://localhost:11434";
        var localModel = options.Provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase)
            ? options.ChatModel
            : "llama3.2";
        if (string.IsNullOrWhiteSpace(localUrl))
            localUrl = "http://localhost:11434";
        if (string.IsNullOrWhiteSpace(localModel))
            localModel = "llama3.2";

        return new InterviewLlmRuntime(
            "Local",
            AiProviderCatalog.InterviewDisplayName("Local"),
            IsCloud: false,
            UseDeterministic: false,
            localUrl,
            localModel,
            ApiKey: "");
    }

    public string? ResolveWorkerKey(AiOptions options)
    {
        var key = options.InterviewWorkerKey?.Trim();
        return string.IsNullOrWhiteSpace(key) ? null : key;
    }

    private AiOptions FromConfig() =>
        _configuration.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();

    private async Task<Dictionary<string, string>> LoadMapAsync(CancellationToken ct)
    {
        var stored = await _settings.ListAsync(ct);
        return stored.ToDictionary(s => s.Key, s => UnquoteJson(s.ValueJson), StringComparer.Ordinal);
    }

    private static string Pick(IReadOnlyDictionary<string, string> map, string key, string fallback) =>
        map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static string UnquoteJson(string valueJson)
    {
        var trimmed = valueJson?.Trim() ?? "";
        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
        {
            try
            {
                return JsonSerializer.Deserialize<string>(trimmed) ?? "";
            }
            catch
            {
                return trimmed.Trim('"');
            }
        }

        return trimmed;
    }
}
