using System.Net.Http.Headers;
using FluentAssertions;

namespace StoryTime.Web.Tests;

public class SpeechBffTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly HttpClient _client;

    public SpeechBffTests(StoryTimeWebFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Transcribe_Bff_Requires_Bearer_Token()
    {
        var response = await _client.PostAsync("/bff/transcribe", new StringContent(""));
        ((int)response.StatusCode).Should().Be(401);
    }

    [Fact]
    public async Task Transcribe_Bff_Does_Not_Crash_On_MediaRecorder_Codec_Content_Type()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(Guid.NewGuid().ToString("D")), "archiveId");
        var bytes = new ByteArrayContent([1, 2, 3, 4, 5, 6, 7, 8]);
        bytes.Headers.ContentType = MediaTypeHeaderValue.Parse("audio/webm;codecs=opus");
        form.Add(bytes, "file", "turn.webm");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/bff/transcribe") { Content = form };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer test-token");

        var response = await _client.SendAsync(request);

        ((int)response.StatusCode).Should().Be(502,
            "codec Content-Type must parse; this factory's API is unreachable so the BFF returns 502, not 500");
    }
}
