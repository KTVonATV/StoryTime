namespace StoryTime.Web.Services;

/// <summary>
/// For #117: Blazor renders a <c>bool</c> attribute value as present/absent (aria-pressed="" or omitted),
/// which assistive tech cannot read as a state. Boolean ARIA attributes must be the strings "true"/"false".
/// </summary>
public static class AriaBool
{
    public static string Of(bool value) => value ? "true" : "false";

    /// <summary>"page" for the current nav link, otherwise null so the attribute is omitted.</summary>
    public static string? CurrentPage(bool isCurrent) => isCurrent ? "page" : null;
}
