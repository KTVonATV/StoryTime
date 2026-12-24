using StoryTime.Domain.Services;

namespace StoryTime.Application;

/// <summary>
/// Test/offline adapter: interview chat uses the same local <see cref="IAiTextProvider"/> (never a cloud split).
/// </summary>
public sealed class InterviewChatFromTextProvider : IInterviewChatProvider
{
    private readonly IAiTextProvider _inner;

    public InterviewChatFromTextProvider(IAiTextProvider inner) => _inner = inner;

    public string ProviderName => _inner.ProviderName;

    public bool IsCloud => false;

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
        _inner.CompleteAsync(systemPrompt, userPrompt, ct);

    public Task<string> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<(string Role, string Content)> conversationTurns,
        string followUpInstruction,
        CancellationToken ct = default) =>
        _inner.CompleteAsync(systemPrompt, AriaInterviewPrompt.UserPrompt(conversationTurns, followUpInstruction), ct);
}
