using FluentAssertions;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class MediaProviderLabelsTests
{
    [Theory]
    [InlineData(MediaProviderKind.GooglePhotos, "Google Photos")]
    [InlineData(MediaProviderKind.ApplePhotos, "Apple Photos")]
    [InlineData(MediaProviderKind.Immich, "Immich")]
    [InlineData(MediaProviderKind.Local, "Local")]
    [InlineData(MediaProviderKind.OneDrive, "OneDrive")]
    public void Enum_labels_are_human(MediaProviderKind kind, string expected) =>
        MediaProviderLabels.For(kind).Should().Be(expected);

    [Theory]
    [InlineData("GooglePhotos", "Google Photos")]
    [InlineData("ApplePhotos", "Apple Photos")]
    [InlineData("googlephotos", "Google Photos")]
    [InlineData("Local", "Local")]
    public void String_keys_map_to_human_labels(string key, string expected) =>
        MediaProviderLabels.For(key).Should().Be(expected);

    [Fact]
    public void Unknown_provider_strings_pass_through() =>
        MediaProviderLabels.For("CustomAlbum").Should().Be("CustomAlbum");
}
