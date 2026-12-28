using FluentAssertions;

namespace StoryTime.Web.Tests;

public class ExportBffTests(StoryTimeWebFactory factory) : IClassFixture<StoryTimeWebFactory>
{
    [Fact]
    public async Task Export_Bff_Requires_Bearer_Token()
    {
        var response = await factory.CreateClient().PostAsync("/bff/export", null);
        ((int)response.StatusCode).Should().Be(401);
    }

    [Fact]
    public async Task Export_Bff_Reports_An_Unreachable_Api()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/bff/export");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer test-token");
        var response = await factory.CreateClient().SendAsync(request);
        ((int)response.StatusCode).Should().Be(502);
    }
}
