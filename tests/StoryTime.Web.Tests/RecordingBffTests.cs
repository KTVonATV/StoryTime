using FluentAssertions;

namespace StoryTime.Web.Tests;

public class RecordingBffTests(StoryTimeWebFactory factory) : IClassFixture<StoryTimeWebFactory>
{
    private static string Path => $"/bff/archives/{Guid.NewGuid()}/memories/{Guid.NewGuid()}/recordings/{Guid.NewGuid()}";

    [Fact]
    public async Task Recording_Bff_Requires_Bearer_Token() =>
        ((int)(await factory.CreateClient().GetAsync(Path)).StatusCode).Should().Be(401);

    [Fact]
    public async Task Recording_Bff_Reports_An_Unreachable_Api()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer test-token");
        ((int)(await factory.CreateClient().SendAsync(request)).StatusCode).Should().Be(502);
    }
}
