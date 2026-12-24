using FluentAssertions;

namespace StoryTime.Web.Tests;

public class SettingsMobileNavTests
{
    [Fact]
    public void Settings_toc_uses_full_width_rows_on_mobile()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var mobileMedia = "@media (max-width: 720px)";
        // Find the settings-toc mobile override (after the base .settings-toc rule).
        var settingsToc = css.IndexOf(".settings-toc {", StringComparison.Ordinal);
        settingsToc.Should().BeGreaterThan(0);
        var mobileIdx = css.IndexOf(mobileMedia, settingsToc, StringComparison.Ordinal);
        mobileIdx.Should().BeGreaterThan(settingsToc);
        var block = css[mobileIdx..(mobileIdx + 420)];
        block.Should().Contain(".settings-toc");
        block.Should().Contain("min-height: 44px");
        block.Should().Contain("grid-template-columns: 1fr");
    }

    [Fact]
    public void Settings_toc_wraps_evenly_on_mid_desktop_widths()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain("@media (min-width: 901px) and (max-width: 1180px)");
        var idx = css.IndexOf("@media (min-width: 901px) and (max-width: 1180px)", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var block = css[idx..(idx + 320)];
        block.Should().Contain(".settings-toc");
        block.Should().Contain("grid-template-columns: repeat(4, minmax(0, max-content))");
    }

    [Fact]
    public void Settings_primary_cards_use_pair_plus_full_width_security()
    {
        var settings = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Settings.razor"));
        settings.Should().Contain("class=\"settings-cards\"");
        settings.Should().Contain("class=\"settings-cards__pair\"");
        var pairIdx = settings.IndexOf("settings-cards__pair", StringComparison.Ordinal);
        var profileIdx = settings.IndexOf("id=\"profile\"", pairIdx, StringComparison.Ordinal);
        var accessibilityIdx = settings.IndexOf("id=\"accessibility\"", pairIdx, StringComparison.Ordinal);
        var securityIdx = settings.IndexOf("id=\"security\"", StringComparison.Ordinal);
        pairIdx.Should().BeGreaterThan(0);
        profileIdx.Should().BeGreaterThan(pairIdx);
        accessibilityIdx.Should().BeGreaterThan(profileIdx);
        securityIdx.Should().BeGreaterThan(accessibilityIdx);

        // Security must sit outside the pair so it is not a third cramped column.
        var afterAccessibility = settings[accessibilityIdx..securityIdx];
        afterAccessibility.Should().Contain("</div>");
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain(".settings-cards__pair");
        css.Should().Contain("minmax(min(300px, 100%), 1fr)");
        css.Should().Contain("min-width: 1.15rem");
        // Checkbox rows themselves use the 44px target (not only the mobile toc).
        css.Should().Contain("label:has(> input[type=\"checkbox\"])");
        var cbIdx = css.IndexOf("label:has(> input[type=\"checkbox\"])", StringComparison.Ordinal);
        var cbBlock = css[cbIdx..(cbIdx + 280)];
        cbBlock.Should().Contain("min-height: 44px");
    }
    /// <summary>
    /// #67 QA 12-09: Profile and Accessibility each had their own Aria voice field and Shorter
    /// questions checkbox (real markup, not CSS-hidden), each with its own Save.
    /// Each setting now exists in exactly one place: Accessibility &amp; elder mode.
    /// </summary>
    [Fact]
    public void Each_setting_control_is_rendered_in_exactly_one_card()
    {
        var settings = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Settings.razor"));
        var profileIdx = settings.IndexOf("id=\"profile\"", StringComparison.Ordinal);
        var accessibilityIdx = settings.IndexOf("id=\"accessibility\"", StringComparison.Ordinal);
        var securityIdx = settings.IndexOf("id=\"security\"", StringComparison.Ordinal);
        var profile = settings[profileIdx..accessibilityIdx];
        var accessibility = settings[accessibilityIdx..securityIdx];

        // Voice + shorter questions: Accessibility only.
        accessibility.Should().Contain("@bind=\"ttsVoice\"");
        accessibility.Should().Contain("@bind=\"cognitive\"");
        accessibility.Should().Contain("Aria voice");
        accessibility.Should().Contain("Shorter questions (cognitive support)");
        profile.Should().NotContain("ttsVoice");
        profile.Should().NotContain("cognitive");
        profile.Should().NotContain("Aria voice");
        profile.Should().NotContain("Shorter questions");

        // No field is bound twice anywhere on the page, and no label text repeats.
        var binds = System.Text.RegularExpressions.Regex.Matches(settings, "@bind=\"(\\w+)\"")
            .Select(m => m.Groups[1].Value).ToList();
        binds.Should().OnlyHaveUniqueItems();
        settings.Split("Aria voice").Length.Should().Be(2, "Aria voice appears once");
        settings.Split("Shorter questions").Length.Should().Be(2, "Shorter questions appears once");

        // Both cards still save the whole settings record, and status shows under the card saved.
        settings.Should().Contain("Save(SaveSource.Profile)");
        settings.Should().Contain("Save(SaveSource.Accessibility)");
    }

    [Fact]
    public void Settings_card_pair_stacks_on_tablet_and_landscape_widths()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var pairIdx = css.IndexOf(".settings-cards__pair {", StringComparison.Ordinal);
        var mediaIdx = css.IndexOf("@media (max-width: 1180px) {", pairIdx, StringComparison.Ordinal);
        mediaIdx.Should().BeGreaterThan(pairIdx);
        var block = css[mediaIdx..(css.IndexOf("\n}", mediaIdx, StringComparison.Ordinal) + 2)];
        block.Should().Contain(".settings-cards__pair");
        block.Should().Contain("grid-template-columns: minmax(0, 1fr)");
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }
}
