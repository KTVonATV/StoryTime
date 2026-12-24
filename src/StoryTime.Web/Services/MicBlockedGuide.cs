namespace StoryTime.Web.Services;

/// <summary>
/// For #181: platform-specific steps to turn the microphone back on after getUserMedia failed with
/// NotAllowedError (or the Permissions API says "denied"). The browser reports its platform through
/// storytimeMicPlatform() in speech.js; the matching steps are shown first and the others sit behind a
/// disclosure. Chrome on iPad/iPhone (CriOS) is first in the fallback order because that is where the bug
/// was reported.
/// </summary>
public static class MicBlockedGuide
{
    public const string IosChrome = "ios-chrome";
    public const string IosSafari = "ios-safari";
    public const string IosOther = "ios-other";
    public const string DesktopChrome = "desktop-chrome";
    public const string DesktopEdge = "desktop-edge";
    public const string DesktopFirefox = "desktop-firefox";
    public const string DesktopSafari = "desktop-safari";
    public const string Other = "other";

    public sealed record Section(string Key, string Title, IReadOnlyList<string> Steps, string? Note = null);

    public const string BlockedMessage =
        "The microphone is blocked for this site, so Aria can’t hear you. Follow the steps below to turn it on, then tap Try again. You can also type your answers instead.";

    /// <summary>
    /// For the #181 follow-up: the mic is on the device but unusable (NotReadable / Abort, or a track that ended or
    /// stayed muted right after it opened, which is what iPad/iPhone do when the Settings switch for the browser
    /// goes off after access was allowed). The cause is not certain, so the copy does not claim one.
    /// </summary>
    public const string UnavailableMessage =
        "Aria can’t use the microphone right now. It may be turned off for this browser, or another app may be using it. Follow the steps below to turn it on, then tap Try again. You can also type your answers instead.";

    public const string StillBlockedMessage =
        "The microphone is still blocked. If you just changed the setting, reload the page.";

    /// <summary>Follow-up to #181 (QA note 13693): a failed Try again while the mic is allowed but unusable.</summary>
    public const string StillUnavailableMessage =
        "The microphone still isn’t working. If you just changed the setting, reload the page.";

    public static readonly IReadOnlyList<Section> All =
    [
        new(IosChrome, "Chrome on iPad or iPhone",
        [
            "Open the Settings app, tap Apps (on older iPadOS, scroll straight to Chrome), tap Chrome, and turn Microphone on.",
            "Back in Chrome, tap the icon to the left of the web address, tap Permissions, and turn Microphone on.",
            "Tap Try again. If nothing changes, reload the page."
        ], "While the Microphone switch for Chrome is off in the Settings app, Chrome never asks and this site never gets a prompt."),
        new(IosSafari, "Safari on iPad or iPhone",
        [
            "Tap aA in the address bar, then tap Website Settings.",
            "Set Microphone to Allow.",
            "Reload the page, or tap Try again."
        ], "If Microphone is greyed out: open the Settings app, tap Safari, tap Microphone, and set it to Ask or Allow."),
        new(DesktopChrome, "Chrome on a computer",
        [
            "Click the site settings icon to the left of the web address.",
            "Turn Microphone on (or set it to Allow).",
            "Click Try again, or reload the page."
        ]),
        new(DesktopEdge, "Microsoft Edge",
        [
            "Click the lock icon to the left of the web address, then Permissions for this site.",
            "Set Microphone to Allow.",
            "Click Try again, or reload the page."
        ]),
        new(DesktopFirefox, "Firefox",
        [
            "Click the microphone or lock icon to the left of the web address.",
            "Next to Use the microphone, click the X to clear Blocked.",
            "Click Try again and choose Allow when Firefox asks."
        ]),
        new(DesktopSafari, "Safari on a Mac",
        [
            "In the menu bar, choose Safari, then Settings for this website.",
            "Set Microphone to Allow.",
            "Click Try again, or reload the page."
        ])
    ];

    /// <summary>The detected platform's section first, then the rest in the default order.</summary>
    public static (Section? Primary, IReadOnlyList<Section> Others) For(string? platform)
    {
        var key = Normalize(platform);
        // Firefox / Edge / Opera on iOS use the same OS switch as Chrome (Settings > Apps > the browser).
        if (key == IosOther) key = IosChrome;
        var primary = All.FirstOrDefault(s => s.Key == key);
        var others = All.Where(s => s != primary).ToList();
        return (primary, others);
    }

    public static string Normalize(string? platform) =>
        platform?.Trim().ToLowerInvariant() switch
        {
            IosChrome => IosChrome,
            IosSafari => IosSafari,
            IosOther => IosOther,
            DesktopChrome => DesktopChrome,
            DesktopEdge => DesktopEdge,
            DesktopFirefox => DesktopFirefox,
            DesktopSafari => DesktopSafari,
            _ => Other
        };

    /// <summary>
    /// True for a JS error that means the browser or OS refused the microphone (not a missing tap, a timeout,
    /// or a missing device): speech.js "mic-denied", or a raw NotAllowedError / PermissionDeniedError.
    /// </summary>
    public static bool IsBlockedError(string? jsMessage)
    {
        if (string.IsNullOrWhiteSpace(jsMessage)) return false;
        return IsUnavailableError(jsMessage)
            || jsMessage.Contains("mic-denied", StringComparison.OrdinalIgnoreCase)
            || jsMessage.Contains("NotAllowedError", StringComparison.OrdinalIgnoreCase)
            || jsMessage.Contains("PermissionDenied", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// For the #181 follow-up: speech.js "mic-unavailable" (the mic opened but failed or went silent), or a raw
    /// NotReadableError / TrackStartError / AbortError. Uses the recovery panel with the cause-neutral copy.
    /// </summary>
    public static bool IsUnavailableError(string? jsMessage)
    {
        if (string.IsNullOrWhiteSpace(jsMessage)) return false;
        return jsMessage.Contains("mic-unavailable", StringComparison.OrdinalIgnoreCase)
            || jsMessage.Contains("NotReadableError", StringComparison.OrdinalIgnoreCase)
            || jsMessage.Contains("TrackStartError", StringComparison.OrdinalIgnoreCase)
            || jsMessage.Contains("AbortError", StringComparison.OrdinalIgnoreCase);
    }
}
