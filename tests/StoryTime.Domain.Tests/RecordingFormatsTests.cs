using FluentAssertions;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class RecordingFormatsTests
{
    [Theory]
    [InlineData("Grandpa.MP3", "audio/mpeg", ".mp3", "audio/mpeg")]
    [InlineData("voice memo.m4a", "", ".m4a", "audio/mp4")]
    [InlineData("clip.webm", "video/webm", ".webm", "audio/webm")]
    [InlineData("no extension", "audio/ogg; codecs=opus", ".ogg", "audio/ogg")]
    [InlineData("page.html", "audio/wav", ".wav", "audio/wav")]
    public void Supported_audio_gets_a_type_from_the_list(string name, string type, string extension, string served) =>
        RecordingFormats.Resolve(name, type).Should().Be((extension, served));

    [Theory]
    [InlineData("page.html", "text/html")]
    [InlineData("old.amr", "audio/amr")]
    [InlineData("photo.jpg", "image/jpeg")]
    [InlineData(null, null)]
    public void Anything_else_is_refused(string? name, string? type) =>
        RecordingFormats.Resolve(name, type).Should().BeNull();
}
