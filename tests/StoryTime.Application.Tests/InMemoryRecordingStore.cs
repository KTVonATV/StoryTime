using System.Collections.Concurrent;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Tests;

internal sealed class InMemoryRecordingStore : IRecordingStore
{
    public ConcurrentDictionary<string, byte[]> Files { get; } = new();

    public async Task<string> SaveAsync(Guid archiveId, Guid recordingId, string extension, Stream content, CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        var key = $"{archiveId:D}/recordings/{recordingId:D}{extension}";
        Files[key] = ms.ToArray();
        return key;
    }

    public Stream? OpenRead(string storageKey) => Files.TryGetValue(storageKey, out var bytes) ? new MemoryStream(bytes) : null;
    public void Delete(string storageKey) => Files.TryRemove(storageKey, out _);
}
