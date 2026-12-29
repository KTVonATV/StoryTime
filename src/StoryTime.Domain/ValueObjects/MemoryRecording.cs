namespace StoryTime.Domain.ValueObjects;

/// <summary>An audio file kept with a memory. <paramref name="FileName"/> is the name it was imported under.</summary>
public sealed record MemoryRecording(Guid Id, string FileName, string ContentType, string StorageKey);
