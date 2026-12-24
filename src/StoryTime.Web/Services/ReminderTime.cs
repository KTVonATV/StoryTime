namespace StoryTime.Web.Services;

/// <summary>
/// Coverage reminder picker time handling (#155). The <c>datetime-local</c> input has no zone, so
/// its value is wall-clock time in the viewer's browser zone. These helpers convert it to the UTC
/// instant that <c>KnowledgeGap.ReminderAt</c> stores (and the server compares with UtcNow), and seed
/// the default pick in the same zone. When the browser zone is unknown they keep the previous
/// behaviour (the server's local zone), so nothing changes for a circuit that can't report a zone.
/// </summary>
public static class ReminderTime
{
    /// <summary>The default pick: one week from <paramref name="utcNow"/>, as wall-clock time in <paramref name="zone"/>.</summary>
    public static DateTime DefaultPick(DateTimeOffset utcNow, TimeZoneInfo? zone)
    {
        var at = utcNow.AddDays(7);
        var wall = zone is null
            ? at.ToLocalTime().DateTime
            : TimeZoneInfo.ConvertTime(at, zone).DateTime;
        return new DateTime(wall.Year, wall.Month, wall.Day, wall.Hour, wall.Minute, 0, DateTimeKind.Unspecified);
    }

    /// <summary>
    /// Converts the picked wall-clock time in <paramref name="zone"/> to an absolute instant.
    /// A time skipped by a spring-forward gap moves forward by the gap; an ambiguous fall-back
    /// time uses the first (daylight) occurrence.
    /// </summary>
    public static DateTimeOffset ToInstant(DateTime picked, TimeZoneInfo? zone)
    {
        var wall = DateTime.SpecifyKind(picked, DateTimeKind.Unspecified);
        if (zone is null)
            return new DateTimeOffset(DateTime.SpecifyKind(picked, DateTimeKind.Local));

        if (zone.IsInvalidTime(wall))
            wall = wall.AddHours(1);

        var offset = zone.IsAmbiguousTime(wall)
            ? zone.GetAmbiguousTimeOffsets(wall).Max()
            : zone.GetUtcOffset(wall);
        return new DateTimeOffset(wall, offset).ToUniversalTime();
    }
}
