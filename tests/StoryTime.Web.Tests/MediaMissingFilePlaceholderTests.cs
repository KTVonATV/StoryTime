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
/// For #160 (QA note 13007 on #159): on /media a row whose stored file is missing rendered text-only, so its
/// text started further left than rows with a thumbnail. A same-size grey "No image" tile now takes the
/// thumbnail's place.
/// </summary>
public class MediaMissingFilePlaceholderTests : BunitContext
{
    static readonly Guid ArchiveId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000160");
    static readonly Guid StoredId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000011");
    static readonly Guid MissingId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000012");

    sealed class MediaHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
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

    public MediaMissingFilePlaceholderTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new MediaHandler()) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
        Services.AddScoped<SiteBrandState>();
    }

    [Fact]
    public async Task Missing_file_row_gets_a_same_size_no_image_tile_and_a_stored_row_keeps_its_thumbnail()
    {
        await Services.GetRequiredService<AuthState>()
            .SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", ArchiveId, Roles: ["User"]));

        var cut = Render<MediaPage>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("missing-photo"));
        cut.WaitForAssertion(() => cut.FindAll("img.thumb--list").Should().HaveCount(1));

        var rows = cut.FindAll(".media-row");
        var stored = rows.Single(r => r.TextContent.Contains("stored-photo"));
        stored.QuerySelectorAll("img.thumb--list").Should().HaveCount(1);
        stored.QuerySelectorAll(".media-thumb-placeholder").Should().BeEmpty();

        var missing = rows.Single(r => r.TextContent.Contains("missing-photo"));
        missing.QuerySelectorAll("img").Should().BeEmpty("a missing file must not load a broken image");
        var tile = missing.QuerySelectorAll(".media-thumb-placeholder").Single();
        tile.ClassList.Should().Contain("thumb--list", "the tile uses the list thumbnail size");
        tile.GetAttribute("aria-hidden").Should().Be("true");
        tile.TextContent.Trim().Should().Be("No image");
    }

    [Fact]
    public void Placeholder_tile_css_matches_the_list_thumbnail_box()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var at = css.IndexOf(".media-row .media-thumb-placeholder {", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        var rule = css[at..];
        rule = rule[..(rule.IndexOf('}', StringComparison.Ordinal) + 1)];
        rule.Should().Contain("display: flex;").And.Contain("background: #e3e7ea;");

        var listAt = css.IndexOf(".thumb--list {", StringComparison.Ordinal);
        var list = css[listAt..];
        list = list[..(list.IndexOf('}', StringComparison.Ordinal) + 1)];
        list.Should().Contain("width: 4.5rem;").And.Contain("height: 4.5rem;").And.Contain("flex-shrink: 0;");
    }
}
