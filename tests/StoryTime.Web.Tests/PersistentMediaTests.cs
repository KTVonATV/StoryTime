using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #159: uploaded photos must survive a redeploy (named media volume + one-time copy
/// from the old container), and the browser must never be handed the relative
/// /api/archives/.../content URL, which 404s on the public host.
/// </summary>
public class PersistentMediaTests : BunitContext
{
    static readonly Guid ArchiveId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000159");
    static readonly Guid StoredId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    static readonly Guid MissingId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    sealed class MediaHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add($"{path} auth={request.Headers.Authorization?.Scheme}");
            if (path == $"/api/archives/{ArchiveId}/media")
            {
                var content = (Guid id) => $"/api/archives/{ArchiveId:D}/media/{id:D}/content";
                var list = new[]
                {
                    new MediaAssetDto(StoredId, "Local", "stored", "stored-photo", content(StoredId), content(StoredId), null, false),
                    new MediaAssetDto(MissingId, "Local", "missing", "missing-photo", content(MissingId), content(MissingId), null, true),
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(list) });
            }
            if (path == $"/api/archives/{ArchiveId}/media/{StoredId}/content")
            {
                var bytes = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
                bytes.Headers.ContentType = new("image/jpeg");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = bytes });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    readonly MediaHandler _handler = new();

    public PersistentMediaTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(_handler) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
        Services.AddScoped<SiteBrandState>();
    }

    [Fact]
    public async Task Media_page_shows_data_url_thumbs_and_no_image_for_a_missing_file()
    {
        await SignInAsync();

        var cut = Render<MediaPage>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("missing-photo"));
        cut.WaitForAssertion(() => cut.FindAll("img.thumb--list").Should().HaveCount(1));

        var imgs = cut.FindAll("img");
        imgs.Select(i => i.GetAttribute("src") ?? "").Should().OnlyContain(src => src.StartsWith("data:image/"),
            "the browser cannot load the relative /api content path (#159)");
        cut.Markup.Should().NotContain("/media/" + MissingId.ToString("D") + "/content");

        var rows = cut.FindAll("li.media-row, .media-row");
        rows.Single(r => r.TextContent.Contains("stored-photo")).QuerySelector("img")!.GetAttribute("src")
            .Should().StartWith("data:image/jpeg;base64,");
        rows.Single(r => r.TextContent.Contains("missing-photo")).QuerySelector("img").Should().BeNull();

        // Content is fetched server-side with the user's bearer token (archive access is
        // enforced by the API's ViewerAccessFilter on /api/archives/{archiveId}).
        _handler.Requests.Should().Contain($"/api/archives/{ArchiveId}/media/{StoredId}/content auth=Bearer");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Media_page_detail_view_uses_the_data_url_or_shows_no_image(bool stored)
    {
        await SignInAsync();
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(nav.GetUriWithQueryParameter("id", (stored ? StoredId : MissingId).ToString("D")));

        var cut = Render<MediaPage>();
        cut.WaitForAssertion(() => cut.FindAll("img.thumb--list").Should().HaveCount(1));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain(stored ? "stored-photo" : "missing-photo"));
        var detail = cut.FindAll("img.thumb--detail");
        if (stored)
            detail.Single().GetAttribute("src").Should().StartWith("data:image/jpeg;base64,");
        else
            detail.Should().BeEmpty("a missing file shows no image instead of a broken relative /api one");
    }

    Task SignInAsync() =>
        Services.GetRequiredService<AuthState>()
            .SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", ArchiveId, Roles: ["User"]));

    [Theory]
    [InlineData("MediaPage.razor")]
    [InlineData("Interview.razor")]
    [InlineData("Memories.razor")]
    public void Pages_never_fall_back_to_the_relative_content_path(string page)
    {
        var source = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", page));
        source.Should().Contain("GetMediaContentDataUrlAsync");
        source.Should().Contain("MediaDisplayUrl.ForBrowserImgSrc(data)");
        source.Should().NotContain("MediaDisplayUrl.ContentPath(");
        source.Should().NotContain("MediaDisplayUrl.ForImgSrc(");
    }

    static string RepoRoot() => new DirectoryInfo(WebContentRoot.Find()).Parent!.Parent!.FullName;
    static string Repo(params string[] parts) => File.ReadAllText(Path.Combine([RepoRoot(), .. parts]));

    [Fact]
    public void Api_image_runs_as_root_and_creates_the_media_mount_point()
    {
        var dockerfile = Repo("docker", "Dockerfile");
        var api = dockerfile[dockerfile.IndexOf("AS api", StringComparison.Ordinal)..dockerfile.IndexOf("AS web", StringComparison.Ordinal)];
        api.Should().Contain("RUN mkdir -p /data/media");
        dockerfile.Should().NotMatchRegex(@"(?m)^USER\s", "a non-root USER would need chown on /data/media");
    }
}
