using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Media;

public sealed class GoogleAuthOptions
{
    public const string SectionName = "Authentication:Google";
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
}

public sealed record GooglePickerSession(string Id, string PickerUri, bool MediaItemsSet);
public sealed record GooglePickedItem(
    string Id,
    string? Filename,
    string? MimeType,
    string? BaseUrl,
    DateTimeOffset? CreateTime);
public sealed record GoogleTokenSet(string AccessToken, string? RefreshToken, int ExpiresInSeconds);

public interface IGooglePhotosPickerClient
{
    bool IsConfigured { get; }
    string AuthorizationUrl(string redirectUri, string state);
    Task<GoogleTokenSet?> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct = default);
    Task<GoogleTokenSet?> RefreshAsync(string refreshToken, CancellationToken ct = default);
    Task<GooglePickerSession?> CreateSessionAsync(string accessToken, CancellationToken ct = default);
    Task<GooglePickerSession?> GetSessionAsync(string accessToken, string sessionId, CancellationToken ct = default);
    Task<IReadOnlyList<GooglePickedItem>> ListItemsAsync(string accessToken, string sessionId, CancellationToken ct = default);
    Task<byte[]?> DownloadAsync(string accessToken, string url, CancellationToken ct = default);
}

public sealed class GooglePhotosPickerClient : IGooglePhotosPickerClient
{
    public const string PickerScope = "https://www.googleapis.com/auth/photospicker.mediaitems.readonly";
    private readonly IHttpClientFactory _httpFactory;
    private readonly GoogleAuthOptions _options;
    private readonly ILogger<GooglePhotosPickerClient> _logger;

    public GooglePhotosPickerClient(
        IHttpClientFactory httpFactory,
        IOptions<GoogleAuthOptions> options,
        ILogger<GooglePhotosPickerClient> logger)
    {
        _httpFactory = httpFactory;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.ClientId) && !string.IsNullOrWhiteSpace(_options.ClientSecret);

    public string AuthorizationUrl(string redirectUri, string state)
    {
        var qs = new Dictionary<string, string>
        {
            ["client_id"] = _options.ClientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = PickerScope,
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["state"] = state
        };
        return "https://accounts.google.com/o/oauth2/v2/auth?" +
               string.Join("&", qs.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
    }

    public Task<GoogleTokenSet?> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct = default) =>
        RequestTokenAsync(new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code"
        }, ct);

    public Task<GoogleTokenSet?> RefreshAsync(string refreshToken, CancellationToken ct = default) =>
        RequestTokenAsync(new Dictionary<string, string>
        {
            ["refresh_token"] = refreshToken,
            ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret,
            ["grant_type"] = "refresh_token"
        }, ct);

    public async Task<GooglePickerSession?> CreateSessionAsync(string accessToken, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://photospicker.googleapis.com/v1/sessions");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        return await ReadSessionAsync(req, ct);
    }

    public async Task<GooglePickerSession?> GetSessionAsync(string accessToken, string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Contains('/') || sessionId.Contains('?'))
            return null;
        using var req = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://photospicker.googleapis.com/v1/sessions/{Uri.EscapeDataString(sessionId)}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await ReadSessionAsync(req, ct);
    }

    public async Task<IReadOnlyList<GooglePickedItem>> ListItemsAsync(string accessToken, string sessionId, CancellationToken ct = default)
    {
        var results = new List<GooglePickedItem>();
        string? pageToken = null;
        do
        {
            var url = $"https://photospicker.googleapis.com/v1/mediaItems?sessionId={Uri.EscapeDataString(sessionId)}&pageSize=50";
            if (!string.IsNullOrWhiteSpace(pageToken))
                url += "&pageToken=" + Uri.EscapeDataString(pageToken);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await _httpFactory.CreateClient("photo-libraries").SendAsync(req, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Google Photos picker list failed: {Status}", response.StatusCode);
                break;
            }
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("mediaItems", out var items))
            {
                foreach (var item in items.EnumerateArray())
                    results.Add(ParseItem(item));
            }
            pageToken = doc.RootElement.TryGetProperty("nextPageToken", out var token)
                ? token.GetString()
                : null;
        } while (!string.IsNullOrWhiteSpace(pageToken) && results.Count < 200);

        return results;
    }

    public async Task<byte[]?> DownloadAsync(string accessToken, string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || !GooglePhotosCallback.IsAllowedDownloadHost(parsed.Host))
            return null;
        using var req = new HttpRequestMessage(HttpMethod.Get, parsed.AbsoluteUri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _httpFactory.CreateClient("photo-libraries").SendAsync(req, ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task<GoogleTokenSet?> RequestTokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
        {
            Content = new FormUrlEncodedContent(form)
        };
        using var response = await _httpFactory.CreateClient("photo-libraries").SendAsync(req, ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Google token exchange failed: {Status}", response.StatusCode);
            return null;
        }
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var access = doc.RootElement.TryGetProperty("access_token", out var at) ? at.GetString() : null;
        if (string.IsNullOrWhiteSpace(access)) return null;
        var refresh = doc.RootElement.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
        var expires = doc.RootElement.TryGetProperty("expires_in", out var ex) && ex.TryGetInt32(out var seconds)
            ? seconds
            : 3600;
        return new GoogleTokenSet(access, refresh, expires);
    }

    private async Task<GooglePickerSession?> ReadSessionAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var response = await _httpFactory.CreateClient("photo-libraries").SendAsync(req, ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Google Photos picker session call failed: {Status}", response.StatusCode);
            return null;
        }
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var id = doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        var uri = doc.RootElement.TryGetProperty("pickerUri", out var uriEl) ? uriEl.GetString() : null;
        var set = doc.RootElement.TryGetProperty("mediaItemsSet", out var setEl) && setEl.ValueKind == JsonValueKind.True;
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(uri)) return null;
        return new GooglePickerSession(id, uri, set);
    }

    private static GooglePickedItem ParseItem(JsonElement item)
    {
        string? filename = null, mime = null, baseUrl = null;
        if (item.TryGetProperty("mediaFile", out var file))
        {
            filename = file.TryGetProperty("filename", out var fn) ? fn.GetString() : null;
            mime = file.TryGetProperty("mimeType", out var mt) ? mt.GetString() : null;
            baseUrl = file.TryGetProperty("baseUrl", out var bu) ? bu.GetString() : null;
        }
        DateTimeOffset? created = null;
        if (item.TryGetProperty("createTime", out var ct) && DateTimeOffset.TryParse(ct.GetString(), out var parsed))
            created = parsed;
        var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
        return new GooglePickedItem(id, filename, mime, baseUrl, created);
    }
}
