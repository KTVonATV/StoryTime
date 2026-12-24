using FluentAssertions;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class PhotoReviewGuardTests
{
    [Fact]
    public void Google_callback_puts_query_before_the_photos_hash()
    {
        var url = GooglePhotosCallback.AppendQueryBeforeFragment(
            "/settings#photos",
            "googlePhotos=1&pickerUri=https%3A%2F%2Fphotospicker.googleapis.com%2Fv1%2Fsessions%2Fabc&sessionId=abc");
        url.Should().StartWith("/settings?");
        url.Should().Contain("googlePhotos=1");
        url.Should().Contain("pickerUri=");
        url.Should().EndWith("#photos");
        url.Should().NotContain("#photos?");
    }

    [Fact]
    public void Google_picker_hosts_are_allow_listed()
    {
        GooglePhotosCallback.IsAllowedPickerUri("https://photospicker.googleapis.com/v1/sessions/abc").Should().BeTrue();
        GooglePhotosCallback.IsAllowedAuthorizationUri("https://accounts.google.com/o/oauth2/v2/auth?x=1").Should().BeTrue();
        GooglePhotosCallback.IsAllowedPickerUri("https://evil.example/steal").Should().BeFalse();
        GooglePhotosCallback.IsAllowedPickerUri("http://photospicker.googleapis.com/v1/sessions/abc").Should().BeFalse();
    }

    [Fact]
    public void Local_root_rejects_dot_dot_and_paths_outside_the_jail()
    {
        var jail = Path.Combine(Path.GetTempPath(), "storytime-jail-" + Guid.NewGuid().ToString("N"));
        var inside = Path.Combine(jail, "albums");
        Directory.CreateDirectory(inside);
        File.WriteAllBytes(Path.Combine(inside, "pic.jpg"), [1, 2, 3]);
        try
        {
            LocalPhotoRoot.TryNormalizeRoot(inside, jail, out var root, out var error).Should().BeTrue();
            root.Should().Be(Path.GetFullPath(inside));
            error.Should().BeNull();

            LocalPhotoRoot.TryNormalizeRoot(Path.Combine(jail, "..", "outside"), jail, out _, out var escapeError)
                .Should().BeFalse();
            escapeError.Should().NotBeNullOrWhiteSpace();

            LocalPhotoRoot.TryResolveFile(inside, "pic.jpg", out var file).Should().BeTrue();
            File.Exists(file).Should().BeTrue();
            LocalPhotoRoot.TryResolveFile(inside, "../pic.jpg", out _).Should().BeFalse();
            LocalPhotoRoot.TryResolveFile(inside, "/etc/passwd", out _).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(jail, true);
        }
    }

    [Fact]
    public void Media_fetch_guard_stays_on_the_configured_immich_base()
    {
        MediaFetchGuard.IsUnderConfiguredBase("https://immich.example", "https://immich.example/api/assets/abc/original")
            .Should().BeTrue();
        MediaFetchGuard.IsUnderConfiguredBase("https://immich.example", "https://attacker.example/steal")
            .Should().BeFalse();
        MediaFetchGuard.IsSafeExternalId("a1b2c3").Should().BeTrue();
        MediaFetchGuard.IsSafeExternalId("../etc/passwd").Should().BeFalse();
        MediaFetchGuard.IsSafeExternalId("abc/def").Should().BeFalse();
    }

    [Fact]
    public void Empty_deploy_jail_rejects_absolute_host_paths()
    {
        LocalPhotoRoot.TryNormalizeRoot("/etc", null, out var root, out var error).Should().BeFalse();
        root.Should().BeNull();
        error.Should().NotBeNullOrWhiteSpace();
        LocalPhotoRoot.TryNormalizeRoot("/etc", "", out _, out _).Should().BeFalse();
        LocalPhotoRoot.TryNormalizeRoot(null, null, out var empty, out var emptyError).Should().BeTrue();
        empty.Should().BeNull();
        emptyError.Should().BeNull();
        LocalPhotoRoot.LooksLikeHostPath("/etc").Should().BeTrue();
        LocalPhotoRoot.LooksLikeHostPath("C:\\Photos").Should().BeTrue();
        LocalPhotoRoot.LooksLikeHostPath("https://immich.example").Should().BeFalse();
        LocalPhotoRoot.LooksLikeHostPath("local-folder").Should().BeFalse();
    }

    [Fact]
    public void Googleusercontent_download_host_requires_a_dot_boundary()
    {
        GooglePhotosCallback.IsAllowedDownloadHost("lh3.googleusercontent.com").Should().BeTrue();
        GooglePhotosCallback.IsAllowedDownloadHost("googleusercontent.com").Should().BeTrue();
        GooglePhotosCallback.IsAllowedDownloadHost("evilgoogleusercontent.com").Should().BeFalse();
        GooglePhotosCallback.IsAllowedDownloadHost("googleapis.com").Should().BeTrue();
        GooglePhotosCallback.IsAllowedDownloadHost("evilgoogleapis.com").Should().BeFalse();
        GooglePhotosCallback.IsAllowedDownloadHost("photos.google.com").Should().BeTrue();
        GooglePhotosCallback.IsAllowedDownloadHost("attacker.example").Should().BeFalse();
    }

    [Fact]
    public void Img_src_prefers_content_or_data_url_and_rejects_http_original()
    {
        var archiveId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var mediaId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var content = MediaDisplayUrl.ContentPath(archiveId, mediaId);
        content.Should().Be($"/api/archives/{archiveId:D}/media/{mediaId:D}/content");
        MediaDisplayUrl.IsSafeImgSrc(content).Should().BeTrue();
        MediaDisplayUrl.IsSafeImgSrc("data:image/jpeg;base64,abc").Should().BeTrue();
        MediaDisplayUrl.IsSafeImgSrc("https://attacker.example/steal").Should().BeFalse();
        MediaDisplayUrl.IsSafeImgSrc("http://immich.test/api/assets/1/original").Should().BeFalse();
        MediaDisplayUrl.ForImgSrc("https://attacker.example/steal", content).Should().Be(content);
        MediaDisplayUrl.ForImgSrc("data:image/jpeg;base64,abc", "https://attacker.example/steal")
            .Should().StartWith("data:image/");
        MediaDisplayUrl.ForImgSrc("https://attacker.example/steal").Should().BeNull();
    }
}
