using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class RecordingApiTests(StoryTimeApiFactory factory) : IClassFixture<StoryTimeApiFactory>
{
    private static readonly byte[] Audio = [0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 1, 2, 3];

    [Fact]
    public async Task An_imported_audio_file_is_kept_and_plays_back_from_its_memory()
    {
        var (client, archiveId, _) = await NewUserAsync();

        var memory = await ImportAsync(client, archiveId, "Grandpa 1987.mp3");

        memory.Title.Should().Be("Grandpa 1987");
        memory.HasAudio.Should().BeTrue();
        memory.MediaTypes.Should().Contain("Audio");
        var detail = await client.GetFromJsonAsync<MemoryDetailDto>($"/api/archives/{archiveId}/memories/{memory.Id}");
        var recording = detail!.Recordings.Should().ContainSingle().Subject;
        recording.FileName.Should().Be("Grandpa 1987.mp3");
        var played = await client.GetAsync($"/api/archives/{archiveId}/memories/{memory.Id}/recordings/{recording.Id}");
        played.Content.Headers.ContentType!.MediaType.Should().Be("audio/mpeg");
        (await played.Content.ReadAsByteArrayAsync()).Should().Equal(Audio);
    }

    [Fact]
    public async Task Only_people_with_access_to_the_archive_can_play_or_add_recordings()
    {
        var (owner, ownerArchive, _) = await NewUserAsync();
        var (stranger, strangerArchive, _) = await NewUserAsync();
        var memory = await ImportAsync(owner, ownerArchive, "private.mp3");
        var recording = (await owner.GetFromJsonAsync<MemoryDetailDto>($"/api/archives/{ownerArchive}/memories/{memory.Id}"))!.Recordings!.Single();
        var path = $"memories/{memory.Id}/recordings/{recording.Id}";

        (await stranger.GetAsync($"/api/archives/{ownerArchive}/{path}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.GetAsync($"/api/archives/{strangerArchive}/{path}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await factory.CreateClient().GetAsync($"/api/archives/{ownerArchive}/{path}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await PostAsync(stranger, ownerArchive, "mine.mp3", "audio/mpeg", Audio)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Refused_files_leave_nothing_behind()
    {
        var (client, archiveId, _) = await NewUserAsync();

        (await PostAsync(client, archiveId, "page.html", "text/html", Audio)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(client, archiveId, "empty.mp3", "audio/mpeg", [])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(client, archiveId, "long.mp3", "audio/mpeg", new byte[25 * 1024 * 1024 + 1])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(client, archiveId, "ok.mp3", "audio/mpeg", Audio, new string('x', 301))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var root = factory.Services.GetRequiredService<IConfiguration>()["MediaStorage:RootPath"]!;
        Directory.Exists(Path.Combine(root, archiveId.ToString("D"), "recordings")).Should().BeFalse();
        (await client.GetStringAsync($"/api/archives/{archiveId}/memories")).Should().NotContain("Recording imported");
    }

    [Fact]
    public async Task The_account_export_holds_recordings_and_names_any_that_are_missing()
    {
        var (client, archiveId, _) = await NewUserAsync();
        await ImportAsync(client, archiveId, "Kept: tape/1.mp3");
        await ImportAsync(client, archiveId, "lost.wav", "audio/wav");
        var root = factory.Services.GetRequiredService<IConfiguration>()["MediaStorage:RootPath"]!;
        File.Delete(Directory.GetFiles(Path.Combine(root, archiveId.ToString("D"), "recordings"), "*.wav").Single());

        using var zip = new ZipArchive(await client.GetStreamAsync("/api/me/export"), ZipArchiveMode.Read);

        var audio = zip.Entries.Should().ContainSingle(e => e.FullName.Contains("/recordings/")).Subject;
        audio.FullName.Should().EndWith(".mp3");
        using var bytes = new MemoryStream();
        using (var stream = audio.Open()) stream.CopyTo(bytes);
        bytes.ToArray().Should().Equal(Audio);
        using var index = JsonDocument.Parse(zip.Entries.Single(e => e.FullName.EndsWith("/recordings.json")).Open());
        var entries = index.RootElement.EnumerateArray().ToDictionary(e => e.GetProperty("OriginalName").GetString()!);
        audio.FullName.Should().EndWith(entries["1.mp3"].GetProperty("File").GetString());
        entries["lost.wav"].GetProperty("NotIncluded").GetString().Should().Contain("no file");
    }

    internal static async Task<MemoryDto> ImportAsync(HttpClient client, Guid archiveId, string name, string type = "audio/mpeg")
    {
        var response = await PostAsync(client, archiveId, name, type, Audio);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MemoryDto>())!;
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, Guid archiveId, string name, string type, byte[] bytes, string? title = null)
    {
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(part, "file", name);
        if (title is not null) form.Add(new StringContent(title), "title");
        return await client.PostAsync($"/api/archives/{archiveId}/memories/recordings", form);
    }

    private async Task<(HttpClient Client, Guid ArchiveId, string Email)> NewUserAsync()
    {
        var client = factory.CreateClient();
        var email = $"recording_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Recorder");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth.DefaultArchiveId!.Value, email);
    }
}
