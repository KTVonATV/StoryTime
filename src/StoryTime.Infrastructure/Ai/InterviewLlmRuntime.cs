namespace StoryTime.Infrastructure.Ai;

/// <summary>Server-side interview LLM resolution. Never send <see cref="ApiKey"/> to the browser.</summary>
public sealed record InterviewLlmRuntime(
    string Provider,
    string DisplayName,
    bool IsCloud,
    bool UseDeterministic,
    string BaseUrl,
    string ChatModel,
    string ApiKey)
{
    public AiOptions ToAiOptions() => new()
    {
        Provider = IsCloud ? Provider : UseDeterministic ? "Deterministic" : "Ollama",
        BaseUrl = BaseUrl,
        ApiKey = ApiKey,
        ChatModel = ChatModel
    };
}
