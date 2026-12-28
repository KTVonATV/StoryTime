using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StoryTime.Application.DTOs;
using StoryTime.Infrastructure.Media;

namespace StoryTime.Api.Tests;

public class PhotoMediaApiTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public PhotoMediaApiTests(StoryTimeApiFactory factory) => _factory = factory;

    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    [Fact]
    public async Task Device_upload_stores_bytes_and_content_endpoint_returns_them()
    {
        var (client, archiveId) = await AuthedAsync();
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(TinyPng);
        part.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(part, "files", "device.png");

        var upload = await client.PostAsync($"/api/archives/{archiveId}/media/upload?provider=ApplePhotos", form);
        upload.EnsureSuccessStatusCode();
        var items = (await upload.Content.ReadFromJsonAsync<List<MediaAssetDto>>())!;
        items.Should().ContainSingle();
        items[0].Provider.Should().Be("ApplePhotos");
        items[0].OriginalUrl.Should().Contain("/content");

        var content = await client.GetAsync($"/api/archives/{archiveId}/media/{items[0].Id}/content");
        content.EnsureSuccessStatusCode();
        var bytes = await content.Content.ReadAsByteArrayAsync();
        bytes.Should().Equal(TinyPng);
    }

    [Fact]
    public async Task Uploading_a_photo_again_restores_a_lost_file_on_the_same_record()
    {
        var (client, archiveId) = await AuthedAsync();
        async Task<MediaAssetDto> Upload()
        {
            using var form = new MultipartFormDataContent();
            var part = new ByteArrayContent(TinyPng);
            part.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(part, "files", "lost.png");
            var response = await client.PostAsync($"/api/archives/{archiveId}/media/upload", form);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<List<MediaAssetDto>>())!.Single();
        }

        var first = await Upload();
        var root = _factory.Services.GetRequiredService<IOptions<MediaStorageOptions>>().Value.RootPath;
        Directory.Delete(Path.Combine(root, archiveId.ToString("D")), recursive: true);
        var url = $"/api/archives/{archiveId}/media/{first.Id}/content";
        (await client.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await Upload()).Id.Should().Be(first.Id);
        (await client.GetByteArrayAsync(url)).Should().Equal(TinyPng);
    }

    [Fact]
    public async Task Media_content_does_not_follow_arbitrary_original_url()
    {
        var (client, archiveId) = await AuthedAsync();
        var import = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("ssrf-1", "Trap", "http://127.0.0.1:9/steal", Provider: "Immich"));
        import.EnsureSuccessStatusCode();
        var asset = (await import.Content.ReadFromJsonAsync<MediaAssetDto>())!;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var content = await client.GetAsync($"/api/archives/{archiveId}/media/{asset.Id}/content", cts.Token);
        content.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Empty_local_root_rejects_etc_and_omits_host_paths_on_base_url()
    {
        var (client, archiveId) = await AuthedAsync();
        var escape = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/libraries/local",
            new ConnectLocalLibraryRequest("/etc"));
        escape.EnsureSuccessStatusCode();
        var libs = await client.GetFromJsonAsync<List<PhotoLibraryDto>>(
            $"/api/archives/{archiveId}/media/libraries");
        var local = libs!.Single(l => l.Provider == "Local");
        local.LastTestOk.Should().BeFalse();
        (local.BaseUrl ?? "").Should().NotContain("/etc");
        (local.BaseUrl ?? "").Should().NotContain(Path.DirectorySeparatorChar.ToString());
        (local.DisplayHint ?? "").Should().NotContain("/etc");
        local.StatusNote.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Prompting_media_round_trips_on_the_conversation()
    {
        var (client, archiveId) = await AuthedAsync();
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(TinyPng);
        part.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(part, "files", "prompt.png");
        var upload = await client.PostAsync($"/api/archives/{archiveId}/media/upload", form);
        var media = (await upload.Content.ReadFromJsonAsync<List<MediaAssetDto>>())![0];

        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Photo: prompt", media.Id));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;
        conversation.PromptingMediaAssetId.Should().Be(media.Id);

        var started = await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/start", null);
        started.EnsureSuccessStatusCode();
        var loaded = await client.GetFromJsonAsync<ConversationDto>(
            $"/api/archives/{archiveId}/conversations/{conversation.Id}");
        loaded!.PromptingMediaAssetId.Should().Be(media.Id);
    }

    async Task<(HttpClient Client, Guid ArchiveId)> AuthedAsync()
    {
        var client = _factory.CreateClient();
        var email = $"photo_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Photo User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth.DefaultArchiveId!.Value);
    }
}
