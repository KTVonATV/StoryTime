using FluentAssertions;
using StoryTime.Domain.Common;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class MediaDisplayUrlTests
{
    [Fact]
    public void Content_path_is_the_only_safe_img_src_besides_data_urls()
    {
        var archiveId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var mediaId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var content = MediaDisplayUrl.ContentPath(archiveId, mediaId);
        content.Should().Be($"/api/archives/{archiveId:D}/media/{mediaId:D}/content");
        MediaDisplayUrl.IsSafeImgSrc(content).Should().BeTrue();
        MediaDisplayUrl.IsSafeImgSrc("data:image/jpeg;base64,abc").Should().BeTrue();
        MediaDisplayUrl.IsSafeImgSrc("https://attacker.example/steal").Should().BeFalse();
        MediaDisplayUrl.IsSafeImgSrc("http://immich.test/api/assets/1/original").Should().BeFalse();
        MediaDisplayUrl.ForImgSrc("https://attacker.example/steal", content).Should().Be(content);
        MediaDisplayUrl.ForImgSrc("https://attacker.example/steal").Should().BeNull();
    }

    [Fact]
    public void Browser_img_src_is_only_a_data_image_url()
    {
        // #159: the browser cannot load the relative /api content path (no bearer token,
        // and the public host does not route /api), so it is never a browser img src.
        var content = MediaDisplayUrl.ContentPath(Guid.NewGuid(), Guid.NewGuid());
        MediaDisplayUrl.ForBrowserImgSrc("data:image/jpeg;base64,abc").Should().Be("data:image/jpeg;base64,abc");
        MediaDisplayUrl.ForBrowserImgSrc(" data:image/png;base64,abc ").Should().Be("data:image/png;base64,abc");
        MediaDisplayUrl.ForBrowserImgSrc(content).Should().BeNull();
        MediaDisplayUrl.ForBrowserImgSrc("https://attacker.example/steal").Should().BeNull();
        MediaDisplayUrl.ForBrowserImgSrc("data:text/html;base64,PHNjcmlwdD4=").Should().BeNull();
        MediaDisplayUrl.ForBrowserImgSrc("").Should().BeNull();
        MediaDisplayUrl.ForBrowserImgSrc(null).Should().BeNull();
    }

    [Fact]
    public void Browser_href_allows_http_and_api_paths_only()
    {
        SafeUri.ForBrowserHref("https://example.test/doc.pdf").Should().Be("https://example.test/doc.pdf");
        SafeUri.ForBrowserHref("/api/archives/x/media/y/content").Should().StartWith("/api/");
        SafeUri.ForBrowserHref("file://local.wav").Should().BeNull();
        SafeUri.ForBrowserHref("/var/data/secret.pdf").Should().BeNull();
        SafeUri.ForBrowserHref("javascript:alert(1)").Should().BeNull();
        SafeUri.ForBrowserHref(null).Should().BeNull();
    }
}
