using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Media;

public class ImmichOptions
{
    public const string SectionName = "Immich";
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public bool Enabled { get; set; }
}

/// <summary>
/// Immich media library provider — external photos, no duplicated library.
/// Falls back to an empty catalog when Immich is not configured.
/// </summary>
public sealed class ImmichMediaProvider : IMediaLibraryProvider
{
    private readonly HttpClient _http;
    private readonly ImmichOptions _options;
    private readonly ILogger<ImmichMediaProvider> _logger;

    public ImmichMediaProvider(HttpClient http, IOptions<ImmichOptions> options, ILogger<ImmichMediaProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private void ApplyKey(HttpRequestMessage request)
    {
        if (!string.IsNullOrWhiteSpace(_options.ApiKey) && !request.Headers.Contains("x-api-key"))
            request.Headers.Add("x-api-key", _options.ApiKey);
    }

    public string ProviderName => "Immich";

    public async Task<bool> TestConnectionAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(_options.BaseUrl))
            return false;

        try
        {
            using var ping = new HttpRequestMessage(HttpMethod.Get, "/api/server/ping");
            ApplyKey(ping);
            using var response = await _http.SendAsync(ping, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Immich connection test failed.");
            return false;
        }
    }

    public async Task<IReadOnlyList<ExternalMediaItem>> SearchAsync(MediaSearchQuery query, CancellationToken ct = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(_options.BaseUrl))
            return [];

        try
        {
            // Immich search/metadata endpoint (public API surface)
            var payload = new
            {
                size = Math.Clamp(query.Take, 1, 100),
                query = query.PersonName ?? query.Location ?? string.Empty
            };

            using var search = new HttpRequestMessage(HttpMethod.Post, "/api/search/metadata")
            {
                Content = JsonContent.Create(payload)
            };
            ApplyKey(search);
            using var response = await _http.SendAsync(search, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Immich search returned {Status}", response.StatusCode);
                return [];
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var results = new List<ExternalMediaItem>();

            if (doc.RootElement.TryGetProperty("assets", out var assets) &&
                assets.TryGetProperty("items", out var items))
            {
                foreach (var item in items.EnumerateArray().Take(query.Take))
                {
                    var id = item.GetProperty("id").GetString() ?? Guid.NewGuid().ToString();
                    DateTimeOffset? captured = null;
                    if (item.TryGetProperty("fileCreatedAt", out var created) &&
                        DateTimeOffset.TryParse(created.GetString(), out var parsed))
                        captured = parsed;

                    if (query.Year is int year && captured?.Year != year)
                        continue;

                    var thumb = $"{_options.BaseUrl.TrimEnd('/')}/api/assets/{id}/thumbnail";
                    var original = $"{_options.BaseUrl.TrimEnd('/')}/api/assets/{id}/original";
                    results.Add(new ExternalMediaItem(
                        id,
                        item.TryGetProperty("originalFileName", out var name) ? name.GetString() : id,
                        null,
                        item.TryGetProperty("type", out var type) ? type.GetString() : "image",
                        thumb,
                        original,
                        captured,
                        null));
                }
            }

            return results;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Immich search failed.");
            return [];
        }
    }

    public async Task<ExternalMediaItem?> GetAsync(string externalId, CancellationToken ct = default)
    {
        if (!_options.Enabled) return null;
        if (string.IsNullOrWhiteSpace(externalId)
            || externalId.Contains('/') || externalId.Contains('?') || externalId.Contains('#'))
            return null;
        var escapedId = Uri.EscapeDataString(externalId);
        try
        {
            using var get = new HttpRequestMessage(HttpMethod.Get, $"/api/assets/{escapedId}");
            ApplyKey(get);
            using var response = await _http.SendAsync(get, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            DateTimeOffset? captured = null;
            if (root.TryGetProperty("fileCreatedAt", out var created) &&
                DateTimeOffset.TryParse(created.GetString(), out var parsed))
                captured = parsed;

            return new ExternalMediaItem(
                externalId,
                root.TryGetProperty("originalFileName", out var name) ? name.GetString() : externalId,
                null,
                root.TryGetProperty("type", out var type) ? type.GetString() : "image",
                $"{_options.BaseUrl.TrimEnd('/')}/api/assets/{escapedId}/thumbnail",
                $"{_options.BaseUrl.TrimEnd('/')}/api/assets/{escapedId}/original",
                captured,
                null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Immich get asset failed for {Id}", externalId);
            return null;
        }
    }
}

/// <summary>
/// Local filesystem media provider — indexes image files under a configured root folder.
/// </summary>
public sealed class LocalFilesystemMediaProvider : IMediaLibraryProvider
{
    private readonly LocalMediaOptions _options;
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".heic"];

    public LocalFilesystemMediaProvider(IOptions<LocalMediaOptions> options) => _options = options.Value;

    public string ProviderName => "Local";

    public Task<bool> TestConnectionAsync(CancellationToken ct = default) =>
        Task.FromResult(!string.IsNullOrWhiteSpace(_options.RootPath) && Directory.Exists(_options.RootPath));

    public Task<IReadOnlyList<ExternalMediaItem>> SearchAsync(MediaSearchQuery query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.RootPath) || !Directory.Exists(_options.RootPath))
            return Task.FromResult<IReadOnlyList<ExternalMediaItem>>([]);

        var results = new List<ExternalMediaItem>();
        foreach (var path in Directory.EnumerateFiles(_options.RootPath, "*.*", SearchOption.AllDirectories)
                     .Where(p => Extensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                     .Take(Math.Clamp(query.Take * 4, 20, 200)))
        {
            var info = new FileInfo(path);
            var captured = info.CreationTimeUtc;
            if (query.Year is int year && captured.Year != year)
                continue;

            var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..16];
            var relative = Path.GetRelativePath(_options.RootPath, path);
            results.Add(new ExternalMediaItem(
                id,
                Path.GetFileNameWithoutExtension(path),
                relative,
                "image/" + info.Extension.TrimStart('.').ToLowerInvariant(),
                ThumbnailUrl: null,
                OriginalUrl: null,
                new DateTimeOffset(captured),
                info.Directory?.Name));
            if (results.Count >= query.Take) break;
        }

        return Task.FromResult<IReadOnlyList<ExternalMediaItem>>(results);
    }

    public Task<ExternalMediaItem?> GetAsync(string externalId, CancellationToken ct = default)
    {
        return SearchAsync(new MediaSearchQuery(Take: 200), ct)
            .ContinueWith(t => t.Result.FirstOrDefault(i => i.ExternalId == externalId), ct);
    }
}

public class LocalMediaOptions
{
    public const string SectionName = "LocalMedia";
    public string RootPath { get; set; } = string.Empty;
    public bool Enabled { get; set; }
}

/// <summary>
/// Local/demo media provider for development without Immich or a filesystem library.
/// </summary>
public sealed class LocalDemoMediaProvider : IMediaLibraryProvider
{
    public string ProviderName => "Local";

    public Task<bool> TestConnectionAsync(CancellationToken ct = default) => Task.FromResult(true);

    public Task<IReadOnlyList<ExternalMediaItem>> SearchAsync(MediaSearchQuery query, CancellationToken ct = default)
    {
        var year = query.Year ?? 1998;
        IReadOnlyList<ExternalMediaItem> items =
        [
            new($"local-demo-{year}-1", $"Family gathering {year}", "Demo photo for interviews", "image/jpeg",
                null, null, new DateTimeOffset(year, 6, 15, 12, 0, 0, TimeSpan.Zero), "Hometown"),
            new($"local-demo-{year}-2", $"Travel {year}", "Demo travel photo", "image/jpeg",
                null, null, new DateTimeOffset(year, 8, 2, 16, 0, 0, TimeSpan.Zero), "Coast")
        ];
        return Task.FromResult(items);
    }

    public Task<ExternalMediaItem?> GetAsync(string externalId, CancellationToken ct = default)
    {
        return Task.FromResult<ExternalMediaItem?>(new ExternalMediaItem(
            externalId, externalId, null, "image/jpeg", null, null, DateTimeOffset.UtcNow.AddYears(-20), null));
    }
}

public class MediaStorageOptions
{
    public const string SectionName = "MediaStorage";
    public string RootPath { get; set; } = "data/media";

    /// <summary>The file for a storage key. Refuses a key that would leave the storage folder.</summary>
    public string PathFor(string key)
    {
        var root = string.IsNullOrWhiteSpace(RootPath) ? "data/media" : RootPath;
        var safe = key.Replace('\\', '/').TrimStart('/');
        if (safe.Contains("..", StringComparison.Ordinal) || LocalPhotoRoot.HasDotDotSegment(safe))
            throw new InvalidOperationException("Invalid media storage key.");
        return Path.Combine(root, safe.Replace('/', Path.DirectorySeparatorChar));
    }
}
