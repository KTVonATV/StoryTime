namespace StoryTime.Domain.Common;

/// <summary>
/// Marks entities that belong to a single life archive (tenant isolation).
/// </summary>
public interface IArchiveScoped
{
    Guid ArchiveId { get; }
}
