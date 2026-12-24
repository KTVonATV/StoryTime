namespace StoryTime.Web.Services;

/// <summary>
/// Result of <c>window.storytimeRevealTypedComposer()</c> (#27): whether the phone
/// layout scrolled the HUD + Type a reply composer into view above the bottom nav.
/// </summary>
public enum TypedComposerReveal
{
    /// <summary>The composer is not in the DOM yet.</summary>
    Missing = -1,

    /// <summary>Desktop / wide viewport: nothing to do; keep the normal chat scroll.</summary>
    NotNarrow = 0,

    /// <summary>Phone viewport: the composer dock was scrolled into view.</summary>
    Revealed = 1,

    /// <summary>A follow-up turn while the user has scrolled away to reread: do not scroll.</summary>
    Skipped = 2,
}
