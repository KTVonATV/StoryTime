using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// #161 (QA note 13007 on #27): in a typed phone photo interview with the mic blocked, the photo was
/// pushed below the long mic error (0% visible at 360x740 and 667x375 before the first reply) and in
/// landscape it was a 52-55px strip. CSS source checks; layout itself is measured live (see the MR).
/// </summary>
public class PhotoStaysVisibleOnPhonesTests
{
    static string Css() => Regex.Replace(
        File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

    static string Rule(string css, string selector, int from = 0)
    {
        var idx = css.IndexOf(selector + " {", from, StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selector}");
        return css[idx..(css.IndexOf('}', idx) + 1)];
    }

    static int Order(string rule)
    {
        var m = Regex.Match(rule, @"order:\s*(-?\d+)");
        m.Success.Should().BeTrue($"rule has an order: {rule}");
        return int.Parse(m.Groups[1].Value);
    }

    [Fact]
    public void Photo_comes_first_in_the_typed_phone_extras_area_before_progress_and_errors()
    {
        var css = Css();
        var typed = css[css.IndexOf(".interview-live--typed .interview-stage > .interview-stage-extras {", StringComparison.Ordinal)..];
        var photo = Order(Rule(typed, ".interview-live--typed .interview-stage-extras > .interview-photo"));
        var progress = Order(Rule(typed, ".interview-live--typed .interview-stage-extras > .pane-progress"));
        var error = Order(Rule(typed, ".interview-live--typed .interview-stage-extras > .error"));
        photo.Should().BeLessThan(progress).And.BeLessThan(error);
    }

    [Fact]
    public void Landscape_photo_is_no_longer_a_strip_and_is_still_capped_by_the_viewport_height()
    {
        var css = Css();
        css.Should().NotContain("max-height: min(4rem, 14dvh)");
        var caps = Regex.Matches(css, @"\.interview-live--typed \.interview-photo img,\s*\.interview-live--typed \.interview-photo \.interview-photo-fallback \{([^}]*)\}")
            .Select(m => m.Groups[1].Value).ToList();
        // Portrait cap, then the landscape cap.
        caps.Should().Contain(c => c.Contains("max-height: min(8rem, 18dvh);", StringComparison.Ordinal));
        caps.Should().Contain(c => c.Contains("max-height: min(6.5rem, 26dvh);", StringComparison.Ordinal));
    }

    [Fact]
    public void Portrait_photo_cap_and_the_finish_card_collapse_are_unchanged()
    {
        var css = Css();
        // Portrait cap stays (the transcript and Send keep their room).
        css.Should().Contain("max-height: min(8rem, 18dvh);");
        // Intentional existing behavior (#27 r5): the finish card replaces the composer and the photo
        // collapses so the card is in view. #161 leaves that alone.
        Rule(css, ".interview-live--typed .interview-stage-extras:has(> .story-saved-card) > .interview-photo,\n    .interview-live--typed .interview-stage-extras:has(> .story-saved-card) > .photo-inference-panel")
            .Should().Contain("display: none");
    }
}
