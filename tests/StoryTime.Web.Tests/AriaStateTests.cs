using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Layout;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #117: boolean ARIA attributes must render "true"/"false" (Blazor renders a bool as present/absent),
/// toggle and filter groups expose their selection with aria-pressed / aria-selected, the Interview
/// preference toggles keep a stable name, and the current rail / bottom-nav item carries aria-current="page".
/// </summary>
public class AriaStateTests : BunitContext
{
    public AriaStateTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        Services.AddScoped<SiteBrandState>();
        Services.AddHttpContextAccessor();
        Services.AddSingleton(new Microsoft.AspNetCore.Components.Infrastructure.ComponentStatePersistenceManager(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Microsoft.AspNetCore.Components.Infrastructure.ComponentStatePersistenceManager>.Instance).State);
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new NotFoundHandler()) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
        SetRendererInfo(new RendererInfo("Server", true));
    }

    sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static void Set(object page, string field, object? value) =>
        page.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    static void Rerender(object component) =>
        typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null);

    void SignIn()
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
    }

    static string Page(string name) =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", name));

    // ---------- helper ----------

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void AriaBool_renders_the_string_form(bool value, string expected) =>
        AriaBool.Of(value).Should().Be(expected);

    [Fact]
    public void CurrentPage_is_page_or_omitted()
    {
        AriaBool.CurrentPage(true).Should().Be("page");
        AriaBool.CurrentPage(false).Should().BeNull();
    }

    // ---------- lint ----------

    static readonly Regex BoolAria = new(
        @"aria-(?:pressed|selected|checked|expanded|busy)\s*=\s*(?:""(.*?)""(?=\s*/?>|\s+[@a-zA-Z_][-\w:.]*\s*=|$)|([^\s>]+))",
        RegexOptions.IgnoreCase);

    /// <summary>Allowed values: literal true/false, the AriaBool helper, or a ternary that yields "true"/"false".</summary>
    static bool IsStringValued(string value)
    {
        if (value is "true" or "false") return true;
        if (value.StartsWith("@AriaBool.Of(", StringComparison.Ordinal)) return true;
        return value.StartsWith("@(", StringComparison.Ordinal)
            && value.Contains('?')
            && value.Contains("\"true\"", StringComparison.Ordinal)
            && value.Contains("\"false\"", StringComparison.Ordinal);
    }

    public static IEnumerable<string> FindBoolBindings(string markup) =>
        BoolAria.Matches(markup)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .Where(v => !IsStringValued(v));

    [Fact]
    public void Lint_rejects_bool_bound_aria_attributes()
    {
        // The patterns the audit found (and variants Blazor would also bind as bool).
        FindBoolBindings("<button aria-pressed=\"@elderMode\">").Should().ContainSingle();
        FindBoolBindings("<button aria-selected=\"@(scope == tab.Id)\">").Should().ContainSingle();
        FindBoolBindings("<main aria-busy=\"@ShowPaneSkeleton\">").Should().ContainSingle();
        FindBoolBindings("<button aria-expanded=\"@_open\">").Should().ContainSingle();
        FindBoolBindings("<button aria-pressed=@flag>").Should().ContainSingle();
        FindBoolBindings("<button aria-pressed=\"\">").Should().ContainSingle();
        // Accepted forms.
        FindBoolBindings("<button aria-pressed=\"@AriaBool.Of(elderMode)\">").Should().BeEmpty();
        FindBoolBindings("<button aria-expanded=\"@(_open ? \"true\" : \"false\")\">").Should().BeEmpty();
        FindBoolBindings("<div aria-busy=\"true\">").Should().BeEmpty();
    }

    [Fact]
    public void No_component_binds_a_bool_to_a_boolean_aria_attribute()
    {
        var web = WebContentRoot.Find();
        var files = Directory.GetFiles(Path.Combine(web, "Components"), "*.razor", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(web, "wwwroot"), "*.html"))
            .ToList();
        files.Should().NotBeEmpty();
        var offenders = files
            .SelectMany(f => FindBoolBindings(File.ReadAllText(f)).Select(v => $"{Path.GetRelativePath(web, f)}: {v}"))
            .ToList();
        offenders.Should().BeEmpty("boolean ARIA attributes must be \"true\"/\"false\" strings (use AriaBool.Of)");
    }

    // ---------- Interview toggles ----------

    IRenderedComponent<Interview> RenderLiveInterview(bool elder, bool captions, bool readAloud)
    {
        SignIn();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "micSessionLive", true);
            Set(cut.Instance, "elderMode", elder);
            Set(cut.Instance, "captionsEnabled", captions);
            Set(cut.Instance, "readAloudEnabled", readAloud);
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Photo: Cottage", "Active", "Seed", false, null, null, null,
            [
                new ConversationTurnDto(1, "assistant", "Tell me about this picture.", DateTimeOffset.UtcNow),
                new ConversationTurnDto(2, "user", "Our cottage by the lake.", DateTimeOffset.UtcNow),
            ]));
            Rerender(cut.Instance);
        }).GetAwaiter().GetResult();
        return cut;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Interview_live_toggles_keep_a_stable_name_and_report_pressed_as_a_string(bool on)
    {
        var cut = RenderLiveInterview(on, on, on);
        var buttons = cut.FindAll(".interview-live-prefs > button");
        buttons.Select(b => b.TextContent.Trim()).Should().Equal("Elder mode", "Captions", "Read aloud");
        buttons.Select(b => b.GetAttribute("aria-pressed")).Should().AllBe(on ? "true" : "false");
    }

    [Fact]
    public void Interview_captions_toggle_flips_aria_pressed()
    {
        var cut = RenderLiveInterview(false, true, false);
        cut.FindAll(".interview-live-prefs > button").Single(b => b.TextContent.Trim() == "Captions")
            .GetAttribute("aria-pressed").Should().Be("true");
        cut.InvokeAsync(() => { Set(cut.Instance, "captionsEnabled", false); Rerender(cut.Instance); }).GetAwaiter().GetResult();
        cut.FindAll(".interview-live-prefs > button").Single(b => b.TextContent.Trim() == "Captions")
            .GetAttribute("aria-pressed").Should().Be("false");
    }

    [Fact]
    public void Interview_capture_preferences_use_string_aria_pressed_and_stable_names()
    {
        SignIn();
        var cut = Render<Interview>();
        var prefs = cut.FindAll(".interview-capture-prefs > button");
        prefs.Should().HaveCount(3);
        prefs.Select(b => b.TextContent.Trim()).Should().Equal("Elder mode", "Captions", "Read aloud");
        // Defaults: Elder off, Captions and Read aloud on.
        prefs.Select(b => b.GetAttribute("aria-pressed")).Should().Equal("false", "true", "true");
    }

    [Fact]
    public void Typed_reply_composer_and_main_report_aria_busy_as_strings()
    {
        var cut = RenderLiveInterview(false, false, false);
        cut.Find("#interview-type-composer").GetAttribute("aria-busy").Should().Be("false");

        var layout = RenderLayout("/");
        layout.Find("main.stage").GetAttribute("aria-busy").Should().BeOneOf("true", "false");
    }

    // ---------- Search / filter groups ----------

    [Fact]
    public void Search_scope_tabs_and_chips_expose_their_selection()
    {
        SignIn();
        var cut = Render<Search>();
        var tabs = cut.FindAll(".search-scopes [role=tab]");
        tabs.Should().NotBeEmpty();
        tabs.Select(t => t.GetAttribute("aria-selected")).Should().OnlyContain(v => v == "true" || v == "false");
        tabs.Count(t => t.GetAttribute("aria-selected") == "true").Should().Be(1);

        var groups = cut.FindAll(".search-facets");
        groups.Should().NotBeEmpty();
        foreach (var g in groups)
        {
            g.GetAttribute("role").Should().Be("group");
            var chips = g.QuerySelectorAll("button.search-chip");
            chips.Should().NotBeEmpty();
            chips.Select(c => c.GetAttribute("aria-pressed")).Should().OnlyContain(v => v == "true" || v == "false");
            chips.Count(c => c.GetAttribute("aria-pressed") == "true").Should().Be(1);
            chips.Where(c => c.ClassList.Contains("active")).Should()
                .OnlyContain(c => c.GetAttribute("aria-pressed") == "true");
        }
    }

    [Theory]
    [InlineData("Memoir.razor", 3, "role=\"group\" aria-label=\"Scope\"")]
    [InlineData("Home.razor", 3, "role=\"group\" aria-label=\"Feed filter\"")]
    [InlineData("Memories.razor", 2, "role=\"group\" aria-label=\"Layout\"")]
    [InlineData("History.razor", 5, "role=\"group\" aria-label=\"History filter\"")]
    public void Filter_groups_expose_their_selection_with_aria_pressed(string page, int count, string group)
    {
        var src = Page(page);
        Regex.Matches(src, "aria-pressed=\"@AriaBool\\.Of\\(").Count.Should().Be(count);
        src.Should().Contain(group);
    }

    // ---------- Navigation current page ----------

    IRenderedComponent<MainLayout> RenderLayout(string path)
    {
        SignIn();
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        return Render<MainLayout>(ps => ps.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "body"))));
    }

    [Theory]
    [InlineData("/", "Home", "Home")]
    [InlineData("/memories", "Archive", "Archive")]
    [InlineData("/memories/123", "Archive", "Archive")]
    [InlineData("/interview", "Record with Aria", "Record")]
    [InlineData("/history", "Life Graph", "Life")]
    [InlineData("/media", "Library", "More")]
    [InlineData("/memoir", "Memoir", "More")]
    [InlineData("/settings", "Settings", "More")]
    [InlineData("/families", "Families", "More")]
    [InlineData("/search", "Search", "More")]
    public void Each_nav_has_exactly_one_aria_current_page(string path, string railLabel, string bottomLabel)
    {
        var cut = RenderLayout(path);

        var rail = cut.FindAll("nav.rail-nav [aria-current]");
        rail.Should().ContainSingle($"rail on {path}");
        rail[0].GetAttribute("aria-current").Should().Be("page");
        rail[0].TextContent.Trim().Should().Be(railLabel);

        var bottom = cut.FindAll("nav.mobile-bottom-nav [aria-current]");
        bottom.Should().ContainSingle($"bottom nav on {path}");
        bottom[0].GetAttribute("aria-current").Should().Be("page");
        bottom[0].TextContent.Trim().Should().Be(bottomLabel);
    }

    [Fact]
    public void Opening_the_drawer_does_not_move_aria_current_to_More()
    {
        var cut = RenderLayout("/");
        cut.Find("button.mobile-bottom-nav__more").Click();
        cut.Find("button.mobile-bottom-nav__more").GetAttribute("aria-expanded").Should().Be("true");
        var bottom = cut.FindAll("nav.mobile-bottom-nav [aria-current]");
        bottom.Should().ContainSingle();
        bottom[0].TextContent.Trim().Should().Be("Home");
    }

    [Fact]
    public void Signed_out_nav_has_no_aria_current()
    {
        var cut = Render<MainLayout>(ps => ps.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "body"))));
        cut.FindAll("[aria-current]").Should().BeEmpty();
    }

    // ---------- non-color cue ----------

    [Fact]
    public void Selected_states_have_a_non_color_cue()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var start = css.IndexOf("/* For #117:", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var block = css[start..css.IndexOf("/* For #171 follow-up", start, StringComparison.Ordinal)];
        block.Should().Contain(".filter-row .btn.secondary.is-active::before");
        block.Should().Contain(".feed-tabs button.active::before");
        block.Should().Contain(".search-chip.active::before");
        block.Should().Contain("content: \"\\2713 \\00a0\";");
        block.Should().Contain("text-decoration: underline;");
        block.Should().Contain("[aria-pressed=\"true\"]");
        block.Should().Contain("[aria-current=\"page\"]");
        // #171's last two 359px blocks stay the last blocks in app.css.
        var blocks = Regex.Matches(css, @"@media \(max-width: 359px\)[^{]*\{");
        blocks.Should().HaveCountGreaterThanOrEqualTo(2);
        blocks[^2].Index.Should().BeGreaterThan(start);
    }
}
