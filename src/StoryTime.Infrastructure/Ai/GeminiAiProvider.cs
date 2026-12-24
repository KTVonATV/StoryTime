using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Ai;

public sealed class GeminiAiProvider : IAiTextProvider
{
    private readonly HttpClient _http;
    private readonly AiOptions _options;
    private readonly ILogger<GeminiAiProvider> _logger;

    public GeminiAiProvider(HttpClient http, IOptions<AiOptions> options, ILogger<GeminiAiProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public string ProviderName => "Gemini";

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new InvalidOperationException("Gemini requires an API key.");

        var payload = new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = systemPrompt } }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = userPrompt } }
                }
            },
            generationConfig = new { temperature = 0.4 }
        };

        var url = $"/v1beta/models/{Uri.EscapeDataString(_options.ChatModel)}:generateContent?key={Uri.EscapeDataString(_options.ApiKey)}";
        using var response = await _http.PostAsJsonAsync(url, payload, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString() ?? string.Empty;
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            return await new DeterministicAiProvider().EmbedAsync(text, ct);

        try
        {
            var payload = new
            {
                content = new
                {
                    parts = new[] { new { text } }
                }
            };
            var url = $"/v1beta/models/{Uri.EscapeDataString(_options.EmbeddingModel)}:embedContent?key={Uri.EscapeDataString(_options.ApiKey)}";
            using var response = await _http.PostAsJsonAsync(url, payload, ct);
            response.EnsureSuccessStatusCode();
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return doc.RootElement
                .GetProperty("embedding")
                .GetProperty("values")
                .EnumerateArray()
                .Select(v => v.GetSingle())
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gemini embedding failed; falling back to deterministic vectors.");
            return await new DeterministicAiProvider().EmbedAsync(text, ct);
        }
    }
}
