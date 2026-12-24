using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Media;

namespace StoryTime.Application.Tests;

public class PhotoLibraryContentTests
{
    private static readonly byte[] TinyJpeg = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wAAAAD/wAARCAABAAEDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAb/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIQAxAAAAGdP//EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAQUCf//EABQRAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQMBAT8Bf//EABQRAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQIBAT8Bf//Z");

    [Fact]
    public async Task Media_content_does_not_fetch_attacker_original_url_with_immich_key()
    {
        var capture = new CaptureHandler { Body = TinyJpeg };
        await using var sp = BuildPhotoServices(capture, out var storageRoot);
        try
        {
            var archives = sp.GetRequiredService<ArchiveService>();
            var libraries = sp.GetRequiredService<PhotoLibraryService>();
            var media = sp.GetRequiredService<IMediaAssetRepository>();

            var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
            var connRepo = sp.GetRequiredService<IPhotoLibraryConnectionRepository>();
            var conn = PhotoLibraryConnection.Create(archive.Id, MediaProviderKind.Immich);
            conn.Connect("https://immich.test", "IMMICH-SECRET-KEY", "masked");
            await connRepo.AddAsync(conn);
            await connRepo.SaveChangesAsync();
            var imported = await libraries.ImportAsync(
                archive.Id,
                "asset-123",
                "Picnic",
                "https://attacker.example/steal",
                DateTimeOffset.UtcNow,
                provider: "Immich");

            capture.Requests.Clear();
            var content = await libraries.GetContentAsync(archive.Id, imported.Id);
            content.Should().NotBeNull();
            content!.Value.Bytes.Should().Equal(TinyJpeg);
            capture.Requests.Should().OnlyContain(r =>
                r.Url.Host == "immich.test"
                && r.Url.AbsolutePath.Contains("/api/assets/asset-123/", StringComparison.Ordinal)
                && r.ApiKey == "IMMICH-SECRET-KEY");
            capture.Requests.Should().NotContain(r => r.Url.Host.Contains("attacker", StringComparison.OrdinalIgnoreCase));

            var stored = await media.GetByIdAsync(archive.Id, imported.Id);
            stored!.OriginalUrl.Should().Be("https://attacker.example/steal");
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, true);
        }
    }

    [Fact]
    public async Task Local_sync_copies_jailed_bytes_and_rejects_paths_outside_the_root()
    {
        var capture = new CaptureHandler();
        var jail = Path.Combine(Path.GetTempPath(), "storytime-photos-" + Guid.NewGuid().ToString("N"));
        await using var sp = BuildPhotoServices(capture, out var storageRoot, localRoot: jail);
        var archives = sp.GetRequiredService<ArchiveService>();
        var libraries = sp.GetRequiredService<PhotoLibraryService>();
        Directory.CreateDirectory(jail);
        var photoPath = Path.Combine(jail, "lake.jpg");
        await File.WriteAllBytesAsync(photoPath, TinyJpeg);
        try
        {
            var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
            await libraries.ConnectLocalAsync(archive.Id, new ConnectLocalLibraryRequest(jail));
            var listed = await libraries.ListAsync(archive.Id);
            var local = listed.Single(l => l.Provider == "Local");
            local.LastTestOk.Should().BeTrue();
            (local.BaseUrl ?? "").Should().NotContain(jail);
            LocalPhotoRoot.LooksLikeHostPath(local.BaseUrl).Should().BeFalse();
            local.BaseUrl.Should().Be("local-folder");

            var synced = await libraries.SyncConnectedAsync(archive.Id, new MediaSearchQuery(Take: 10));
            synced.Should().ContainSingle(m => m.Title == "lake");
            var item = synced.Single();
            item.OriginalUrl.Should().StartWith("/api/archives/");
            item.OriginalUrl.Should().Contain("/content");

            var shown = await libraries.GetContentAsync(archive.Id, item.Id);
            shown.Should().NotBeNull();
            shown!.Value.Bytes.Should().Equal(TinyJpeg);

            var escape = await libraries.ImportAsync(
                archive.Id,
                "escape-1",
                "Secret",
                null,
                DateTimeOffset.UtcNow,
                provider: "Local",
                description: "../passwd");
            var leaked = await libraries.GetContentAsync(archive.Id, escape.Id);
            leaked.Should().BeNull();
            capture.Requests.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(jail, true);
            Directory.Delete(storageRoot, true);
        }
    }

    [Fact]
    public async Task Empty_local_root_rejects_etc_and_does_not_return_a_host_path()
    {
        var capture = new CaptureHandler();
        await using var sp = BuildPhotoServices(capture, out var storageRoot);
        try
        {
            var archives = sp.GetRequiredService<ArchiveService>();
            var libraries = sp.GetRequiredService<PhotoLibraryService>();

            var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
            var result = await libraries.ConnectLocalAsync(archive.Id, new ConnectLocalLibraryRequest("/etc"));
            result.LastTestOk.Should().BeFalse();
            (result.BaseUrl ?? "").Should().NotContain("/etc");
            LocalPhotoRoot.LooksLikeHostPath(result.BaseUrl).Should().BeFalse();
            result.StatusNote.Should().NotBeNullOrWhiteSpace();

            var listed = await libraries.ListAsync(archive.Id);
            var local = listed.Single(l => l.Provider == "Local");
            (local.BaseUrl ?? "").Should().NotContain("/etc");
            LocalPhotoRoot.LooksLikeHostPath(local.BaseUrl).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, true);
        }
    }


    [Fact]
    public async Task Demo_local_sync_materializes_pixels_and_content_endpoint_serves_them()
    {
        var capture = new CaptureHandler();
        await using var sp = BuildPhotoServices(capture, out var storageRoot);
        try
        {
            var archives = sp.GetRequiredService<ArchiveService>();
            var libraries = sp.GetRequiredService<PhotoLibraryService>();

            var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
            // No Immich / local folder — ResolveProviders falls back to LocalDemoMediaProvider.
            var synced = await libraries.SyncConnectedAsync(archive.Id, new MediaSearchQuery(Take: 10));
            synced.Should().Contain(m => m.Title != null && m.Title.StartsWith("Family gathering"));
            var gathering = synced.First(m => m.Title!.StartsWith("Family gathering"));
            gathering.OriginalUrl.Should().StartWith("/api/archives/");
            gathering.OriginalUrl.Should().Contain("/content");
            MediaDisplayUrl.IsSafeImgSrc(gathering.OriginalUrl).Should().BeTrue();

            var content = await libraries.GetContentAsync(archive.Id, gathering.Id);
            content.Should().NotBeNull();
            content!.Value.Bytes.Length.Should().BeGreaterThan(DemoPhotoPixels.MinPhotographicByteLength);
            content.Value.Bytes[0].Should().Be(0xFF);
            content.Value.Bytes[1].Should().Be(0xD8);
            content.Value.ContentType.Should().StartWith("image/");
            DemoPhotoPixels.LooksPhotographic(content.Value.Bytes).Should().BeTrue();

            // Existing demo row without storage key still gets pixels on GetContent (QA reopen path).
            var media = sp.GetRequiredService<IMediaAssetRepository>();
            var orphan = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "local-demo-1998-orphan", "Family gathering 1998", "image/jpeg",
                new DateTimeOffset(1998, 6, 15, 12, 0, 0, TimeSpan.Zero));
            orphan.UpdateMetadata(orphan.Title, "Demo photo for interviews", "Hometown", orphan.CapturedAt);
            await media.AddAsync(orphan);
            await media.SaveChangesAsync();
            var repaired = await libraries.GetContentAsync(archive.Id, orphan.Id);
            repaired.Should().NotBeNull();
            repaired!.Value.Bytes.Should().Equal(DemoPhotoPixels.JpegFor(orphan.ExternalId));
            DemoPhotoPixels.LooksPhotographic(repaired.Value.Bytes).Should().BeTrue();

            // Stale !18 solid placard already on disk must be rewritten to photographic pixels.
            var stale = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "local-demo-1998-stale", "Family gathering 1998", "image/jpeg",
                new DateTimeOffset(1998, 6, 15, 12, 0, 0, TimeSpan.Zero));
            await media.AddAsync(stale);
            await media.SaveChangesAsync();
            var staleKey = $"{archive.Id:D}/{stale.Id:D}.jpg";
            var stalePath = Path.Combine(storageRoot, archive.Id.ToString("D"), stale.Id.ToString("D") + ".jpg");
            Directory.CreateDirectory(Path.GetDirectoryName(stalePath)!);
            await File.WriteAllBytesAsync(stalePath, TinyJpeg);
            stale.SetStorageKey(staleKey);
            stale.UpdateUrls($"/api/archives/{archive.Id:D}/media/{stale.Id:D}/content", $"/api/archives/{archive.Id:D}/media/{stale.Id:D}/content");
            await media.SaveChangesAsync();
            DemoPhotoPixels.LooksPhotographic(TinyJpeg).Should().BeFalse();
            var refreshed = await libraries.GetContentAsync(archive.Id, stale.Id);
            refreshed.Should().NotBeNull();
            DemoPhotoPixels.LooksPhotographic(refreshed!.Value.Bytes).Should().BeTrue();
            refreshed.Value.Bytes.Should().Equal(DemoPhotoPixels.JpegFor(stale.ExternalId));

        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, true);
        }
    }

    [Fact]
    public async Task Seeded_graduation_and_clear_lake_demo_ids_materialize_on_content()
    {
        var capture = new CaptureHandler();
        await using var sp = BuildPhotoServices(capture, out var storageRoot);
        try
        {
            var archives = sp.GetRequiredService<ArchiveService>();
            var libraries = sp.GetRequiredService<PhotoLibraryService>();
            var media = sp.GetRequiredService<IMediaAssetRepository>();

            var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
            // Mimic DemoDataSeeder rows that previously pointed at /img/demo/*.svg with no StorageKey.
            var lake = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "demo-clear-lake-1995", "Clear Lake dusk", "image/jpeg",
                new DateTimeOffset(1995, 7, 18, 19, 30, 0, TimeSpan.Zero));
            lake.UpdateUrls("/img/demo/clear-lake.svg", "/img/demo/clear-lake.svg");
            var graduation = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "demo-graduation-2001", "Graduation day", "image/jpeg",
                new DateTimeOffset(2001, 6, 12, 14, 0, 0, TimeSpan.Zero));
            graduation.UpdateUrls("/img/demo/graduation.svg", "/img/demo/graduation.svg");
            await media.AddAsync(lake);
            await media.AddAsync(graduation);
            await media.SaveChangesAsync();

            MediaDisplayUrl.IsSafeImgSrc(lake.ThumbnailUrl).Should().BeFalse("static /img/demo paths are not safe img srcs");

            var lakeContent = await libraries.GetContentAsync(archive.Id, lake.Id);
            var gradContent = await libraries.GetContentAsync(archive.Id, graduation.Id);
            lakeContent.Should().NotBeNull();
            gradContent.Should().NotBeNull();
            DemoPhotoPixels.LooksPhotographic(lakeContent!.Value.Bytes).Should().BeTrue();
            DemoPhotoPixels.LooksPhotographic(gradContent!.Value.Bytes).Should().BeTrue();
            lakeContent.Value.Bytes.Should().Equal(DemoPhotoPixels.JpegFor("demo-clear-lake-1995"));
            gradContent.Value.Bytes.Should().Equal(DemoPhotoPixels.JpegFor("demo-graduation-2001"));

            var lakeStored = await media.GetByIdAsync(archive.Id, lake.Id);
            var gradStored = await media.GetByIdAsync(archive.Id, graduation.Id);
            MediaDisplayUrl.IsSafeImgSrc(lakeStored!.ThumbnailUrl).Should().BeTrue();
            MediaDisplayUrl.IsSafeImgSrc(gradStored!.ThumbnailUrl).Should().BeTrue();
            lakeStored.ThumbnailUrl.Should().Contain("/content");
            gradStored.ThumbnailUrl.Should().Contain("/content");

        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, true);
        }
    }

    [Fact]
    public async Task Device_local_connect_does_not_sync_demo_family_gathering_photos()
    {
        var capture = new CaptureHandler();
        await using var sp = BuildPhotoServices(capture, out var storageRoot);
        try
        {
            var archives = sp.GetRequiredService<ArchiveService>();
            var libraries = sp.GetRequiredService<PhotoLibraryService>();
            var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
            await libraries.ConnectLocalAsync(archive.Id, new ConnectLocalLibraryRequest(null));
            var synced = await libraries.SyncConnectedAsync(archive.Id, new MediaSearchQuery(Take: 10));
            synced.Should().NotContain(m => m.Title != null && m.Title.Contains("Family gathering"));
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, true);
        }
    }

    static ServiceProvider BuildPhotoServices(CaptureHandler capture, out string storageRoot, string? localRoot = null)
    {
        storageRoot = Path.Combine(Path.GetTempPath(), "storytime-media-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        var root = storageRoot;
        var jail = localRoot;
        return CuriosityEngineTests.BuildProvider(services =>
        {
            services.AddSingleton(capture);
            services.AddHttpClient("photo-libraries")
                .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<CaptureHandler>());
            services.AddSingleton<IGooglePhotosPickerClient, DisabledGoogle>();
            services.Configure<ImmichOptions>(_ => { });
            services.Configure<LocalMediaOptions>(o =>
            {
                if (!string.IsNullOrWhiteSpace(jail))
                {
                    o.Enabled = true;
                    o.RootPath = jail;
                }
            });
            services.Configure<MediaStorageOptions>(o => o.RootPath = root);
            services.AddScoped<PhotoLibraryService>();
        });
    }

    sealed class CaptureHandler : HttpMessageHandler
    {
        public List<(Uri Url, string? ApiKey)> Requests { get; } = [];
        public byte[] Body { get; set; } = [1, 2, 3];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.TryGetValues("x-api-key", out var keys);
            Requests.Add((request.RequestUri!, keys?.FirstOrDefault()));
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Body)
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            return Task.FromResult(response);
        }
    }

    sealed class DisabledGoogle : IGooglePhotosPickerClient
    {
        public bool IsConfigured => false;
        public string AuthorizationUrl(string redirectUri, string state) => "";
        public Task<GoogleTokenSet?> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct = default) =>
            Task.FromResult<GoogleTokenSet?>(null);
        public Task<GoogleTokenSet?> RefreshAsync(string refreshToken, CancellationToken ct = default) =>
            Task.FromResult<GoogleTokenSet?>(null);
        public Task<GooglePickerSession?> CreateSessionAsync(string accessToken, CancellationToken ct = default) =>
            Task.FromResult<GooglePickerSession?>(null);
        public Task<GooglePickerSession?> GetSessionAsync(string accessToken, string sessionId, CancellationToken ct = default) =>
            Task.FromResult<GooglePickerSession?>(null);
        public Task<IReadOnlyList<GooglePickedItem>> ListItemsAsync(string accessToken, string sessionId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<GooglePickedItem>>([]);
        public Task<byte[]?> DownloadAsync(string accessToken, string url, CancellationToken ct = default) =>
            Task.FromResult<byte[]?>(null);
    }
}
