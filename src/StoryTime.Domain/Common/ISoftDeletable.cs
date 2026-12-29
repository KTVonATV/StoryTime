namespace StoryTime.Domain.Common;

/// <summary>
/// Hidden from every query while <see cref="DeletedAt"/> is set, so it can still be restored.
/// Code that must see these rows asks for them with IgnoreQueryFilters.
/// </summary>
public interface ISoftDeletable
{
    DateTimeOffset? DeletedAt { get; set; }
}
