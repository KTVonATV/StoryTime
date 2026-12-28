namespace StoryTime.Domain.Services;

/// <summary>Whether a call to the AI text provider would reach a real AI.</summary>
public enum AiTextAvailability
{
    Ready,
    /// <summary>Only the offline provider is set up. It must never write prose.</summary>
    NotConfigured,
    /// <summary>A real AI is set up, but this account's trial is over and it has no subscription.</summary>
    SubscriptionRequired
}

public interface IAiTextProvider
{
    /// <summary>
    /// For display. The configured provider is only known after a call, so use
    /// <see cref="GetAvailabilityAsync"/> to decide whether to use AI.
    /// </summary>
    string ProviderName { get; }

    Task<AiTextAvailability> GetAvailabilityAsync(CancellationToken ct = default) =>
        Task.FromResult(ProviderName.Contains("Deterministic", StringComparison.OrdinalIgnoreCase)
            ? AiTextAvailability.NotConfigured
            : AiTextAvailability.Ready);

    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
    Task<float[]> EmbedAsync(string text, CancellationToken ct = default);
}

/// <summary>
/// Interview chat only (typed Aria + LiveKit). Embeddings and search stay on <see cref="IAiTextProvider"/>.
/// </summary>
public interface IInterviewChatProvider
{
    string ProviderName { get; }
    bool IsCloud { get; }
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);

    /// <summary>
    /// Continue an interview: each stored turn is a chat message so the model
    /// chooses the next question from what was just said.
    /// </summary>
    Task<string> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<(string Role, string Content)> conversationTurns,
        string followUpInstruction,
        CancellationToken ct = default);
}

public interface ISpeechToTextProvider
{
    string ProviderName { get; }
    Task<string> TranscribeAsync(Stream audioStream, string fileName, CancellationToken ct = default);
}

public interface ITextToSpeechProvider
{
    string ProviderName { get; }
    Task<byte[]> SynthesizeAsync(string text, string? voice = null, CancellationToken ct = default);
}

public interface IMediaLibraryProvider
{
    string ProviderName { get; }
    Task<IReadOnlyList<ExternalMediaItem>> SearchAsync(MediaSearchQuery query, CancellationToken ct = default);
    Task<ExternalMediaItem?> GetAsync(string externalId, CancellationToken ct = default);
    Task<bool> TestConnectionAsync(CancellationToken ct = default);
}

public sealed record ExternalMediaItem(
    string ExternalId,
    string? Title,
    string? Description,
    string? MimeType,
    string? ThumbnailUrl,
    string? OriginalUrl,
    DateTimeOffset? CapturedAt,
    string? LocationLabel);

public sealed record MediaSearchQuery(
    int? Year = null,
    string? Location = null,
    string? PersonName = null,
    int Take = 20);


/// <summary>
/// Optional vision over the same configured AI stack. Deterministic / offline providers
/// report Unavailable rather than inventing detections (#54).
/// </summary>
public interface IAiVisionProvider
{
    string ProviderName { get; }
    Task<AiVisionResult> DescribeAsync(AiVisionRequest request, CancellationToken ct = default);
}

public sealed record AiVisionRequest(
    string SystemPrompt,
    string UserPrompt,
    byte[] ImageBytes,
    string MimeType);

public sealed record AiVisionResult(
    bool Available,
    string? Content,
    string? UnavailableReason = null);

/// <summary>
/// Reads stored photo bytes for an archive media asset (local storage / provider).
/// </summary>
public interface IMediaContentReader
{
    Task<MediaContentBytes?> GetContentAsync(Guid archiveId, Guid mediaId, CancellationToken ct = default);
}

public sealed record MediaContentBytes(byte[] Bytes, string ContentType, string FileName);
