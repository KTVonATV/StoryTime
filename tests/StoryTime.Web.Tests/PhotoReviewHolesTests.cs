using FluentAssertions;
using StoryTime.Domain.Services;

namespace StoryTime.Web.Tests;

public class PhotoReviewHolesTests
{
    [Fact]
    public void Settings_and_Media_have_a_device_upload_picker_wired_to_upload()
    {
        var settings = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Settings.razor"));
        var media = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "MediaPage.razor"));
        var api = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Services", "ApiClient.cs"));

        settings.Should().Contain("<FileButton");
        settings.Should().Contain("UploadDevicePhotos");
        settings.Should().Contain("Upload from this device");
        settings.Should().Contain("not a full iCloud library crawl");
        media.Should().Contain("<FileButton");
        media.Should().Contain("UploadMediaAsync");
        api.Should().Contain("/media/upload");
    }

    [Fact]
    public void Google_picker_follows_pickerUri_and_keeps_callback_query()
    {
        var settings = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Settings.razor"));
        settings.Should().Contain("start.PickerUri");
        settings.Should().Contain("GooglePhotosCallback.IsAllowedPickerUri");
        settings.Should().Contain("FollowGooglePhotosCallbackAsync");
        settings.Should().Contain("ParseQuery(uri.Query)");
        settings.Should().Contain("pickerUri");

        var service = File.ReadAllText(Path.Combine(
            RepoRoot(), "src", "StoryTime.Infrastructure", "Media", "PhotoLibraryService.cs"));
        service.Should().Contain("GooglePhotosCallback.AppendQueryBeforeFragment");
        service.Should().NotContain("if (returnUrl.Contains('#', StringComparison.Ordinal))");

        GooglePhotosCallback.AppendQueryBeforeFragment("/settings#photos", "googlePhotos=1&pickerUri=x")
            .Should().Be("/settings?googlePhotos=1&pickerUri=x#photos");
    }

    [Fact]
    public void Interview_and_media_img_src_use_content_url_not_http_original()
    {
        var interview = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        interview.Should().Contain("ResolvePhotoSrcAsync");
        interview.Should().Contain("GetMediaContentDataUrlAsync");
        // #159: the relative content path 404s in the browser, so it is no longer a fallback.
        interview.Should().NotContain("MediaDisplayUrl.ContentPath");
        interview.Should().Contain("MediaDisplayUrl.ForBrowserImgSrc(data)");
        interview.Should().NotContain("currentPhotoSrc = media.ThumbnailUrl ?? media.OriginalUrl");
        interview.Should().NotContain("currentPhotoSrc = plan.ThumbnailUrl ?? plan.OriginalUrl");
        interview.Should().NotContain("StartsWith(\"http\", StringComparison.OrdinalIgnoreCase) is false");

        var media = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "MediaPage.razor"));
        media.Should().Contain("GetMediaContentDataUrlAsync");
        media.Should().Contain("MediaDisplayUrl.ForBrowserImgSrc(data)");
        media.Should().NotContain("var thumb = m.ThumbnailUrl ?? m.OriginalUrl");
        // After a failed content fetch, do not fall back to a bare ContentPath (404 → broken img, #62).
        media.Should().NotContain("ForImgSrc(data, MediaDisplayUrl.ContentPath(archiveId, item.Id)");

        var google = File.ReadAllText(Path.Combine(
            RepoRoot(), "src", "StoryTime.Infrastructure", "Media", "GooglePhotosPickerClient.cs"));
        google.Should().Contain("IsAllowedDownloadHost");
        google.Should().NotContain("EndsWith(\"googleusercontent.com\"");
    }

    [Fact]
    public void Resume_restores_prompting_photo_and_talk_starts_photo_led()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        razor.Should().Contain("RestorePromptingPhotoAsync");
        razor.Should().Contain("PromptingMediaAssetId");
        razor.Should().Contain("StartInterviewCore(AriaStoryMode.Photo)");
        razor.Should().Contain("mode is AriaStoryMode.Photo");
        razor.Should().Contain("mode is AriaStoryMode.Interview && !SeededStart");
        razor.Should().Contain("Another picture");
        razor.Should().Contain("skippedThisSession");
        razor.Should().Contain("allowBrowserPrompt");
        razor.Should().NotContain("t.Contains(\"another picture\"");
    }


    [Fact]
    public void Demo_pixels_are_photographic_not_solid_placards()
    {
        var demo = File.ReadAllText(Path.Combine(RepoRoot(), "src", "StoryTime.Domain", "Services", "DemoPhotoPixels.cs"));
        demo.Should().Contain("LooksPhotographic");
        demo.Should().Contain("MinPhotographicByteLength");
        demo.Should().NotContain("320x240 solid placards");
        StoryTime.Domain.Services.DemoPhotoPixels.LooksPhotographic(
            StoryTime.Domain.Services.DemoPhotoPixels.JpegFor("local-demo-1998-1")).Should().BeTrue();
    }

    [Fact]
    public void Interview_photo_frame_renders_img_from_resolved_content_src()
    {
        var interview = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        interview.Should().Contain("<figure class=\"interview-photo\">");
        interview.Should().Contain("<img src=\"@currentPhotoSrc\"");
        interview.Should().Contain("interview-photo-fallback");
        interview.Should().Contain("ResolvePhotoSrcAsync");
        interview.Should().Contain("GetMediaContentDataUrlAsync");
        // Paint the image whenever the authenticated data URL loaded; otherwise the
        // existing interview-photo-fallback (no broken relative /api image, #159).
        interview.Should().Contain("return MediaDisplayUrl.ForBrowserImgSrc(data);");
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(WebContentRoot.Find());
        return dir.Parent!.Parent!.FullName;
    }
}
