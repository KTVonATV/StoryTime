using Microsoft.Extensions.Options;
using StoryTime.Domain.Services;

namespace StoryTime.Infrastructure.Media;

public class RecordingStore(IOptions<MediaStorageOptions> options) : IRecordingStore
{
    public async Task<string> SaveAsync(Guid archiveId, Guid recordingId, string extension, Stream content, CancellationToken ct = default)
    {
        var key = $"{archiveId:D}/recordings/{recordingId:D}{extension}";
        var path = options.Value.PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            await using var file = File.Create(path);
            await content.CopyToAsync(file, ct);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        return key;
    }

    public Stream? OpenRead(string storageKey)
    {
        var path = options.Value.PathFor(storageKey);
        return File.Exists(path) ? File.OpenRead(path) : null;
    }

    public void Delete(string storageKey)
    {
        var path = options.Value.PathFor(storageKey);
        if (File.Exists(path)) // File.Delete throws when the folder is gone too.
            File.Delete(path);
    }
}
