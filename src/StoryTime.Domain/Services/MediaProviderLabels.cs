using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Services;

/// <summary>
/// User-facing labels for photo library / media providers.
/// Machine keys stay as <see cref="MediaProviderKind"/> names (e.g. GooglePhotos).
/// </summary>
public static class MediaProviderLabels
{
    public static string For(MediaProviderKind kind) => kind switch
    {
        MediaProviderKind.GooglePhotos => "Google Photos",
        MediaProviderKind.ApplePhotos => "Apple Photos",
        MediaProviderKind.OneDrive => "OneDrive",
        MediaProviderKind.Immich => "Immich",
        MediaProviderKind.Local => "Local",
        _ => kind.ToString()
    };

    public static string For(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
            return For(MediaProviderKind.Local);
        return Enum.TryParse<MediaProviderKind>(provider.Trim(), ignoreCase: true, out var kind)
            ? For(kind)
            : provider.Trim();
    }
}
