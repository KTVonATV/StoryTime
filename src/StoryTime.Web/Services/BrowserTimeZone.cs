using Microsoft.JSInterop;

namespace StoryTime.Web.Services;

/// <summary>
/// The viewer's time zone for this circuit (#64). Read once from the browser
/// (<c>Intl.DateTimeFormat().resolvedOptions().timeZone</c>) and used to format timestamps in
/// Razor with <see cref="TimeZoneInfo"/>, so Blazor owns the rendered text and re-renders it
/// normally. Until the zone is known (prerender, or interop unavailable), callers get the
/// stored wall-clock time without an offset.
/// </summary>
public sealed class BrowserTimeZone
{
    Task? loading;

    /// <summary>The resolved zone, or null until the browser answers (or if it can't be resolved).</summary>
    public TimeZoneInfo? Zone { get; private set; }

    /// <summary>Raised after <see cref="Zone"/> changes so components can re-render.</summary>
    public event Action? Changed;

    /// <summary>Asks the browser for its zone, once per circuit. Safe to call from many components.</summary>
    public Task EnsureAsync(IJSRuntime js) => loading ??= LoadAsync(js);

    async Task LoadAsync(IJSRuntime js)
    {
        try
        {
            var id = await js.InvokeAsync<string?>("storytimeBrowserTimeZone");
            SetZoneId(id);
        }
        catch
        {
            // Prerender or disconnected circuit: keep the fallback; a later render may retry.
            loading = null;
        }
    }

    /// <summary>Applies an IANA/Windows zone id. Unknown ids leave the fallback in place.</summary>
    public void SetZoneId(string? id)
    {
        TimeZoneInfo? zone = null;
        if (!string.IsNullOrWhiteSpace(id))
        {
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(id.Trim()); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }

        if (ReferenceEquals(zone, Zone) || (zone is not null && Zone is not null && zone.Id == Zone.Id)) return;
        Zone = zone;
        Changed?.Invoke();
    }

    /// <summary>Formats a stored instant in the viewer's zone (short date + time), or without an offset if unknown.</summary>
    public string Format(DateTimeOffset value) =>
        Zone is null
            ? value.DateTime.ToString("g")
            : TimeZoneInfo.ConvertTime(value, Zone).ToString("g");
}
