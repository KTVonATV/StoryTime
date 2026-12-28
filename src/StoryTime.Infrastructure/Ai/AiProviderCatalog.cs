namespace StoryTime.Infrastructure.Ai;

public static class AiProviderCatalog
{
    public static readonly IReadOnlyList<string> SelectableProviders =
    [
        "Deterministic",
        "Ollama",
        "ChatGPT",
        "Gemini",
        "Grok",
        "OpenAICompatible"
    ];

    public static readonly IReadOnlyList<string> InterviewProviders =
    [
        "Local",
        "Grok",
        "ChatGPT"
    ];

    public static string DisplayName(string provider) => provider switch
    {
        "ChatGPT" or "OpenAI" => "ChatGPT (OpenAI)",
        "OpenAICompatible" => "OpenAI-compatible",
        "Deterministic" => "Deterministic (offline)",
        _ => provider
    };

    public static void ApplyDefaults(AiOptions options)
    {
        options.Provider = NormalizeProvider(options.Provider);
        switch (options.Provider.ToLowerInvariant())
        {
            case "ollama":
                options.BaseUrl = CoalesceBaseUrl(options.BaseUrl, "http://localhost:11434");
                options.ChatModel = CoalesceModel(options.ChatModel, "llama3.2");
                options.EmbeddingModel = CoalesceModel(options.EmbeddingModel, "nomic-embed-text");
                break;
            case "chatgpt":
                options.BaseUrl = CoalesceBaseUrl(options.BaseUrl, "https://api.openai.com");
                options.ChatModel = CoalesceModel(options.ChatModel, "gpt-4o-mini");
                options.EmbeddingModel = CoalesceModel(options.EmbeddingModel, "text-embedding-3-small");
                break;
            case "gemini":
                options.BaseUrl = CoalesceBaseUrl(options.BaseUrl, "https://generativelanguage.googleapis.com");
                options.ChatModel = CoalesceModel(options.ChatModel, "gemini-2.0-flash");
                options.EmbeddingModel = CoalesceModel(options.EmbeddingModel, "text-embedding-004");
                break;
            case "grok":
                options.BaseUrl = CoalesceBaseUrl(options.BaseUrl, "https://api.x.ai");
                options.ChatModel = CoalesceModel(options.ChatModel, "grok-2-latest");
                options.EmbeddingModel = CoalesceModel(options.EmbeddingModel, "text-embedding-3-small");
                break;
            case "openaicompatible":
                options.BaseUrl = CoalesceBaseUrl(options.BaseUrl, "http://localhost:8080");
                options.ChatModel = CoalesceModel(options.ChatModel, "default");
                options.EmbeddingModel = CoalesceModel(options.EmbeddingModel, "default");
                break;
        }

        ApplyInterviewDefaults(options);
    }

    public static bool UsesOpenAiApi(string provider) =>
        provider.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase)
        || provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase)
        || provider.Equals("Grok", StringComparison.OrdinalIgnoreCase)
        || provider.Equals("OpenAICompatible", StringComparison.OrdinalIgnoreCase);

    public static bool IsDeterministic(string provider) =>
        provider.Equals("Deterministic", StringComparison.OrdinalIgnoreCase);

    public static string NormalizeInterviewProvider(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
            return "Local";

        return provider.Trim() switch
        {
            var p when p.Equals("ollama", StringComparison.OrdinalIgnoreCase) => "Local",
            var p when p.Equals("openai", StringComparison.OrdinalIgnoreCase) => "ChatGPT",
            var p when p.Equals("xai", StringComparison.OrdinalIgnoreCase) => "Grok",
            var p when p.Equals("xAI", StringComparison.OrdinalIgnoreCase) => "Grok",
            _ => provider.Trim()
        };
    }

    public static bool IsCloudInterview(string? provider)
    {
        var p = NormalizeInterviewProvider(provider);
        return p.Equals("Grok", StringComparison.OrdinalIgnoreCase)
               || p.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase);
    }

    public static string InterviewDisplayName(string? provider, bool useDeterministic = false)
    {
        var p = NormalizeInterviewProvider(provider);
        if (p.Equals("Grok", StringComparison.OrdinalIgnoreCase))
            return "Grok (xAI)";
        if (p.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase))
            return "ChatGPT (OpenAI)";
        return useDeterministic ? "Local (Deterministic)" : "Local (Ollama)";
    }

    public static string? InterviewConsentCopy(string? provider)
    {
        var p = NormalizeInterviewProvider(provider);
        if (p.Equals("Grok", StringComparison.OrdinalIgnoreCase))
            return "This session uses Grok (xAI). Answers you give Aria are sent to xAI so she can ask follow-ups. Stories by Campfire does not train on them. Search and other AI features use this site's main AI, which may be a different service. You can switch Interview back to Local (Ollama) in Admin.";
        if (p.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase))
            return "This session uses ChatGPT (OpenAI). Answers you give Aria are sent to OpenAI so she can ask follow-ups. Stories by Campfire does not train on them. Search and other AI features use this site's main AI, which may be a different service. You can switch Interview back to Local (Ollama) in Admin.";
        return null;
    }

    public static void ApplyInterviewDefaults(AiOptions options)
    {
        options.InterviewProvider = NormalizeInterviewProvider(options.InterviewProvider);
        if (!IsCloudInterview(options.InterviewProvider))
            return;

        if (options.InterviewProvider.Equals("Grok", StringComparison.OrdinalIgnoreCase))
        {
            options.InterviewBaseUrl = CoalesceBaseUrl(options.InterviewBaseUrl, "https://api.x.ai");
            options.InterviewChatModel = CoalesceModel(options.InterviewChatModel, "grok-2-latest");
        }
        else
        {
            options.InterviewBaseUrl = CoalesceBaseUrl(options.InterviewBaseUrl, "https://api.openai.com");
            options.InterviewChatModel = CoalesceModel(options.InterviewChatModel, "gpt-4o-mini");
        }
    }

    public static string OpenAiCompatibleV1Base(string baseUrl)
    {
        var trimmed = (baseUrl ?? "").Trim().TrimEnd('/');
        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            return trimmed;
        return string.IsNullOrWhiteSpace(trimmed) ? trimmed : trimmed + "/v1";
    }

    private static string NormalizeProvider(string provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
            return "Deterministic";

        return provider.Trim() switch
        {
            var p when p.Equals("openai", StringComparison.OrdinalIgnoreCase) => "ChatGPT",
            var p when p.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase) => "OpenAICompatible",
            _ => provider.Trim()
        };
    }

    private static string CoalesceBaseUrl(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().TrimEnd('/');

    private static string CoalesceModel(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
