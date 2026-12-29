namespace StoryTime.Domain.Services;

/// <summary>Audio files people can import and play back in a browser.</summary>
public static class RecordingFormats
{
    public const int MaxBytes = 25 * 1024 * 1024;
    public const string Supported = "mp3, m4a, wav, ogg, opus, aac, flac, or webm";

    private static readonly Dictionary<string, string> TypeByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = "audio/mpeg",
        [".m4a"] = "audio/mp4",
        [".wav"] = "audio/wav",
        [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg",
        [".opus"] = "audio/ogg",
        [".aac"] = "audio/aac",
        [".flac"] = "audio/flac",
        [".webm"] = "audio/webm"
    };

    private static readonly Dictionary<string, string> ExtensionByType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["audio/mpeg"] = ".mp3",
        ["audio/mp3"] = ".mp3",
        ["audio/mp4"] = ".m4a",
        ["audio/m4a"] = ".m4a",
        ["audio/x-m4a"] = ".m4a",
        ["audio/wav"] = ".wav",
        ["audio/x-wav"] = ".wav",
        ["audio/wave"] = ".wav",
        ["audio/vnd.wave"] = ".wav",
        ["audio/ogg"] = ".ogg",
        ["audio/opus"] = ".opus",
        ["audio/aac"] = ".aac",
        ["audio/flac"] = ".flac",
        ["audio/x-flac"] = ".flac",
        ["audio/webm"] = ".webm"
    };

    /// <summary>
    /// The extension to store and the type to serve, or null when the file is not supported audio.
    /// The type always comes from this list, never from the uploader, so a stored file cannot be served as a web page.
    /// The name goes first: phones often send m4a and webm files with a missing or video type.
    /// </summary>
    public static (string Extension, string ContentType)? Resolve(string? fileName, string? contentType)
    {
        var extension = Path.GetExtension(fileName ?? "");
        if (TypeByExtension.TryGetValue(extension, out var type))
            return (extension.ToLowerInvariant(), type);
        var bare = (contentType ?? "").Split(';', 2)[0].Trim();
        return ExtensionByType.TryGetValue(bare, out var fromType) ? (fromType, TypeByExtension[fromType]) : null;
    }
}

/// <summary>Keeps imported audio files beside the archive's photo files, so account deletion removes both.</summary>
public interface IRecordingStore
{
    /// <summary>Returns the storage key of the saved file.</summary>
    Task<string> SaveAsync(Guid archiveId, Guid recordingId, string extension, Stream content, CancellationToken ct = default);

    /// <summary>Null when the file is gone.</summary>
    Stream? OpenRead(string storageKey);

    void Delete(string storageKey);
}
