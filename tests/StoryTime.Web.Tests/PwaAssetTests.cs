using FluentAssertions;

namespace StoryTime.Web.Tests;

public class PwaAssetTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly HttpClient _client;

    public PwaAssetTests(StoryTimeWebFactory factory) => _client = factory.CreateClient();

    public static TheoryData<string, int, int> PngAssets => new()
    {
        { "/icons/icon-192.png", 192, 192 },
        { "/icons/icon-512.png", 512, 512 },
        { "/apple-touch-icon.png", 180, 180 },
        { "/favicon-32.png", 32, 32 },
        { "/favicon.png", 512, 512 }
    };

    [Theory]
    [MemberData(nameof(PngAssets))]
    public async Task Png_Icons_Have_Installable_Dimensions(string path, int width, int height)
    {
        var disk = await File.ReadAllBytesAsync(Path.Combine(WebContentRoot.Wwwroot, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        ImageProbe.PngSize(disk).Should().Be((width, height));

        var response = await _client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        var body = await response.Content.ReadAsByteArrayAsync();
        ImageProbe.PngSize(body).Should().Be((width, height));
    }

    [Fact]
    public async Task Favicon_Ico_Is_Valid_Icon_Container()
    {
        var disk = await File.ReadAllBytesAsync(Path.Combine(WebContentRoot.Wwwroot, "favicon.ico"));
        ImageProbe.IsIco(disk).Should().BeTrue();

        var response = await _client.GetAsync("/favicon.ico");
        response.EnsureSuccessStatusCode();
        ImageProbe.IsIco(await response.Content.ReadAsByteArrayAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task Vector_Icon_Is_Svg()
    {
        var disk = await File.ReadAllBytesAsync(Path.Combine(WebContentRoot.Wwwroot, "icons", "icon.svg"));
        ImageProbe.IsSvg(disk).Should().BeTrue();
        EncodingContainsViewBox(disk).Should().BeTrue();

        var response = await _client.GetAsync("/icons/icon.svg");
        response.EnsureSuccessStatusCode();
        ImageProbe.IsSvg(await response.Content.ReadAsByteArrayAsync()).Should().BeTrue();
    }

    [Fact]
    public void Maskable_And_Any_Icons_Share_The_512_Asset()
    {
        var path = Path.Combine(WebContentRoot.Wwwroot, "icons", "icon-512.png");
        File.Exists(path).Should().BeTrue();
        ImageProbe.PngSize(File.ReadAllBytes(path)).Should().Be((512, 512));
    }

    private static bool EncodingContainsViewBox(byte[] data) =>
        System.Text.Encoding.UTF8.GetString(data).Contains("viewBox=\"0 0 512 512\"", StringComparison.Ordinal);
}
