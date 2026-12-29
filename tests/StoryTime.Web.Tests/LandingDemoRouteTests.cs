using FluentAssertions;

namespace StoryTime.Web.Tests;

public class LandingDemoRouteTests
{
    [Fact]
    public void Marketing_And_Demo_Pages_Exist_With_Expected_Routes()
    {
        var root = Path.Combine(WebContentRoot.Find(), "Components", "Pages");
        var required = new Dictionary<string, string[]>
        {
            ["Home.razor"] = ["@page \"/\"", "Try the demo", "how-it-works", "/demo"],
            ["About.razor"] = ["@page \"/about\""],
            ["Pricing.razor"] = ["@page \"/pricing\"", "Coming soon"],
            ["Help.razor"] = ["@page \"/help\""],
            ["Contact.razor"] = ["@page \"/contact\"", "/help", "/privacy", "/login"],
            ["Signup.razor"] = ["@page \"/signup\"", "/register"],
            ["Explore.razor"] = ["@page \"/explore\"", "/search"],
            ["Demo.razor"] = ["@page \"/demo\"", "Sample archive", "/register"],
            ["DemoStory.razor"] = ["@page \"/demo/stories/{StoryId:guid}\"", "Start free"],
        };

        foreach (var (file, needles) in required)
        {
            var path = Path.Combine(root, file);
            File.Exists(path).Should().BeTrue($"missing {file}");
            var source = File.ReadAllText(path);
            foreach (var needle in needles)
                source.Should().Contain(needle, because: $"{file} should contain {needle}");
        }
    }

    [Fact]
    public void Pages_do_not_promise_saved_audio_or_call_family_sharing_unbuilt()
    {
        // Interview audio is transcribed and discarded; only audio files people import are kept. Change this only together with interview audio storage.
        var pages = Directory.GetFiles(Path.Combine(WebContentRoot.Find(), "Components", "Pages"), "*.razor");
        foreach (var page in pages)
        {
            var source = string.Join(' ', File.ReadAllText(page).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            foreach (var phrase in new[] { "keep recordings", "keeps recordings", "keeps the recording", "listen later", "listened to later", "listen to later", "hear the stories later", "Sharing with family is coming soon" })
                source.Should().NotContain(phrase, because: Path.GetFileName(page));
        }
    }

    [Fact]
    public void MainLayout_Uses_Marketing_Chrome_For_Public_Pages()
    {
        var path = Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor");
        var source = File.ReadAllText(path);
        source.Should().Contain("IsMarketingPage");
        source.Should().Contain("/about");
        source.Should().Contain("/pricing");
        source.Should().Contain("/help");
        source.Should().Contain("/contact");
        source.Should().Contain("/demo");
        source.Should().Contain("Try demo");
        source.Should().Contain("href=\"/contact\">Contact</a>");
    }

    [Fact]
    public void Landing_chrome_and_footer_use_solid_light_links_over_dark_scrims()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain(".shell.landing .landing-chrome");
        css.Should().Contain("rgba(8, 18, 20, 0.78)");
        css.Should().Contain(".shell.landing .site-footer--landing a");
        css.Should().NotContain("site-footer--landing a {\n    color: rgba(244, 247, 249, 0.82)");
        var footerLink = css.IndexOf(".shell.landing .site-footer--landing a {", StringComparison.Ordinal);
        footerLink.Should().BeGreaterThan(0);
        var rule = css[footerLink..(css.IndexOf('}', footerLink) + 1)];
        rule.Should().Contain("color: #f4f7f9");
    }

    [Fact]
    public void Landing_hero_does_not_duplicate_brand_as_kicker()
    {
        var home = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Home.razor"));
        home.Should().NotContain("landing-kicker");
        home.Should().Contain("landing-hero");
        home.Should().Contain("<h1>@Brand.Name</h1>");
    }

    [Fact]
    public void Landing_mobile_nav_keeps_sign_in_and_cta_only()
    {
        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));
        layout.Should().Contain("landing-nav__secondary");
        layout.Should().Contain("landing-nav__cta");
        layout.Should().Contain("href=\"/login\">Sign in</a>");
        layout.Should().Contain("href=\"/register\">Start free</a>");

        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain(".landing-nav__secondary");
        css.Should().Contain("display: none !important");
        css.Should().Contain("flex-wrap: nowrap");
        // Phone landscape (~844×390) is wider than 720px; keep the same compact header (#66).
        css.Should().Contain("(max-width: 900px) and (max-height: 500px)");
        css.Should().Contain("@media (max-width: 720px), (max-width: 900px) and (max-height: 500px)");
        // Unclosed rules previously nested/swallowed the mobile hide (#45 QA reopen).
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }

    [Fact]
    public void Non_hero_marketing_chrome_is_static_not_absolute_scrim()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        // Help/About/Pricing/Demo must not sit under the absolute hero scrim (#48 reopen).
        css.Should().Contain(".shell.landing:not(:has(.landing-hero)) .landing-chrome");
        css.Should().Contain("position: relative");
        var idx = css.IndexOf(".shell.landing:not(:has(.landing-hero)) .landing-chrome {", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var rule = css[idx..(css.IndexOf('}', idx) + 1)];
        rule.Should().Contain("position: relative");
        rule.Should().NotContain("position: absolute");
        css.Should().Contain(".shell.landing:not(:has(.landing-hero)) .site-footer--landing");
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }

    [Fact]
    public void Legal_copy_body_and_muted_use_readable_ink_on_surface()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain(".legal-copy");
        css.Should().Contain(".legal-copy .muted");
        var bodyIdx = css.IndexOf(".legal-copy p {", StringComparison.Ordinal);
        bodyIdx.Should().BeGreaterThan(0);
        var bodyRule = css[bodyIdx..(css.IndexOf('}', bodyIdx) + 1)];
        bodyRule.Should().Contain("color: var(--ink)");

        var mutedIdx = css.IndexOf(".legal-copy .muted {", StringComparison.Ordinal);
        mutedIdx.Should().BeGreaterThan(0);
        var mutedRule = css[mutedIdx..(css.IndexOf('}', mutedIdx) + 1)];
        mutedRule.Should().Contain("color: #3d4751");

        // Auth/app footer Privacy + Terms links stay ink (not washed muted) on light bars.
        var footerIdx = css.IndexOf(".site-footer a {", StringComparison.Ordinal);
        footerIdx.Should().BeGreaterThan(0);
        var footerRule = css[footerIdx..(css.IndexOf('}', footerIdx) + 1)];
        footerRule.Should().Contain("color: var(--ink)");
    }


    [Fact]
    public void Landing_mobile_brand_wordmark_wraps_without_ellipsis()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain(".landing-chrome .brand");
        var idx = css.IndexOf(".landing-chrome .brand {", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var rule = css[idx..(css.IndexOf('}', idx) + 1)];
        // Guest landing + About share this chrome; Campfire must stay intact (#33).
        rule.Should().Contain("white-space: normal");
        rule.Should().Contain("overflow-wrap: normal");
        rule.Should().NotContain("text-overflow: ellipsis");
        rule.Should().NotContain("white-space: nowrap");
        rule.Should().NotContain("overflow-wrap: anywhere");
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }

    [Fact]
    public void Guest_marketing_fold_footer_and_contact_paths()
    {
        var root = WebContentRoot.Find();
        var privacy = File.ReadAllText(Path.Combine(root, "Components", "Pages", "Privacy.razor"));
        privacy.Should().Contain("href=\"/contact\"");
        privacy.Should().Contain("href=\"/help\"");
        privacy.Should().NotContain("use the contact path on your hosting organization");
        // Search and other AI features follow the main provider, which can be a cloud one.
        privacy.Should().NotContain("stay local");
        privacy.Should().Contain("This can be an outside service even when");

        var contact = File.ReadAllText(Path.Combine(root, "Components", "Pages", "Contact.razor"));
        contact.Should().Contain("@page \"/contact\"");
        contact.Should().Contain("site administrator");

        var register = File.ReadAllText(Path.Combine(root, "Components", "Pages", "Register.razor"));
        // Email + phone share a row so Create account stays nearer the fold (#68).
        var emailIdx = register.IndexOf("autocomplete=\"email\"", StringComparison.Ordinal);
        var phoneIdx = register.IndexOf("autocomplete=\"tel\"", StringComparison.Ordinal);
        emailIdx.Should().BeGreaterThan(0);
        phoneIdx.Should().BeGreaterThan(emailIdx);
        register[Math.Max(0, emailIdx - 160)..phoneIdx].Should().Contain("class=\"grid two\"");

        var layout = File.ReadAllText(Path.Combine(root, "Components", "Layout", "MainLayout.razor"));
        layout.Should().Contain("PathIs(\"/contact\")");
        layout.Should().Contain("href=\"/contact\">Contact</a>");

        var css = File.ReadAllText(Path.Combine(root, "wwwroot", "app.css"));
        css.Should().Contain(".shell.landing:has(.landing-hero) .stage");
        css.Should().Contain("padding-bottom: 4.25rem");
        css.Should().Contain("Keep the Create account submit visible");
        css.Should().Contain("@media (max-height: 900px)");
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }

    [Fact]
    public void Explore_aliases_to_in_app_search_not_public_demo()
    {
        var explore = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Explore.razor"));
        explore.Should().Contain("@page \"/explore\"");
        explore.Should().Contain("NavigateTo(\"/search\"");
        explore.Should().NotContain("NavigateTo(\"/demo\"");
        explore.Should().Contain("OnAfterRender");
    }
    /// <summary>
    /// #68 QA 12-09: at 390px the guest footer links (About · Pricing · Help · Contact · Privacy · Terms)
    /// ran edge to edge. The row was a non-wrapping flex box, so it overflowed on both sides.
    /// </summary>
    [Fact]
    public void Guest_footer_wraps_and_keeps_side_padding_on_phones()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var baseIdx = css.IndexOf("\n.site-footer {", StringComparison.Ordinal);
        baseIdx.Should().BeGreaterThan(0);
        var baseRule = css[baseIdx..(css.IndexOf('}', baseIdx) + 1)];
        baseRule.Should().Contain("display: flex");
        baseRule.Should().Contain("flex-wrap: wrap");
        baseRule.Should().Contain("padding: 0.85rem 1.25rem 1.15rem");

        var mediaIdx = css.IndexOf("@media (max-width: 560px) {", baseIdx, StringComparison.Ordinal);
        mediaIdx.Should().BeGreaterThan(baseIdx);
        var media = css[mediaIdx..(css.IndexOf("\n}\n", mediaIdx, StringComparison.Ordinal) + 3)];
        media.Should().Contain("padding-left: max(1.25rem");
        media.Should().Contain("padding-right: max(1.25rem");
        media.Should().Contain("> span[aria-hidden=\"true\"]");
        media.Should().Contain("display: none");
        media.Should().Contain("min-height: 2.25rem");
        (css.Count('{') - css.Count('}')).Should().Be(0);

        // Same footer markup carries all six guest links, with separators the phone rule hides.
        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));
        var footerIdx = layout.IndexOf("site-footer site-footer--landing", StringComparison.Ordinal);
        var footer = layout[footerIdx..layout.IndexOf("</footer>", footerIdx, StringComparison.Ordinal)];
        foreach (var href in new[] { "/about", "/pricing", "/help", "/contact", "/privacy", "/terms" })
            footer.Should().Contain($"href=\"{href}\"");
        footer.Split("aria-hidden=\"true\"").Length.Should().Be(6, "five separators between six links");
    }
}
