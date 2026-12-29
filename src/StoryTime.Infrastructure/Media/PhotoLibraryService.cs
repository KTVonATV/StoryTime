using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Common;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Media;

namespace StoryTime.Infrastructure.Media;

public class PhotoLibraryService : IMediaContentReader
{
    public const string AppleLimitNote =
        "Apple does not offer a public iCloud Photos library API. Add photos from this device, a Photos.app export, or a synced folder. Stories by Campfire cannot crawl a full iCloud library.";

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".heic"
    };

    private readonly IPhotoLibraryConnectionRepository _libraries;
    private readonly IMediaAssetRepository _media;
    private readonly IMediaLibraryProvider _fallbackProvider;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IGooglePhotosPickerClient _google;
    private readonly IDistributedCache _cache;
    private readonly ImmichOptions _immich;
    private readonly LocalMediaOptions _local;
    private readonly MediaStorageOptions _storage;
    private readonly ILogger<PhotoLibraryService> _logger;

    public PhotoLibraryService(
        IPhotoLibraryConnectionRepository libraries,
        IMediaAssetRepository media,
        IMediaLibraryProvider fallbackProvider,
        IHttpClientFactory httpFactory,
        IGooglePhotosPickerClient google,
        IDistributedCache cache,
        IOptions<ImmichOptions> immich,
        IOptions<LocalMediaOptions> local,
        IOptions<MediaStorageOptions> storage,
        ILogger<PhotoLibraryService> logger)
    {
        _libraries = libraries;
        _media = media;
        _fallbackProvider = fallbackProvider;
        _httpFactory = httpFactory;
        _google = google;
        _cache = cache;
        _immich = immich.Value;
        _local = local.Value;
        _storage = storage.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PhotoLibraryDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var rows = await _libraries.ListAsync(archiveId, ct);
        PhotoLibraryDto One(MediaProviderKind kind, string? limit = null, bool deploy = true)
        {
            var row = rows.FirstOrDefault(r => r.Provider == kind);
            var connected = row is { Enabled: true };
            return new PhotoLibraryDto(
                kind.ToString(),
                row?.Enabled ?? false,
                connected,
                PublicBaseUrl(kind, row?.BaseUrl),
                PublicDisplayHint(kind, row?.DisplayHint, row?.BaseUrl),
                row?.LastTestedAt,
                row?.LastTestOk,
                row?.StatusNote,
                deploy,
                limit);
        }

        return
        [
            One(MediaProviderKind.Immich, deploy: _immich.Enabled || true),
            One(MediaProviderKind.Local),
            One(MediaProviderKind.GooglePhotos, limit: "Uses the official Google Photos Picker. You choose photos; we store references and allowed thumbnails — we do not silently scrape your library.", deploy: _google.IsConfigured),
            One(MediaProviderKind.ApplePhotos, AppleLimitNote)
        ];
    }

    public async Task<PhotoLibraryDto> ConnectImmichAsync(Guid archiveId, ConnectImmichRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.BaseUrl) || string.IsNullOrWhiteSpace(request.ApiKey))
            throw new ArgumentException("Immich URL and API key are required.");
        var url = request.BaseUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("Immich URL must be http or https.");

        var conn = await GetOrCreateAsync(archiveId, MediaProviderKind.Immich, ct);
        conn.Connect(url, request.ApiKey.Trim(), PhotoLibraryConnection.MaskSecret(request.ApiKey));
        var ok = await TestImmichAsync(conn, ct);
        conn.RecordTest(ok, ok ? "Connected" : "Saved, but the ping failed — check URL and key.");
        await _libraries.SaveChangesAsync(ct);
        return (await ListAsync(archiveId, ct)).First(l => l.Provider == nameof(MediaProviderKind.Immich));
    }

    public async Task<PhotoLibraryDto> ConnectLocalAsync(Guid archiveId, ConnectLocalLibraryRequest request, CancellationToken ct = default)
    {
        var conn = await GetOrCreateAsync(archiveId, MediaProviderKind.Local, ct);
        if (!LocalPhotoRoot.TryNormalizeRoot(request.RootPath, DeployLocalJail(), out var root, out var error))
        {
            conn.Connect(null, null, "Device upload / folder pick");
            conn.RecordTest(false, error ?? "Invalid local folder.");
            await _libraries.SaveChangesAsync(ct);
            return (await ListAsync(archiveId, ct)).First(l => l.Provider == nameof(MediaProviderKind.Local));
        }

        var exists = !string.IsNullOrWhiteSpace(root) && Directory.Exists(root);
        conn.Connect(exists ? root : null, null, exists ? "Connected local folder" : "Device upload / folder pick");
        conn.RecordTest(true, exists
            ? "Local folder connected."
            : "Ready for in-app upload and folder pick from this device.");
        await _libraries.SaveChangesAsync(ct);
        return (await ListAsync(archiveId, ct)).First(l => l.Provider == nameof(MediaProviderKind.Local));
    }

    public async Task<PhotoLibraryDto> ConnectAppleAsync(Guid archiveId, CancellationToken ct = default)
    {
        var conn = await GetOrCreateAsync(archiveId, MediaProviderKind.ApplePhotos, ct);
        conn.Connect(null, null, "This device / Photos export", AppleLimitNote);
        conn.RecordTest(true, AppleLimitNote);
        await _libraries.SaveChangesAsync(ct);
        return (await ListAsync(archiveId, ct)).First(l => l.Provider == nameof(MediaProviderKind.ApplePhotos));
    }

    public async Task<bool> DisconnectAsync(Guid archiveId, string provider, CancellationToken ct = default)
    {
        if (!Enum.TryParse<MediaProviderKind>(provider, true, out var kind))
            return false;
        var conn = await _libraries.GetByProviderAsync(archiveId, kind, ct);
        if (conn is null) return false;
        conn.Disconnect();
        await _libraries.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PhotoLibraryDto?> TestAsync(Guid archiveId, string provider, CancellationToken ct = default)
    {
        if (!Enum.TryParse<MediaProviderKind>(provider, true, out var kind))
            return null;
        var conn = await GetOrCreateAsync(archiveId, kind, ct);
        var (ok, note) = kind switch
        {
            MediaProviderKind.Immich => (await TestImmichAsync(conn, ct), null),
            MediaProviderKind.Local => (true, "Local upload and optional folder path."),
            MediaProviderKind.GooglePhotos => (_google.IsConfigured && conn.Enabled && !string.IsNullOrWhiteSpace(conn.Secret),
                _google.IsConfigured ? (conn.Enabled ? "Google Photos Picker is connected." : "Connect Google Photos to open the picker.") : "Set Authentication:Google ClientId and ClientSecret to enable the picker."),
            MediaProviderKind.ApplePhotos => (true, AppleLimitNote),
            _ => (false, "Unknown provider")
        };
        conn.RecordTest(ok, note ?? (ok ? "OK" : "Failed"));
        await _libraries.SaveChangesAsync(ct);
        return (await ListAsync(archiveId, ct)).FirstOrDefault(l => l.Provider.Equals(kind.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<MediaAssetDto>> SyncConnectedAsync(Guid archiveId, MediaSearchQuery query, CancellationToken ct = default)
    {
        var results = new List<MediaAsset>();
        foreach (var provider in await ResolveProvidersAsync(archiveId, ct))
        {
            IReadOnlyList<ExternalMediaItem> items;
            try
            {
                items = await provider.SearchAsync(query, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Photo sync failed for {Provider}", provider.ProviderName);
                continue;
            }

            var kind = Enum.TryParse<MediaProviderKind>(provider.ProviderName, true, out var parsed)
                ? parsed
                : MediaProviderKind.Local;
            foreach (var item in items)
            {
                var existing = await _media.GetByExternalIdAsync(archiveId, item.ExternalId, ct);
                if (existing is not null)
                {
                    existing.UpdateMetadata(item.Title, item.Description, item.LocationLabel, item.CapturedAt);
                    await MaterializeLocalBytesAsync(archiveId, existing, item, kind, ct);
                    if (kind != MediaProviderKind.Local)
                        existing.UpdateUrls(SafeContentOrProviderUrl(item.ThumbnailUrl, kind), SafeContentOrProviderUrl(item.OriginalUrl, kind));
                    results.Add(existing);
                    continue;
                }

                var asset = MediaAsset.Create(archiveId, kind, item.ExternalId, item.Title, item.MimeType, item.CapturedAt);
                asset.UpdateMetadata(item.Title, item.Description, item.LocationLabel, item.CapturedAt);
                if (kind == MediaProviderKind.Local)
                    await MaterializeLocalBytesAsync(archiveId, asset, item, kind, ct);
                else
                    asset.UpdateUrls(SafeContentOrProviderUrl(item.ThumbnailUrl, kind), SafeContentOrProviderUrl(item.OriginalUrl, kind));
                await _media.AddAsync(asset, ct);
                results.Add(asset);
            }
        }

        await _media.SaveChangesAsync(ct);
        return results.Select(ToDto).ToList();
    }

    public async Task<MediaAssetDto> ImportAsync(
        Guid archiveId,
        string externalId,
        string? title,
        string? url,
        DateTimeOffset? capturedAt,
        string? provider = null,
        string? description = null,
        string? locationLabel = null,
        CancellationToken ct = default)
    {
        var kind = Enum.TryParse<MediaProviderKind>(provider, true, out var parsed)
            ? parsed
            : MediaProviderKind.Local;
        var safeUrl = SafeUri.RequireAllowed(url);
        var existing = await _media.GetByExternalIdAsync(archiveId, externalId, ct);
        if (existing is not null)
        {
            existing.UpdateUrls(safeUrl, safeUrl);
            existing.UpdateMetadata(title ?? existing.Title, description, locationLabel, capturedAt ?? existing.CapturedAt);
            await _media.SaveChangesAsync(ct);
            return ToDto(existing);
        }

        var asset = MediaAsset.Create(archiveId, kind, externalId, title, null, capturedAt);
        asset.UpdateUrls(safeUrl, safeUrl);
        asset.UpdateMetadata(title, description, locationLabel, capturedAt);
        await _media.AddAsync(asset, ct);
        await _media.SaveChangesAsync(ct);
        return ToDto(asset);
    }

    public async Task<IReadOnlyList<MediaAssetDto>> UploadAsync(
        Guid archiveId,
        IReadOnlyList<(string FileName, string ContentType, byte[] Bytes)> files,
        MediaProviderKind provider = MediaProviderKind.Local,
        CancellationToken ct = default)
    {
        if (provider is MediaProviderKind.ApplePhotos)
            await ConnectAppleAsync(archiveId, ct);
        else if (!(await _libraries.ListAsync(archiveId, ct)).Any(l => l.Provider == MediaProviderKind.Local && l.Enabled))
            // Connecting again with no path would disconnect a folder that is already connected.
            await ConnectLocalAsync(archiveId, new ConnectLocalLibraryRequest(null), ct);

        var imported = new List<MediaAssetDto>();
        foreach (var file in files)
        {
            var ext = Path.GetExtension(file.FileName);
            if (!ImageExtensions.Contains(ext) && !file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                continue;
            if (file.Bytes.Length == 0 || file.Bytes.Length > 12 * 1024 * 1024)
                continue;

            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Bytes))[..16];
            var externalId = $"{provider.ToString().ToLowerInvariant()}-upload-{hash}";
            var existing = await _media.GetByExternalIdAsync(archiveId, externalId, ct);
            if (existing is not null)
            {
                // Same photo again. If its stored file was lost, this upload puts it back.
                if (string.IsNullOrWhiteSpace(existing.StorageKey) || !File.Exists(StoragePath(existing.StorageKey)))
                    PersistBytes(existing, archiveId, file.Bytes, ext, file.ContentType);
                imported.Add(ToDto(existing));
                continue;
            }

            var asset = MediaAsset.Create(
                archiveId,
                provider,
                externalId,
                Path.GetFileNameWithoutExtension(file.FileName),
                string.IsNullOrWhiteSpace(file.ContentType) ? MimeFromExt(ext) : file.ContentType,
                ExifDateTaken.Read(file.Bytes));
            var key = $"{archiveId:D}/{asset.Id:D}{NormalizeExt(ext)}";
            var path = StoragePath(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, file.Bytes, ct);
            asset.SetStorageKey(key);
            var relative = $"/api/archives/{archiveId:D}/media/{asset.Id:D}/content";
            asset.UpdateUrls(relative, relative);
            await _media.AddAsync(asset, ct);
            imported.Add(ToDto(asset));
        }

        await _media.SaveChangesAsync(ct);
        return imported;
    }

    public async Task<(byte[] Bytes, string ContentType, string FileName)?> GetContentAsync(
        Guid archiveId,
        Guid mediaId,
        CancellationToken ct = default)
    {
        var asset = await _media.GetByIdAsync(archiveId, mediaId, ct);
        if (asset is null) return null;

        if (!string.IsNullOrWhiteSpace(asset.StorageKey))
        {
            var path = StoragePath(asset.StorageKey);
            if (File.Exists(path))
            {
                var bytes = await File.ReadAllBytesAsync(path, ct);
                // !18 left solid-color placards on disk; refresh demo ids to photographic pixels.
                if (DemoPhotoPixels.IsDemoExternalId(asset.ExternalId)
                    && !DemoPhotoPixels.LooksPhotographic(bytes))
                {
                    var refreshed = DemoPhotoPixels.JpegFor(asset.ExternalId);
                    PersistBytes(asset, archiveId, refreshed, ".jpg", DemoPhotoPixels.MimeType);
                    await _media.SaveChangesAsync(ct);
                    return (refreshed, DemoPhotoPixels.MimeType, asset.Title ?? asset.ExternalId);
                }
                return (bytes, asset.MimeType ?? "image/jpeg", asset.Title ?? asset.ExternalId);
            }
        }

        if (asset.Provider == MediaProviderKind.Local)
        {
            var localBytes = await TryReadJailedLocalAsync(archiveId, asset, ct);
            if (localBytes is not null)
                return localBytes;
            if (DemoPhotoPixels.IsDemoExternalId(asset.ExternalId))
            {
                var demo = DemoPhotoPixels.JpegFor(asset.ExternalId);
                PersistBytes(asset, archiveId, demo, ".jpg", DemoPhotoPixels.MimeType);
                await _media.SaveChangesAsync(ct);
                return (demo, DemoPhotoPixels.MimeType, asset.Title ?? asset.ExternalId);
            }
            return null;
        }

        if (asset.Provider == MediaProviderKind.Immich)
        {
            return await FetchImmichBytesAsync(archiveId, asset, ct);
        }

        // Never fetch OriginalUrl as the current viewer. Stored bytes or known
        // provider endpoints only — do not send Immich keys to attacker URLs.
        return null;
    }


    async Task<MediaContentBytes?> IMediaContentReader.GetContentAsync(Guid archiveId, Guid mediaId, CancellationToken ct)
    {
        var content = await GetContentAsync(archiveId, mediaId, ct);
        return content is null ? null : new MediaContentBytes(content.Value.Bytes, content.Value.ContentType, content.Value.FileName);
    }

    public async Task<GooglePickerStartResponse> StartGooglePickerAsync(
        Guid archiveId,
        string userId,
        string redirectUri,
        string returnUrl,
        CancellationToken ct = default)
    {
        if (!_google.IsConfigured)
            return new GooglePickerStartResponse(null, null, null, "Google Photos Picker needs Authentication:Google ClientId and ClientSecret.");

        var conn = await _libraries.GetByProviderAsync(archiveId, MediaProviderKind.GooglePhotos, ct);
        if (conn is { Enabled: true } && !string.IsNullOrWhiteSpace(conn.Secret))
        {
            var refreshed = await _google.RefreshAsync(conn.Secret, ct);
            var access = refreshed?.AccessToken;
            if (!string.IsNullOrWhiteSpace(access))
            {
                var session = await _google.CreateSessionAsync(access, ct);
                if (session is not null)
                {
                    conn.SetExternalSession(session.Id);
                    await _libraries.SaveChangesAsync(ct);
                    await _cache.SetStringAsync(
                        PickerCacheKey(archiveId, session.Id),
                        access,
                        new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1) },
                        ct);
                    return new GooglePickerStartResponse(null, session.PickerUri, session.Id, "Open the Google Photos picker, then return here to import.");
                }
            }
        }

        var state = Guid.NewGuid().ToString("N");
        var payload = $"{archiveId:D}|{userId}|{returnUrl}";
        await _cache.SetStringAsync(
            "gphotos-oauth:" + state,
            payload,
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(20) },
            ct);
        return new GooglePickerStartResponse(_google.AuthorizationUrl(redirectUri, state), null, null, "Sign in with Google to open the Photos picker.");
    }

    public async Task<(string ReturnUrl, string? Error)> CompleteGoogleOAuthAsync(
        string code,
        string state,
        string redirectUri,
        CancellationToken ct = default)
    {
        var payload = await _cache.GetStringAsync("gphotos-oauth:" + state, ct);
        if (string.IsNullOrWhiteSpace(payload))
            return ("/settings#photos", "Google Photos sign-in expired. Try again.");
        var parts = payload.Split('|', 3);
        if (parts.Length < 2 || !Guid.TryParse(parts[0], out var archiveId))
            return ("/settings#photos", "Invalid Google Photos sign-in state.");
        var returnUrl = parts.Length > 2 && parts[2].StartsWith('/') ? parts[2] : "/settings#photos";

        var tokens = await _google.ExchangeCodeAsync(code, redirectUri, ct);
        if (tokens is null)
            return (returnUrl, "Google Photos authorization failed.");

        var conn = await GetOrCreateAsync(archiveId, MediaProviderKind.GooglePhotos, ct);
        var refresh = tokens.RefreshToken ?? conn.Secret;
        conn.Connect(null, refresh, "Google Photos Picker", "Connected via official Google Photos Picker.");
        conn.RecordTest(true, "Connected. Pick photos to add them to the unused pool.");
        var session = await _google.CreateSessionAsync(tokens.AccessToken, ct);
        if (session is not null)
        {
            conn.SetExternalSession(session.Id);
            await _cache.SetStringAsync(
                PickerCacheKey(archiveId, session.Id),
                tokens.AccessToken,
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1) },
                ct);
        }
        await _libraries.SaveChangesAsync(ct);
        var suffix = session is null
            ? "googlePhotos=1"
            : $"googlePhotos=1&pickerUri={Uri.EscapeDataString(session.PickerUri)}&sessionId={Uri.EscapeDataString(session.Id)}";
        return (GooglePhotosCallback.AppendQueryBeforeFragment(returnUrl, suffix), null);
    }

    public async Task<GooglePickerImportResponse> ImportGooglePickedAsync(Guid archiveId, string? sessionId, CancellationToken ct = default)
    {
        var conn = await _libraries.GetByProviderAsync(archiveId, MediaProviderKind.GooglePhotos, ct);
        if (conn is not { Enabled: true })
            return new GooglePickerImportResponse([], false, "Connect Google Photos first.");

        var sid = string.IsNullOrWhiteSpace(sessionId) ? conn.ExternalSessionId : sessionId;
        if (string.IsNullOrWhiteSpace(sid))
            return new GooglePickerImportResponse([], false, "No picker session. Start the Google Photos picker first.");

        var access = await _cache.GetStringAsync(PickerCacheKey(archiveId, sid), ct);
        if (string.IsNullOrWhiteSpace(access) && !string.IsNullOrWhiteSpace(conn.Secret))
        {
            var refreshed = await _google.RefreshAsync(conn.Secret, ct);
            access = refreshed?.AccessToken;
        }
        if (string.IsNullOrWhiteSpace(access))
            return new GooglePickerImportResponse([], false, "Google Photos session expired. Connect again.");

        var session = await _google.GetSessionAsync(access, sid, ct);
        if (session is null)
            return new GooglePickerImportResponse([], false, "Could not read the Google Photos picker session.");
        if (!session.MediaItemsSet)
            return new GooglePickerImportResponse([], false, "Still waiting — finish picking in the Google Photos window.");

        var items = await _google.ListItemsAsync(access, sid, ct);
        var imported = new List<MediaAssetDto>();
        foreach (var item in items)
        {
            var existing = await _media.GetByExternalIdAsync(archiveId, item.Id, ct);
            if (existing is not null)
            {
                imported.Add(ToDto(existing));
                continue;
            }

            var asset = MediaAsset.Create(archiveId, MediaProviderKind.GooglePhotos, item.Id, item.Filename, item.MimeType, item.CreateTime);
            byte[]? thumb = null;
            if (!string.IsNullOrWhiteSpace(item.BaseUrl))
            {
                var thumbUrl = item.BaseUrl.Contains('=', StringComparison.Ordinal)
                    ? item.BaseUrl
                    : item.BaseUrl + "=w512-h512";
                thumb = await _google.DownloadAsync(access, thumbUrl, ct);
            }
            if (thumb is { Length: > 0 })
            {
                var key = $"{archiveId:D}/{asset.Id:D}.jpg";
                var path = StoragePath(key);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, thumb, ct);
                asset.SetStorageKey(key);
                var relative = $"/api/archives/{archiveId:D}/media/{asset.Id:D}/content";
                asset.UpdateUrls(relative, relative);
            }
            else
            {
                asset.UpdateUrls(null, null);
            }
            asset.UpdateMetadata(item.Filename, "Attached via Google Photos Picker", null, item.CreateTime);
            await _media.AddAsync(asset, ct);
            imported.Add(ToDto(asset));
        }

        await _media.SaveChangesAsync(ct);
        return new GooglePickerImportResponse(imported, true, $"Added {imported.Count} photo(s) from Google Photos.");
    }

    public async Task<IReadOnlyList<IMediaLibraryProvider>> ResolveProvidersAsync(Guid archiveId, CancellationToken ct)
    {
        var list = new List<IMediaLibraryProvider>();
        var connections = await _libraries.ListAsync(archiveId, ct);

        var immich = connections.FirstOrDefault(c => c.Provider == MediaProviderKind.Immich && c.Enabled);
        if (immich is not null && !string.IsNullOrWhiteSpace(immich.BaseUrl) && !string.IsNullOrWhiteSpace(immich.Secret))
            list.Add(CreateImmich(immich.BaseUrl, immich.Secret));
        else if (_immich.Enabled && !string.IsNullOrWhiteSpace(_immich.BaseUrl) && !string.IsNullOrWhiteSpace(_immich.ApiKey))
            list.Add(CreateImmich(_immich.BaseUrl, _immich.ApiKey));

        var local = connections.FirstOrDefault(c => c.Provider == MediaProviderKind.Local && c.Enabled);
        var requested = !string.IsNullOrWhiteSpace(local?.BaseUrl) ? local.BaseUrl : (_local.Enabled ? _local.RootPath : null);
        if (LocalPhotoRoot.TryNormalizeRoot(requested, DeployLocalJail(), out var root, out _)
            && !string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
            list.Add(new LocalFilesystemMediaProvider(Options.Create(new LocalMediaOptions { Enabled = true, RootPath = root })));

        // Only use demo photos when no real library is connected. Device-upload Local
        // (enabled, no folder) must not pull "Family gathering" placeholders into the pool.
        if (list.Count == 0)
        {
            var deviceLocalOrApple = connections.Any(c =>
                c.Enabled && c.Provider is MediaProviderKind.Local or MediaProviderKind.ApplePhotos);
            if (!deviceLocalOrApple)
                list.Add(_fallbackProvider);
        }
        return list;
    }

    private IMediaLibraryProvider CreateImmich(string baseUrl, string apiKey)
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(60)
        };
        return new ImmichMediaProvider(
            client,
            Options.Create(new ImmichOptions { Enabled = true, BaseUrl = baseUrl, ApiKey = apiKey }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ImmichMediaProvider>.Instance);
    }

    private async Task<bool> TestImmichAsync(PhotoLibraryConnection conn, CancellationToken ct)
    {
        var baseUrl = conn.Enabled ? conn.BaseUrl : (_immich.Enabled ? _immich.BaseUrl : null);
        var key = conn.Enabled ? conn.Secret : (_immich.Enabled ? _immich.ApiKey : null);
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(key))
            return _immich.Enabled && await CreateImmich(_immich.BaseUrl, _immich.ApiKey).TestConnectionAsync(ct);
        return await CreateImmich(baseUrl, key).TestConnectionAsync(ct);
    }

    private async Task<PhotoLibraryConnection> GetOrCreateAsync(Guid archiveId, MediaProviderKind kind, CancellationToken ct)
    {
        var existing = await _libraries.GetByProviderAsync(archiveId, kind, ct);
        if (existing is not null) return existing;
        var created = PhotoLibraryConnection.Create(archiveId, kind);
        await _libraries.AddAsync(created, ct);
        await _libraries.SaveChangesAsync(ct);
        return created;
    }

    private async Task MaterializeLocalBytesAsync(
        Guid archiveId,
        MediaAsset asset,
        ExternalMediaItem item,
        MediaProviderKind kind,
        CancellationToken ct)
    {
        if (kind != MediaProviderKind.Local)
            return;
        if (!string.IsNullOrWhiteSpace(asset.StorageKey))
        {
            var existingPath = StoragePath(asset.StorageKey);
            if (File.Exists(existingPath))
            {
                BindContentUrls(asset, archiveId);
                return;
            }
        }

        var jail = await LocalJailRootAsync(archiveId, ct);
        if (LocalPhotoRoot.TryResolveFile(jail, item.Description, out var full))
        {
            var bytes = await File.ReadAllBytesAsync(full, ct);
            if (bytes.Length == 0 || bytes.Length > 12 * 1024 * 1024)
                return;
            PersistBytes(asset, archiveId, bytes, Path.GetExtension(full), item.MimeType);
            return;
        }

        // LocalDemoMediaProvider items have no filesystem path — still need real pixels
        // so interview <img> can load via the authenticated content→data-URL path.
        if (DemoPhotoPixels.IsDemoExternalId(asset.ExternalId))
            PersistBytes(asset, archiveId, DemoPhotoPixels.JpegFor(asset.ExternalId), ".jpg", DemoPhotoPixels.MimeType);
    }

    private async Task<(byte[] Bytes, string ContentType, string FileName)?> TryReadJailedLocalAsync(
        Guid archiveId,
        MediaAsset asset,
        CancellationToken ct)
    {
        var jail = await LocalJailRootAsync(archiveId, ct);
        if (!LocalPhotoRoot.TryResolveFile(jail, asset.Description, out var full))
            return null;
        var bytes = await File.ReadAllBytesAsync(full, ct);
        if (bytes.Length == 0)
            return null;
        PersistBytes(asset, archiveId, bytes, Path.GetExtension(full), asset.MimeType);
        await _media.SaveChangesAsync(ct);
        return (bytes, asset.MimeType ?? MimeFromExt(Path.GetExtension(full)), asset.Title ?? asset.ExternalId);
    }

    private async Task<string?> LocalJailRootAsync(Guid archiveId, CancellationToken ct)
    {
        var conn = await _libraries.GetByProviderAsync(archiveId, MediaProviderKind.Local, ct);
        var requested = conn is { Enabled: true } && !string.IsNullOrWhiteSpace(conn.BaseUrl)
            ? conn.BaseUrl
            : (_local.Enabled ? _local.RootPath : null);
        if (LocalPhotoRoot.TryNormalizeRoot(requested, DeployLocalJail(), out var root, out _)
            && !string.IsNullOrWhiteSpace(root))
            return root;
        return null;
    }

    private string? DeployLocalJail()
    {
        if (!string.IsNullOrWhiteSpace(_local.RootPath))
            return _local.RootPath;
        if (!string.IsNullOrWhiteSpace(_storage.RootPath))
            return _storage.RootPath;
        return null;
    }

    private static string? PublicBaseUrl(MediaProviderKind kind, string? baseUrl)
    {
        if (kind == MediaProviderKind.Local)
            return string.IsNullOrWhiteSpace(baseUrl) ? null : "local-folder";
        if (LocalPhotoRoot.LooksLikeHostPath(baseUrl))
            return null;
        return baseUrl;
    }

    private static string? PublicDisplayHint(MediaProviderKind kind, string? hint, string? baseUrl)
    {
        if (LocalPhotoRoot.LooksLikeHostPath(hint) || (kind == MediaProviderKind.Local && LocalPhotoRoot.LooksLikeHostPath(baseUrl)))
            return kind == MediaProviderKind.Local ? "Connected local folder" : null;
        return hint;
    }

    private async Task<(byte[] Bytes, string ContentType, string FileName)?> FetchImmichBytesAsync(
        Guid archiveId,
        MediaAsset asset,
        CancellationToken ct)
    {
        var conn = await _libraries.GetByProviderAsync(archiveId, MediaProviderKind.Immich, ct);
        var baseUrl = conn is { Enabled: true } ? conn.BaseUrl : (_immich.Enabled ? _immich.BaseUrl : null);
        var apiKey = conn is { Enabled: true } ? conn.Secret : (_immich.Enabled ? _immich.ApiKey : null);
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey) || !MediaFetchGuard.IsSafeExternalId(asset.ExternalId))
            return null;

        foreach (var suffix in new[] { "original", "thumbnail" })
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/assets/{Uri.EscapeDataString(asset.ExternalId)}/{suffix}";
            if (!MediaFetchGuard.IsUnderConfiguredBase(baseUrl, url))
                continue;
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("x-api-key", apiKey);
            using var response = await _httpFactory.CreateClient("photo-libraries").SendAsync(req, ct);
            if (!response.IsSuccessStatusCode) continue;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0) continue;
            return (bytes, response.Content.Headers.ContentType?.MediaType ?? "image/jpeg", asset.Title ?? asset.ExternalId);
        }

        return null;
    }

    private void PersistBytes(MediaAsset asset, Guid archiveId, byte[] bytes, string ext, string? mime)
    {
        var key = $"{archiveId:D}/{asset.Id:D}{NormalizeExt(ext)}";
        var path = StoragePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        asset.SetStorageKey(key);
        BindContentUrls(asset, archiveId);
    }

    private static void BindContentUrls(MediaAsset asset, Guid archiveId)
    {
        var relative = $"/api/archives/{archiveId:D}/media/{asset.Id:D}/content";
        asset.UpdateUrls(relative, relative);
    }

    private static string? SafeContentOrProviderUrl(string? url, MediaProviderKind kind)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.StartsWith("/api/archives/", StringComparison.OrdinalIgnoreCase))
            return url;
        if (kind == MediaProviderKind.Immich)
            return url;
        if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return null;
        return url;
    }

    /// <summary>Deletes every stored file of an archive. Files in the person's own photo library are not touched.</summary>
    public void DeleteStoredFiles(Guid archiveId)
    {
        var folder = StoragePath(archiveId.ToString("D"));
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private string StoragePath(string key)
    {
        var root = string.IsNullOrWhiteSpace(_storage.RootPath) ? "data/media" : _storage.RootPath;
        var safe = key.Replace('\\', '/').TrimStart('/');
        if (safe.Contains("..", StringComparison.Ordinal) || LocalPhotoRoot.HasDotDotSegment(safe))
            throw new InvalidOperationException("Invalid media storage key.");
        return Path.Combine(root, safe.Replace('/', Path.DirectorySeparatorChar));
    }

    private static string PickerCacheKey(Guid archiveId, string sessionId) => $"gphotos-picker:{archiveId:D}:{sessionId}";
    private static string MimeFromExt(string ext) => ext.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".heic" => "image/heic",
        _ => "image/jpeg"
    };
    private static string NormalizeExt(string ext) =>
        ImageExtensions.Contains(ext) ? ext.ToLowerInvariant() : ".jpg";

    public static MediaAssetDto ToDto(MediaAsset m) =>
        new(m.Id, m.Provider.ToString(), m.ExternalId, m.Title, m.ThumbnailUrl, m.OriginalUrl, m.CapturedAt, m.UsedInInterview, m.LocationLabel, m.Description, m.TaggedPersonIds.ToList());
}
