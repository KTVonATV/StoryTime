namespace StoryTime.Web.Services;

public static class EntityLinks
{
    public static string Href(string? entityType, Guid entityId, Guid? familyArchiveId = null)
    {
        if (familyArchiveId is Guid familyId)
            return $"/families/{familyId:D}";
        var path = PathFor(entityType);
        if (string.Equals(entityType?.Trim(), "memory", StringComparison.OrdinalIgnoreCase))
            return $"{path}/{entityId:D}";
        return $"{path}?id={entityId:D}";
    }

    public static string PathFor(string? entityType) => entityType?.Trim().ToLowerInvariant() switch
    {
        "person" => "/people",
        "place" => "/places",
        "memory" => "/memories",
        "belief" => "/beliefs",
        "lifeevent" or "event" => "/timeline",
        "organization" => "/organizations",
        "goal" => "/goals",
        "conversation" => "/interview",
        "mediaasset" or "media" => "/media",
        "document" or "documentasset" => "/documents",
        "narrative" => "/narratives",
        "extractedfact" or "fact" => "/history",
        "relationship" => "/relationships",
        "storyshare" or "share" => "/families",
        _ => "/coverage"
    };
}
