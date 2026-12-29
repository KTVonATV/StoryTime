using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #168 (follow-up to #160, !112 note 13109): while /media thumbnails are still loading, rows whose
/// thumbnail had not arrived yet showed the grey "No image" tile, so existing photos flashed as missing.
/// A row now shows a neutral loading tile until its own thumbnail fetch settles, and "No image" only once
/// the thumbnail is known to be missing or unresolvable.
/// </summary>
public class MediaThumbLoadingStateTests : BunitContext
{
    static readonly Guid ArchiveId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000168");
    static readonly Guid StoredId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    static readonly Guid MissingId = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    static readonly Guid NonImageId = Guid.Parse("cccccccc-0000-0000-0000-000000000003");
    static readonly Guid ThrowsId = Guid.Parse("cccccccc-0000-0000-0000-000000000004");

    /// <summary>Serves the media list at once; each content fetch waits on its own gate.</summary>
    sealed class GatedMediaHandler : HttpMessageHandler
    {
        public readonly Dictionary<Guid, TaskCompletionSource> Gates = new()
        {
            [StoredId] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            [MissingId] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            [NonImageId] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            [ThrowsId] = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };

        public readonly List<Guid> Requested = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == $"/api/archives/{ArchiveId}/media")
            {
                var content = (Guid id) => $"/api/archives/{ArchiveId:D}/media/{id:D}/content";
                var list = new[]
                {
                    new MediaAssetDto(StoredId, "Local", "stored", "stored-photo", content(StoredId), content(StoredId), null, false),
                    new MediaAssetDto(MissingId, "Local", "missing", "missing-photo", content(MissingId), content(MissingId), null, true),
                    new MediaAssetDto(NonImageId, "Local", "nonimage", "nonimage-photo", content(NonImageId), content(NonImageId), null, true),
                    new MediaAssetDto(ThrowsId, "Local", "throws", "throws-photo", content(ThrowsId), content(ThrowsId), null, true),
                };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(list) };
            }

            foreach (var (id, gate) in Gates)
            {
                if (path != $"/api/archives/{ArchiveId}/media/{id}/content") continue;
                lock (Requested) Requested.Add(id);
                await gate.Task.WaitAsync(cancellationToken);
                if (id == StoredId)
                {
                    var bytes = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
                    bytes.Headers.ContentType = new("image/jpeg");
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = bytes };
                }
                if (id == NonImageId)
                {
                    var text = new StringContent("not an image");
                    text.Headers.ContentType = new("text/plain");
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = text };
                }
                if (id == ThrowsId)
                    throw new HttpRequestException("connection dropped");
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    readonly GatedMediaHandler handler = new();

    public MediaThumbLoadingStateTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
        Services.AddScoped<SiteBrandState>();
    }

    /// <summary>bUnit's WaitForAssertion only re-checks on renders, so poll the handler directly.</summary>
    async Task WaitUntilRequestedAsync(Guid id)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            lock (handler.Requested) { if (handler.Requested.Contains(id)) return; }
            await Task.Delay(20);
        }
        throw new TimeoutException($"content fetch for {id} was not requested");
    }

    async Task<IRenderedComponent<MediaPage>> RenderSignedInAsync()
    {
        await Services.GetRequiredService<AuthState>()
            .SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", ArchiveId, Roles: ["User"]));
        return Render<MediaPage>();
    }

    static AngleSharp.Dom.IElement Row(IRenderedComponent<MediaPage> cut, string title) =>
        cut.FindAll(".media-row").Single(r => r.TextContent.Contains(title));

    static void ShouldBeLoading(AngleSharp.Dom.IElement row)
    {
        row.QuerySelectorAll("img").Should().BeEmpty();
        row.TextContent.Should().NotContain("No image", "a thumbnail that is still loading is not known to be missing");
        var tiles = row.QuerySelectorAll(".media-thumb-placeholder");
        tiles.Should().HaveCount(1);
        tiles[0].ClassList.Should().Contain("media-thumb-loading");
        tiles[0].ClassList.Should().Contain("thumb--list", "the loading tile uses the list thumbnail size");
        tiles[0].GetAttribute("aria-hidden").Should().Be("true");
    }

    static void ShouldBeNoImage(AngleSharp.Dom.IElement row)
    {
        row.QuerySelectorAll("img").Should().BeEmpty();
        row.QuerySelectorAll(".media-thumb-loading").Should().BeEmpty();
        var tile = row.QuerySelectorAll(".media-thumb-placeholder").Single();
        tile.TextContent.Trim().Should().Be("No image");
    }

    [Fact]
    public async Task While_thumbnails_are_pending_rows_show_a_loading_tile_not_no_image()
    {
        var cut = await RenderSignedInAsync();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("throws-photo"));
        cut.WaitForAssertion(() => { lock (handler.Requested) handler.Requested.Should().Contain(StoredId); });

        foreach (var title in new[] { "stored-photo", "missing-photo", "nonimage-photo", "throws-photo" })
            ShouldBeLoading(Row(cut, title));
        cut.Markup.Should().NotContain("No image");

        // Let everything finish so the component is not left waiting.
        foreach (var gate in handler.Gates.Values) gate.TrySetResult();
        cut.WaitForAssertion(() => cut.FindAll("img.thumb--list").Should().HaveCount(1));
    }

    [Fact]
    public async Task A_row_keeps_loading_until_its_own_fetch_settles_while_earlier_rows_already_show_results()
    {
        var cut = await RenderSignedInAsync();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("throws-photo"));

        // First row resolves with an image. Blazor does not re-render between loop iterations on its own,
        // so force a render to observe the in-between state.
        handler.Gates[StoredId].SetResult();
        await WaitUntilRequestedAsync(MissingId);
        cut.Render();
        Row(cut, "stored-photo").QuerySelectorAll("img.thumb--list").Should().HaveCount(1);
        Row(cut, "stored-photo").QuerySelectorAll(".media-thumb-placeholder").Should().BeEmpty();

        // Second row's file is missing (404): now known missing, so "No image".
        handler.Gates[MissingId].SetResult();
        await WaitUntilRequestedAsync(NonImageId);
        cut.Render();
        ShouldBeNoImage(Row(cut, "missing-photo"));
        Row(cut, "stored-photo").QuerySelectorAll("img.thumb--list").Should().HaveCount(1);

        // Later rows are still pending: whatever renders in between, they never say "No image".
        await WaitUntilRequestedAsync(NonImageId);
        cut.Render();
        foreach (var title in new[] { "nonimage-photo", "throws-photo" })
        {
            var row = Row(cut, title);
            row.TextContent.Should().NotContain("No image");
            if (row.QuerySelectorAll("img").Length == 0)
                row.QuerySelectorAll(".media-thumb-placeholder").Should().OnlyContain(t => t.ClassList.Contains("media-thumb-loading"));
        }

        handler.Gates[NonImageId].SetResult();
        handler.Gates[ThrowsId].SetResult();
        cut.WaitForAssertion(() => cut.FindAll(".media-thumb-loading").Should().BeEmpty());
    }

    [Fact]
    public async Task Once_loading_completes_resolved_rows_show_the_image_and_failed_rows_show_no_image()
    {
        var cut = await RenderSignedInAsync();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("throws-photo"));
        foreach (var gate in handler.Gates.Values) gate.TrySetResult();

        cut.WaitForAssertion(() => cut.FindAll(".media-thumb-loading").Should().BeEmpty());

        var stored = Row(cut, "stored-photo");
        var img = stored.QuerySelectorAll("img.thumb--list").Single();
        img.GetAttribute("src").Should().StartWith("data:image/");
        stored.QuerySelectorAll(".media-thumb-placeholder").Should().BeEmpty();

        ShouldBeNoImage(Row(cut, "missing-photo"));   // 404: stored file missing
        ShouldBeNoImage(Row(cut, "nonimage-photo"));  // 200 but not an image: cannot be resolved
        ShouldBeNoImage(Row(cut, "throws-photo"));    // fetch threw: cannot be resolved
    }

    [Fact]
    public async Task An_older_overlapping_load_stops_when_a_newer_one_starts()
    {
        // The page loads at startup and again when the archive is ready. If the older load kept going, it
        // could ask for the second photo before the newer one had shown the first.
        var cut = await RenderSignedInAsync();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("throws-photo"));
        foreach (var gate in handler.Gates.Values) gate.TrySetResult();
        cut.WaitForAssertion(() => cut.FindAll(".media-thumb-loading").Should().BeEmpty());
        await Task.Delay(100); // Time for an older load to show itself.

        lock (handler.Requested)
            handler.Requested.Count(id => id == MissingId).Should().Be(1);
    }

    [Fact]
    public void Loading_tile_css_is_neutral_same_box_and_respects_reduced_motion()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var at = css.IndexOf(".media-row .media-thumb-placeholder.media-thumb-loading {", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        var rule = css[at..];
        rule = rule[..(rule.IndexOf('}', StringComparison.Ordinal) + 1)];
        rule.Should().Contain("animation: skeleton-shimmer");

        var reduce = css.IndexOf("@media (prefers-reduced-motion: reduce) {\n    .media-row .media-thumb-placeholder.media-thumb-loading", StringComparison.Ordinal);
        reduce.Should().BeGreaterThan(-1);
        css[reduce..].Should().Contain("animation: none;");

        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "MediaPage.razor"));
        razor.Should().Contain("media-thumb-placeholder media-thumb-loading\" aria-hidden=\"true\"></div>",
            "the loading tile carries no visible text");
    }
}
