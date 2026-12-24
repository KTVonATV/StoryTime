using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using StoryTime.Application.DTOs;

namespace StoryTime.Infrastructure.Auth;

/// <summary>
/// One-time short-lived codes that exchange for an <see cref="AuthResponse"/> after OAuth callback
/// (avoids putting JWTs in browser redirect query strings).
/// </summary>
public class ExternalLoginCodeStore
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(2);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IDistributedCache _cache;

    public ExternalLoginCodeStore(IDistributedCache cache) => _cache = cache;

    public async Task<string> StoreAsync(AuthResponse response, CancellationToken ct = default)
    {
        var code = Guid.NewGuid().ToString("N");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response, JsonOptions);
        await _cache.SetAsync(
            CacheKey(code),
            bytes,
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Ttl },
            ct);
        return code;
    }

    public async Task<AuthResponse?> RedeemAsync(string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        var key = CacheKey(code.Trim());
        var bytes = await _cache.GetAsync(key, ct);
        if (bytes is null || bytes.Length == 0)
            return null;

        await _cache.RemoveAsync(key, ct);
        return JsonSerializer.Deserialize<AuthResponse>(bytes, JsonOptions);
    }

    private static string CacheKey(string code) => $"extlogin:{code}";
}
