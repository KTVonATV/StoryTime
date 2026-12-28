using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Ai;

/// <summary>
/// Vision over the admin-selected AI provider — no separate Admin settings (#54).
/// Deterministic / failed multimodal calls return Unavailable (honest fallback).
/// </summary>
public sealed class ConfigurableAiVisionProvider : IAiVisionProvider
{
    private readonly AiSettingsService _settings;
    private readonly AiAccessService _access;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<ConfigurableAiVisionProvider> _logger;
    private string _providerName = "Deterministic";

    public ConfigurableAiVisionProvider(
        AiSettingsService settings,
        AiAccessService access,
        IHttpClientFactory httpFactory,
        ILogger<ConfigurableAiVisionProvider> logger)
    {
        _settings = settings;
        _access = access;
        _httpFactory = httpFactory;
        _logger = logger;
    }

    public string ProviderName => _providerName;

    public async Task<AiVisionResult> DescribeAsync(AiVisionRequest request, CancellationToken ct = default)
    {
        if (request.ImageBytes.Length == 0)
            return new AiVisionResult(false, null, "No image bytes to analyze.");

        if (!await _access.IsAllowedAsync(ct))
            return new AiVisionResult(false, null, AiAccessService.RequiredMessage);

        var options = await _settings.GetEffectiveAsync(ct);
        _providerName = AiProviderCatalog.DisplayName(options.Provider);

        if (AiProviderCatalog.IsDeterministic(options.Provider))
        {
            return new AiVisionResult(
                false,
                null,
                "Vision needs a live AI provider (Ollama with a vision model, or Grok/ChatGPT). Deterministic mode will not invent detections.");
        }

        try
        {
            if (options.Provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
                return await DescribeOllamaAsync(options, request, ct);

            if (options.Provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
                return await DescribeGeminiAsync(options, request, ct);

            if (AiProviderCatalog.UsesOpenAiApi(options.Provider))
                return await DescribeOpenAiCompatibleAsync(options, request, ct);

            return new AiVisionResult(
                false,
                null,
                $"Provider {_providerName} does not expose vision for photo inference.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vision describe failed for provider {Provider}", _providerName);
            return new AiVisionResult(
                false,
                null,
                $"Vision is unavailable for {_providerName} right now ({ex.Message}). Falling back to library metadata and your captions.");
        }
    }

    private async Task<AiVisionResult> DescribeOllamaAsync(AiOptions options, AiVisionRequest request, CancellationToken ct)
    {
        var client = CreateClient(options.BaseUrl);
        var b64 = Convert.ToBase64String(request.ImageBytes);
        var payload = new
        {
            model = options.ChatModel,
            stream = false,
            messages = new object[]
            {
                new { role = "system", content = request.SystemPrompt },
                new { role = "user", content = request.UserPrompt, images = new[] { b64 } }
            }
        };

        using var response = await client.PostAsJsonAsync("/api/chat", payload, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            return new AiVisionResult(
                false,
                null,
                $"Ollama vision failed ({(int)response.StatusCode}). Use a vision-capable model (e.g. llava) or switch providers. {Truncate(body, 180)}");
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var content = doc.RootElement.GetProperty("message").GetProperty("content").GetString();
        if (string.IsNullOrWhiteSpace(content))
            return new AiVisionResult(false, null, "Ollama returned an empty vision response.");
        return new AiVisionResult(true, content.Trim());
    }

    private async Task<AiVisionResult> DescribeOpenAiCompatibleAsync(AiOptions options, AiVisionRequest request, CancellationToken ct)
    {
        var client = CreateClient(options.BaseUrl);
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);

        var dataUrl = $"data:{NormalizeMime(request.MimeType)};base64,{Convert.ToBase64String(request.ImageBytes)}";
        var payload = new
        {
            model = options.ChatModel,
            temperature = 0.2,
            messages = new object[]
            {
                new { role = "system", content = request.SystemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = request.UserPrompt },
                        new { type = "image_url", image_url = new { url = dataUrl } }
                    }
                }
            }
        };

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", payload, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            return new AiVisionResult(
                false,
                null,
                $"{_providerName} vision failed ({(int)response.StatusCode}). {Truncate(body, 180)}");
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        if (string.IsNullOrWhiteSpace(content))
            return new AiVisionResult(false, null, $"{_providerName} returned an empty vision response.");
        return new AiVisionResult(true, content.Trim());
    }

    private async Task<AiVisionResult> DescribeGeminiAsync(AiOptions options, AiVisionRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.ApiKey))
            return new AiVisionResult(false, null, "Gemini API key is not configured.");

        var client = CreateClient(options.BaseUrl);
        var url = $"/v1beta/models/{Uri.EscapeDataString(options.ChatModel)}:generateContent?key={Uri.EscapeDataString(options.ApiKey)}";
        var payload = new
        {
            contents = new object[]
            {
                new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new { text = request.SystemPrompt + "\n\n" + request.UserPrompt },
                        new
                        {
                            inline_data = new
                            {
                                mime_type = NormalizeMime(request.MimeType),
                                data = Convert.ToBase64String(request.ImageBytes)
                            }
                        }
                    }
                }
            }
        };

        using var response = await client.PostAsJsonAsync(url, payload, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            return new AiVisionResult(false, null, $"Gemini vision failed ({(int)response.StatusCode}). {Truncate(body, 180)}");
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var content = doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString();
        if (string.IsNullOrWhiteSpace(content))
            return new AiVisionResult(false, null, "Gemini returned an empty vision response.");
        return new AiVisionResult(true, content.Trim());
    }

    private HttpClient CreateClient(string baseUrl)
    {
        var client = _httpFactory.CreateClient("storytime-ai");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromMinutes(5);
        return client;
    }

    private static string NormalizeMime(string? mime) =>
        string.IsNullOrWhiteSpace(mime) ? "image/jpeg" : mime.Trim();

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max].TrimEnd() + "…";
}
