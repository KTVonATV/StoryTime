using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Application;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Ai;

public class AiOptions
{
    public const string SectionName = "Ai";
    public string Provider { get; set; } = "Deterministic"; // Deterministic | Ollama | ChatGPT | Gemini | Grok | OpenAICompatible
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = string.Empty;
    public string EmbeddingModel { get; set; } = string.Empty;
    /// <summary>Interview-only override: Local (default), Grok, or ChatGPT.</summary>
    public string InterviewProvider { get; set; } = "Local";
    public string InterviewBaseUrl { get; set; } = string.Empty;
    public string InterviewApiKey { get; set; } = string.Empty;
    public string InterviewChatModel { get; set; } = string.Empty;
    public string InterviewWorkerKey { get; set; } = string.Empty;
    /// <summary>Limit AI to a trial and then to subscribers. Off for people who host with their own AI.</summary>
    public bool RequireSubscription { get; set; }
}

/// <summary>
/// Offline-safe provider used for tests and air-gapped installs. Never sends personal data anywhere.
/// </summary>
public sealed class DeterministicAiProvider : IAiTextProvider
{
    public string ProviderName => "Deterministic";

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        if (systemPrompt.Contains("life-story interviewer", StringComparison.OrdinalIgnoreCase))
        {
            if (userPrompt.Contains("Narrator:", StringComparison.OrdinalIgnoreCase))
            {
                var last = userPrompt.Split("Narrator:", StringSplitOptions.None)[^1];
                var clip = last.Split("```", 2)[0].Trim();
                if (clip.Length < 80)
                    return Task.FromResult("Can you tell me about a time that happened?");
            }
            return Task.FromResult("What happened next in that scene?");
        }

        // Produce structured-looking output for curiosity extraction paths
        if (systemPrompt.Contains("JSON array", StringComparison.OrdinalIgnoreCase))
        {
            var facts = new List<object>();
            if (userPrompt.Contains("grandpa", StringComparison.OrdinalIgnoreCase) ||
                userPrompt.Contains("father", StringComparison.OrdinalIgnoreCase))
            {
                facts.Add(new { factType = "Person", statement = "Family member mentioned in interview", confidence = 0.6 });
            }
            if (System.Text.RegularExpressions.Regex.IsMatch(userPrompt, @"\b(19|20)\d{2}\b"))
            {
                facts.Add(new { factType = "Event", statement = "A dated recollection appears in the transcript", confidence = 0.55 });
            }
            // Never queue the raw prompt/turn log as a Memory claim (History showed assistant:/user: dumps).
            var memory = MemoryClaimFromPrompt(userPrompt);
            if (memory is not null)
                facts.Add(new { factType = "Memory", statement = memory, confidence = 0.7 });
            return Task.FromResult(JsonSerializer.Serialize(facts));
        }

        var sb = new StringBuilder();
        sb.AppendLine("Evidence-grounded draft (deterministic provider).");
        sb.AppendLine();
        sb.AppendLine("Based on the Life Graph context provided:");
        sb.AppendLine(Truncate(userPrompt, 2500));
        sb.AppendLine();
        sb.AppendLine("Connect Ollama or an OpenAI-compatible API for richer narrative prose. Personal memories are never used for model training.");
        return Task.FromResult(sb.ToString());
    }

    public Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        // Bag-of-words embedding with a process-stable token hash.
        // string.GetHashCode() is randomized per process in modern .NET, which made
        // cosine scores (and Ask/search "no match" tests) flake across CI runs.
        var vector = new float[256];
        foreach (var token in text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = StableBucket(token, vector.Length);
            vector[idx] += 1f;
        }
        var norm = MathF.Sqrt(vector.Sum(v => v * v));
        if (norm > 0)
        {
            for (var i = 0; i < vector.Length; i++)
                vector[i] /= norm;
        }
        return Task.FromResult(vector);
    }

    /// <summary>FNV-1a 32-bit bucket — identical across processes and runs.</summary>
    private static int StableBucket(string token, int modulo)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var c in token)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return (int)(hash % (uint)modulo);
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>
    /// Offline Memory claim: narrator prose only, word-bounded — never a role-prefixed transcript dump.
    /// </summary>
    private static string? MemoryClaimFromPrompt(string userPrompt)
    {
        var source = ExtractedFactQuality.ClaimTextFromTranscript(userPrompt)
            ?? userPrompt.Trim();
        source = ExtractedFactQuality.ClipForClaim(source, 200);
        if (!ExtractedFactQuality.IsUseful(source, 0.7))
            return null;
        return source;
    }
}

public sealed class OpenAiCompatibleAiProvider : IAiTextProvider
{
    private readonly HttpClient _http;
    private readonly AiOptions _options;
    private readonly ILogger<OpenAiCompatibleAiProvider> _logger;

    public OpenAiCompatibleAiProvider(HttpClient http, IOptions<AiOptions> options, ILogger<OpenAiCompatibleAiProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
    }

    public string ProviderName => AiProviderCatalog.DisplayName(_options.Provider);

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
        CompleteAsync(systemPrompt, [("user", userPrompt)], ct);

    public async Task<string> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<(string Role, string Content)> messages,
        CancellationToken ct = default)
    {
        var payload = new
        {
            model = _options.ChatModel,
            messages = InterviewChatMessages.ForProvider(systemPrompt, messages),
            temperature = 0.4
        };

        using var response = await _http.PostAsJsonAsync("/v1/chat/completions", payload, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        try
        {
            var payload = new { model = _options.EmbeddingModel, input = text };
            using var response = await _http.PostAsJsonAsync("/v1/embeddings", payload, ct);
            response.EnsureSuccessStatusCode();
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return doc.RootElement.GetProperty("data")[0].GetProperty("embedding").EnumerateArray().Select(e => e.GetSingle()).ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Embedding call failed; falling back to deterministic vectors.");
            return await new DeterministicAiProvider().EmbedAsync(text, ct);
        }
    }
}

public sealed class OllamaAiProvider : IAiTextProvider
{
    private readonly HttpClient _http;
    private readonly AiOptions _options;

    public OllamaAiProvider(HttpClient http, IOptions<AiOptions> options)
    {
        _http = http;
        _options = options.Value;
    }

    public string ProviderName => "Ollama";

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
        CompleteAsync(systemPrompt, [("user", userPrompt)], ct);

    public async Task<string> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<(string Role, string Content)> messages,
        CancellationToken ct = default)
    {
        var payload = new
        {
            model = _options.ChatModel,
            stream = false,
            messages = InterviewChatMessages.ForProvider(systemPrompt, messages)
        };

        using var response = await _http.PostAsJsonAsync("/api/chat", payload, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        try
        {
            var payload = new { model = _options.EmbeddingModel, prompt = text };
            using var response = await _http.PostAsJsonAsync("/api/embeddings", payload, ct);
            if (!response.IsSuccessStatusCode)
                return await new DeterministicAiProvider().EmbedAsync(text, ct);

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("embedding", out var embedding))
                return await new DeterministicAiProvider().EmbedAsync(text, ct);
            return embedding.EnumerateArray().Select(e => e.GetSingle()).ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Missing embedding model (e.g. nomic-embed-text) or network — lexical-compatible hash fallback.
            return await new DeterministicAiProvider().EmbedAsync(text, ct);
        }
    }
}

/// <summary>
/// Whisper-compatible STT. Soft-fails with a clear message when Speech:SttBaseUrl is unset or the endpoint errors.
/// </summary>
public sealed class WhisperCompatibleSttProvider : ISpeechToTextProvider
{
    private readonly HttpClient _http;
    private readonly SpeechOptions _options;

    public WhisperCompatibleSttProvider(HttpClient http, IOptions<SpeechOptions> options)
    {
        _http = http;
        _options = options.Value;
    }

    public string ProviderName => "WhisperCompatible";

    public async Task<string> TranscribeAsync(Stream audioStream, string fileName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.SttBaseUrl))
            return "[transcription unavailable — configure Speech:SttBaseUrl]";

        try
        {
            using var content = new MultipartFormDataContent();
            var streamContent = new StreamContent(audioStream);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Add(streamContent, "file", fileName);
            content.Add(new StringContent("whisper-1"), "model");

            using var response = await _http.PostAsync("/v1/audio/transcriptions", content, ct);
            if (!response.IsSuccessStatusCode)
                return $"[transcription unavailable — STT returned {(int)response.StatusCode}]";

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return doc.RootElement.GetProperty("text").GetString() ?? string.Empty;
        }
        catch (Exception ex)
        {
            return $"[transcription unavailable — {ex.Message}]";
        }
    }
}

public sealed class PlaceholderTtsProvider : ITextToSpeechProvider
{
    public string ProviderName => "Placeholder";

    /// <summary>
    /// Returns empty audio so clients fall back to browser speechSynthesis instead of
    /// treating ASCII "TTS:…" bytes as a WAV (which caused playback failures).
    /// </summary>
    public Task<byte[]> SynthesizeAsync(string text, string? voice = null, CancellationToken ct = default) =>
        Task.FromResult(Array.Empty<byte>());
}

/// <summary>
/// OpenAI-compatible TTS HTTP provider when Speech:TtsBaseUrl is configured.
/// </summary>
public sealed class HttpTtsProvider : ITextToSpeechProvider
{
    private readonly HttpClient _http;
    private readonly SpeechOptions _options;

    public HttpTtsProvider(HttpClient http, IOptions<SpeechOptions> options)
    {
        _http = http;
        _options = options.Value;
    }

    public string ProviderName => "HttpTts";

    public async Task<byte[]> SynthesizeAsync(string text, string? voice = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.TtsBaseUrl))
            return await new PlaceholderTtsProvider().SynthesizeAsync(text, voice, ct);

        var payload = new { model = "tts-1", input = text, voice = voice ?? "nova" };
        using var response = await _http.PostAsJsonAsync("/v1/audio/speech", payload, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}

public class SpeechOptions
{
    public const string SectionName = "Speech";
    public string SttBaseUrl { get; set; } = string.Empty;
    public string TtsBaseUrl { get; set; } = string.Empty;
}
