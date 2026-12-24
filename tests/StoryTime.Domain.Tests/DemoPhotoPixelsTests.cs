using FluentAssertions;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class DemoPhotoPixelsTests
{
    [Fact]
    public void Demo_photo_pixels_are_valid_photographic_jpegs_for_local_demo_ids()
    {
        DemoPhotoPixels.IsDemoExternalId("local-demo-1998-1").Should().BeTrue();
        DemoPhotoPixels.IsDemoExternalId("upload-1").Should().BeFalse();

        var gathering = DemoPhotoPixels.JpegFor("local-demo-1998-1");
        var travel = DemoPhotoPixels.JpegFor("local-demo-1998-2");

        gathering[0].Should().Be(0xFF);
        gathering[1].Should().Be(0xD8);
        gathering[2].Should().Be(0xFF);
        travel.Should().NotEqual(gathering);

        // Regression: !18 embedded solid placards (~1.5KB blue/beige blocks). QA needs real photo pixels.
        DemoPhotoPixels.LooksPhotographic(gathering).Should().BeTrue();
        DemoPhotoPixels.LooksPhotographic(travel).Should().BeTrue();
        gathering.Length.Should().BeGreaterThan(DemoPhotoPixels.MinPhotographicByteLength);
        travel.Length.Should().BeGreaterThan(DemoPhotoPixels.MinPhotographicByteLength);
        DemoPhotoPixels.LooksPhotographic(new byte[] { 0xFF, 0xD8, 0xFF }).Should().BeFalse();
    }

    [Fact]
    public void Seeded_library_demo_ids_get_photographic_jpegs_not_svg_paths()
    {
        // DemoDataSeeder uses these external ids for Graduation day / Clear Lake dusk (#62).
        DemoPhotoPixels.IsDemoExternalId("demo-clear-lake-1995").Should().BeTrue();
        DemoPhotoPixels.IsDemoExternalId("demo-graduation-2001").Should().BeTrue();
        DemoPhotoPixels.IsDemoExternalId("demo-other").Should().BeFalse();

        var lake = DemoPhotoPixels.JpegFor("demo-clear-lake-1995");
        var graduation = DemoPhotoPixels.JpegFor("demo-graduation-2001");
        DemoPhotoPixels.LooksPhotographic(lake).Should().BeTrue();
        DemoPhotoPixels.LooksPhotographic(graduation).Should().BeTrue();
        // Clear Lake maps to the travel still; graduation must not flip to travel via Contains("-2") on "-2001".
        lake.Should().Equal(DemoPhotoPixels.JpegFor("local-demo-1998-2"));
        graduation.Should().Equal(DemoPhotoPixels.JpegFor("local-demo-1998-1"));
        graduation.Should().NotEqual(lake);
    }
}
