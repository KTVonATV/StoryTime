using FluentAssertions;

namespace StoryTime.Web.Tests;

public class MobileNavMarkupTests
{

    /// <summary>
    /// First plain <c>@media (max-width: 900px) { ... }</c> that contains <paramref name="mustContain"/>.
    /// Skips earlier page-local ≤900px blocks (e.g. typed interview HUD from #27) and compound
    /// queries like <c>max-width: 900px and max-height: 500px</c> (#66 landscape).
    /// </summary>
    private static string MobileShellMaxWidth900Block(string css, string mustContain = "mobile-nav-panel")
    {
        const string marker = "@media (max-width: 900px)";
        var searchFrom = 0;
        while (true)
        {
            var mediaIdx = css.IndexOf(marker, searchFrom, StringComparison.Ordinal);
            mediaIdx.Should().BeGreaterThanOrEqualTo(0,
                $"expected a {marker} block containing {mustContain}");

            var i = mediaIdx + marker.Length;
            while (i < css.Length && char.IsWhiteSpace(css[i]))
            {
                i++;
            }

            // Compound queries (`and (max-height: …)`) are not the mobile shell block.
            if (i >= css.Length || css[i] != '{')
            {
                searchFrom = mediaIdx + marker.Length;
                continue;
            }

            var nextMedia = css.IndexOf("@media", mediaIdx + 10, StringComparison.Ordinal);
            var block = nextMedia > mediaIdx ? css[mediaIdx..nextMedia] : css[mediaIdx..];
            if (block.Contains(mustContain, StringComparison.Ordinal))
            {
                return block;
            }

            searchFrom = mediaIdx + marker.Length;
        }

        throw new InvalidOperationException($"no {marker} block contained {mustContain}");
    }

    [Fact]
    public void MainLayout_has_mobile_drawer_and_bottom_nav()
    {
        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));
        layout.Should().NotContain("mobile-nav-toggle");
        layout.Should().Contain("mobile-nav-panel");
        layout.Should().Contain("mobile-nav-backdrop");
        layout.Should().Contain("mobile-bottom-nav");
        layout.Should().Contain("mobile-bottom-nav__record");
        layout.Should().Contain("aria-controls=\"app-primary-nav\"");
        layout.Should().Contain("aria-label=\"Primary\"");
        layout.Should().Contain("shell @(_mobileNavOpen ? \"shell--nav-open\" : null)\"");
        layout.Should().NotContain("@onkeydown");
        layout.Should().Contain("storytimeBindMobileNavEscape");
        layout.Should().Contain("CloseMobileNavFromEscape");
        layout.Should().Contain("EnsureMobileNavEscapeAsync");
        var app = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "App.razor"));
        app.Should().Contain("storytimeBindMobileNavEscape");
        app.Should().Contain("CloseMobileNavFromEscape");
        layout.Should().Contain("if (!_mobileNavOpen) return;");
        layout.Should().Contain("ToggleMobileNav");
        layout.Should().Contain("@(_mobileNavOpen ? \"Close\" : \"More\")");
        layout.Should().NotContain(">Menu</span>");
        layout.Should().Contain("shell--nav-open");
    }

    [Fact]
    public void Admin_is_tucked_under_Account_not_a_loose_chip()
    {
        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));
        var accountIdx = layout.IndexOf("nav-group__label\">Account<", StringComparison.Ordinal);
        accountIdx.Should().BeGreaterThan(0);
        var adminIdx = layout.IndexOf("href=\"/admin\"", accountIdx, StringComparison.Ordinal);
        adminIdx.Should().BeGreaterThan(accountIdx);
        layout.Should().Contain("<p class=\"nav-group__label\">Account</p>");
        layout.Should().Contain("href=\"/admin\" class=\"@NavClass(IsAdmin)\">Admin</a>");
        var footIdx = layout.IndexOf("class=\"rail-foot\"", StringComparison.Ordinal);
        footIdx.Should().BeGreaterThan(0);
        layout[footIdx..].Should().NotContain("href=\"/admin\"");
    }

    [Fact]
    public void Mobile_css_drops_horizontal_scroll_strip()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var block = MobileShellMaxWidth900Block(css);
        block.Should().Contain("mobile-bottom-nav");
        block.Should().Contain("mobile-nav-panel");
        block.Should().Contain("shell--nav-open");
        block.Should().NotContain("overflow-x: auto");
        block.Should().NotContain("flex-wrap: nowrap");
        // Header Menu toggle removed (#40); drawer opens from bottom More only.
        block.Should().NotContain(".mobile-nav-toggle {");
        css.Should().Contain("min-height: 44px");
    }

    [Fact]
    public void Mobile_rail_does_not_use_backdrop_filter_so_drawer_can_fix_to_viewport()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var block = MobileShellMaxWidth900Block(css);

        static string StripCssComments(string s)
        {
            while (true)
            {
                var start = s.IndexOf("/*", StringComparison.Ordinal);
                if (start < 0) return s;
                var end = s.IndexOf("*/", start + 2, StringComparison.Ordinal);
                if (end < 0) return s;
                s = s.Remove(start, end + 2 - start);
            }
        }

        var railIdx = block.IndexOf("\n    .rail {", StringComparison.Ordinal);
        railIdx.Should().BeGreaterThanOrEqualTo(0);
        var railEnd = block.IndexOf('}', railIdx);
        var railRule = StripCssComments(block[railIdx..(railEnd + 1)]);
        railRule.Should().NotContain("backdrop-filter");

        block.Should().Contain(".rail-head");
        var headIdx = block.IndexOf("\n    .rail-head {", StringComparison.Ordinal);
        headIdx.Should().BeGreaterThanOrEqualTo(0);
        var headEnd = block.IndexOf('}', headIdx);
        var headRule = StripCssComments(block[headIdx..(headEnd + 1)]);
        headRule.Should().Contain("backdrop-filter");
    }

    [Fact]
    public void Mobile_sticky_header_uses_compact_brand_and_archive_chip()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var block = MobileShellMaxWidth900Block(css);
        block.Should().Contain(".rail-brand .brand");
        block.Should().Contain("font-size: 1.05rem");
        block.Should().Contain(".rail-archive .muted");
        var mutedIdx = block.IndexOf(".rail-archive .muted", StringComparison.Ordinal);
        mutedIdx.Should().BeGreaterThan(0);
        var mutedRule = block[mutedIdx..(block.IndexOf('}', mutedIdx) + 1)];
        mutedRule.Should().Contain("display: none");
    }

    [Fact]
    public void Bottom_nav_keeps_record_one_tap_away()
    {
        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));
        layout.Should().Contain("class=\"mobile-bottom-nav__record");
        layout.Should().Contain("href=\"/interview?start=true\" class=\"mobile-bottom-nav__record");
        layout.Should().Contain("href=\"/life-graph\"");
        layout.Should().Contain("href=\"/memories\"");
        layout.Should().Contain("href=\"/library\"");
        layout.Should().Contain("href=\"/settings\"");
    }

    [Fact]
    public void Mobile_drawer_clips_overflow_and_stacks_above_backdrop()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var block = MobileShellMaxWidth900Block(css);

        // Closed off-canvas panel must not widen the mobile scrollport (#36).
        var shellIdx = block.IndexOf(".shell:not(.landing):not(.auth) {", StringComparison.Ordinal);
        shellIdx.Should().BeGreaterThan(0);
        var shellRule = block[shellIdx..(block.IndexOf('}', shellIdx) + 1)];
        shellRule.Should().Contain("overflow-x: clip");

        // Sticky .rail creates a stacking context; while open it must sit above the backdrop
        // so drawer links / Sign out are tappable (#36). Compatible with !45 overlay fix.
        block.Should().Contain(".shell--nav-open .rail");
        var railOpenIdx = block.IndexOf(".shell--nav-open .rail {", StringComparison.Ordinal);
        railOpenIdx.Should().BeGreaterThan(0);
        var railOpenRule = block[railOpenIdx..(block.IndexOf('}', railOpenIdx) + 1)];
        railOpenRule.Should().Contain("z-index: 50");

        var backdropIdx = block.IndexOf(".mobile-nav-backdrop {", StringComparison.Ordinal);
        backdropIdx.Should().BeGreaterThan(0);
        var backdropRule = block[backdropIdx..(block.IndexOf('}', backdropIdx) + 1)];
        backdropRule.Should().Contain("z-index: 45");

        var panelIdx = block.IndexOf(".mobile-nav-panel {", StringComparison.Ordinal);
        panelIdx.Should().BeGreaterThan(0);
        var panelRule = block[panelIdx..(block.IndexOf('}', panelIdx) + 1)];
        panelRule.Should().Contain("pointer-events: none");
        panelRule.Should().Contain("position: fixed");

        var panelOpenIdx = block.IndexOf(".shell--nav-open .mobile-nav-panel {", StringComparison.Ordinal);
        panelOpenIdx.Should().BeGreaterThan(0);
        var panelOpenRule = block[panelOpenIdx..(block.IndexOf('}', panelOpenIdx) + 1)];
        panelOpenRule.Should().Contain("pointer-events: auto");

        block.Should().Contain(".shell--nav-open .mobile-bottom-nav");
        block.Should().Contain("overflow: hidden");
    }

    [Fact]
    public void Brand_wordmark_does_not_use_overflow_wrap_anywhere()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var brandIdx = css.IndexOf(".brand {", StringComparison.Ordinal);
        brandIdx.Should().BeGreaterThan(0);
        var brandRule = css[brandIdx..(css.IndexOf('}', brandIdx) + 1)];
        brandRule.Should().NotContain("overflow-wrap: anywhere");
        brandRule.Should().Contain("overflow-wrap: normal");
    }


    [Fact]
    public void Drawer_closes_on_destination_navigation()
    {
        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));

        // Panel click closes so Settings/Archive/Record/etc. dismiss the drawer immediately (#36).
        layout.Should().Contain("mobile-nav-panel\" id=\"app-primary-nav\" @onclick=\"CloseMobileNav\"");
        layout.Should().Contain("href=\"/settings\"");
        layout.Should().Contain("href=\"/memories\"");

        // Bottom-nav destinations also dismiss an open drawer.
        layout.Should().Contain("BottomNavClass(IsMemories)\" @onclick=\"CloseMobileNav\">Archive</a>");
        layout.Should().Contain("BottomNavClass(IsHome)\" @onclick=\"CloseMobileNav\">Home</a>");
        layout.Should().Contain("mobile-bottom-nav__record @BottomNavClass(IsCapture)\" @onclick=\"CloseMobileNav\"");

        // LocationChanged must clear open state on the circuit sync context (not a raw StateHasChanged).
        layout.Should().Contain("Nav.LocationChanged += OnLocationChanged");
        var locIdx = layout.IndexOf("private void OnLocationChanged", StringComparison.Ordinal);
        locIdx.Should().BeGreaterThan(0);
        var locEnd = layout.IndexOf("public void Dispose", locIdx, StringComparison.Ordinal);
        var locBlock = layout[locIdx..locEnd];
        locBlock.Should().Contain("_mobileNavOpen = false");
        locBlock.Should().Contain("InvokeAsync(StateHasChanged)");
        locBlock.Should().NotContain("StateHasChanged();");

        // Do not regress backdrop / Sign out / More toggle close paths.
        layout.Should().Contain("mobile-nav-backdrop\" aria-label=\"Close menu\" @onclick=\"CloseMobileNav\"");
        layout.Should().Contain("@onclick=\"SignOut\">Sign out</button>");
        layout.Should().Contain("@onclick=\"ToggleMobileNav\">@(_mobileNavOpen ? \"Close\" : \"More\")</button>");
    }


    [Fact]
    public void Phone_landscape_compacts_chrome_and_clears_drawer_above_bottom_nav()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var marker = "@media (max-width: 900px) and (max-height: 500px)";
        var idx = css.IndexOf(marker, StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        // Prefer the app-chrome landscape block (after the ≤900 mobile shell), not only the landing comma-list.
        var appBlockIdx = css.IndexOf("Phone landscape / short mobile viewports", StringComparison.Ordinal);
        appBlockIdx.Should().BeGreaterThan(0);
        var blockStart = css.IndexOf("@media (max-width: 900px) and (max-height: 500px)", appBlockIdx, StringComparison.Ordinal);
        blockStart.Should().BeGreaterThan(appBlockIdx);
        var nextMedia = css.IndexOf("\n@media", blockStart + 10, StringComparison.Ordinal);
        var block = nextMedia > blockStart ? css[blockStart..nextMedia] : css[blockStart..];

        block.Should().Contain(".rail-archive");
        var archiveIdx = block.IndexOf(".rail-archive {", StringComparison.Ordinal);
        archiveIdx.Should().BeGreaterThan(0);
        var archiveRule = block[archiveIdx..(block.IndexOf('}', archiveIdx) + 1)];
        archiveRule.Should().Contain("display: none");

        var panelIdx = block.IndexOf(".mobile-nav-panel {", StringComparison.Ordinal);
        panelIdx.Should().BeGreaterThan(0);
        var panelRule = block[panelIdx..(block.IndexOf('}', panelIdx) + 1)];
        panelRule.Should().Contain("bottom: calc(3.35rem");
        panelRule.Should().Contain("overscroll-behavior: contain");

        block.Should().Contain(".mobile-bottom-nav");
        // #122: landscape nav items keep the shared 44px target instead of shrinking to 40px.
        block.Should().Contain("min-height: var(--target-min);").And.NotContain("min-height: 40px");
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }


    /// <summary>
    /// #66 QA 12-09 nit: the More/Close tab was larger than the other bottom tabs. Elder mode's
    /// blanket <c>html.elder-mode button { font-size: 1.05em }</c> out-ranks
    /// <c>.mobile-bottom-nav button</c> and only More/Close is a &lt;button&gt; (the rest are links).
    /// </summary>
    [Fact]
    public void Bottom_tabs_keep_one_font_size_and_weight_in_elder_mode()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var layout = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Layout", "MainLayout.razor"));

        // More/Close is a <button> sharing the tab item class with the link tabs.
        layout.Should().Contain("@BottomMoreClass()");
        layout.Should().Contain("mobile-bottom-nav__item mobile-bottom-nav__more");

        var elderBlanket = css.IndexOf("html.elder-mode button {", StringComparison.Ordinal);
        elderBlanket.Should().BeGreaterThan(0);
        var note = css.IndexOf("#66 QA 12-09", elderBlanket, StringComparison.Ordinal);
        note.Should().BeGreaterThan(elderBlanket, "the tab override must come after the elder-mode blanket rule");

        var phone = MediaBlock(css, note, "@media (max-width: 900px) {");
        phone.Should().Contain("html.elder-mode .mobile-bottom-nav button");
        phone.Should().Contain("html.elder-mode .mobile-bottom-nav a");
        phone.Should().Contain("font-size: 0.72rem");
        phone.Should().Contain("font-weight: 600");
        phone.Should().Contain(":not(.mobile-bottom-nav__record)");

        var landscape = MediaBlock(css, note, "@media (max-width: 900px) and (max-height: 500px) {");
        landscape.Should().Contain("html.elder-mode .mobile-bottom-nav button");
        landscape.Should().Contain("font-size: 0.68rem");
        landscape.IndexOf("font-size: 0.68rem", StringComparison.Ordinal).Should().BeGreaterThan(0);
        css.IndexOf("@media (max-width: 900px) and (max-height: 500px) {", note, StringComparison.Ordinal)
            .Should().BeGreaterThan(css.IndexOf("@media (max-width: 900px) {", note, StringComparison.Ordinal),
                "landscape size must follow the phone size so it wins at equal specificity");
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }

    static string MediaBlock(string css, int from, string head)
    {
        var start = css.IndexOf(head, from, StringComparison.Ordinal);
        start.Should().BeGreaterThan(0, head);
        var depth = 0;
        for (var i = css.IndexOf('{', start); i < css.Length; i++)
        {
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return css[start..(i + 1)];
        }
        throw new InvalidOperationException("Unbalanced CSS");
    }
}
