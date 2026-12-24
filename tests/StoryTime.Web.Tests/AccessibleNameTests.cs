using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #123: accessible names must match the visible label, labelled clusters of controls need a role
/// that allows aria-label, and symbol-only buttons (the /memories revoke "×") need a descriptive name.
/// </summary>
public class AccessibleNameTests : BunitContext
{
    static readonly Guid ArchiveId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000123");
    static readonly Guid StoryA = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    static readonly Guid StoryB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    static readonly Guid StoryGone = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000003");
    static readonly Guid FamilyK = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    static readonly Guid FamilyR = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    static readonly Guid FamilyUnknown = Guid.Parse("cccccccc-0000-0000-0000-000000000009");

    sealed class Handler : HttpMessageHandler
    {
        static StoryShareDto Share(Guid story, Guid family, string? snapshot = null) =>
            new(Guid.NewGuid(), ArchiveId, "Memory", story, family, "u", DateTimeOffset.UtcNow, snapshot, null);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            object? body = null;
            if (path == $"/api/archives/{ArchiveId}/memories")
                body = new[]
                {
                    new MemoryDto(StoryA, "Summer at the lake", "…", null, null, DateTimeOffset.UtcNow),
                    new MemoryDto(StoryB, "Grandpa’s truck", "…", null, null, DateTimeOffset.UtcNow),
                };
            else if (path == $"/api/archives/{ArchiveId}/shares")
                body = new[]
                {
                    Share(StoryA, FamilyK),
                    Share(StoryA, FamilyR),
                    Share(StoryB, FamilyUnknown),
                    Share(StoryGone, FamilyK, "Old snapshot title"),
                };
            else if (path == "/api/families")
                body = new[]
                {
                    new FamilyDto(FamilyK, "Koster Family", "Owner", "Active", 3, Guid.NewGuid()),
                    new FamilyDto(FamilyR, "Rivera Family", "Owner", "Active", 2, Guid.NewGuid()),
                };
            if (body is null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body, body.GetType()) });
        }
    }

    public AccessibleNameTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped<SiteBrandState>();
        Services.AddScoped<BrowserTimeZone>();
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new Handler()) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
    }

    void SignIn() => Services.GetRequiredService<AuthState>()
        .SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", ArchiveId, Roles: ["User"])).GetAwaiter().GetResult();

    static string Page(string name) =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", name));

    static string Norm(string t) =>
        string.Join(' ', Regex.Replace(t.ToLowerInvariant().Replace('’', '\''), @"[^\p{L}\p{N}\s']", " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // ---------- Interview / capture cards ----------

    [Fact]
    public void Interview_talk_card_has_no_overriding_aria_label_so_its_name_is_the_visible_text()
    {
        SignIn();
        var cut = Render<Interview>();
        var cards = cut.FindAll(".capture-mode-chooser .capture-mode-card");
        cards.Should().HaveCount(4);
        foreach (var card in cards)
        {
            card.HasAttribute("aria-label").Should().BeFalse("the card's name should come from its visible text");
            card.HasAttribute("aria-labelledby").Should().BeFalse();
        }
        var talk = cards[0];
        talk.QuerySelector("strong")!.TextContent.Trim().Should().Be("Talk");
        talk.TextContent.Should().Contain("Talk with Aria");
    }

    [Fact]
    public void Capture_route_redirects_to_interview_so_it_shares_the_interview_cards()
    {
        Page("Capture.razor").Should().Contain("@page \"/capture\"").And.Contain("Nav.NavigateTo(\"/interview\"");
    }

    [Fact]
    public void Home_capture_cards_have_no_overriding_aria_label()
    {
        var home = Page("Home.razor");
        var cards = Regex.Matches(home, @"<a class=""capture-mode-card""[^>]*>");
        cards.Should().HaveCount(4);
        foreach (Match m in cards)
            m.Value.Should().NotContain("aria-label");
    }

    // ---------- Labelled clusters ----------

    [Fact]
    public void Interview_preference_clusters_are_groups()
    {
        SignIn();
        var cut = Render<Interview>();
        var prefs = cut.Find(".interview-capture-prefs");
        prefs.GetAttribute("role").Should().Be("group");
        prefs.GetAttribute("aria-label").Should().Be("Capture preferences");
        Page("Interview.razor").Should().Contain("<div class=\"interview-live-prefs\" role=\"group\" aria-label=\"Session accessibility\">");
    }

    [Fact]
    public void Search_facet_clusters_are_groups()
    {
        var search = Page("Search.razor");
        search.Should().Contain("<div class=\"search-facets\" role=\"group\" aria-label=\"Type filters\">");
        search.Should().Contain("<div class=\"search-facets\" role=\"group\" aria-label=\"Decade filters\">");
    }

    [Fact]
    public void Memories_people_chips_cluster_is_a_group()
    {
        Page("Memories.razor").Should().Contain("<div class=\"memory-chips\" role=\"group\" aria-label=\"People in this story\">");
    }

    /// <summary>Roles on which aria-label / aria-labelledby are allowed for the generic container elements.</summary>
    static readonly HashSet<string> NamingRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "group", "region", "toolbar", "tablist", "tabpanel", "tab", "list", "listbox", "menu", "menubar",
        "radiogroup", "dialog", "alertdialog", "status", "alert", "log", "meter", "progressbar", "img",
        "navigation", "complementary", "form", "search", "tree", "grid", "table", "application", "note",
        "feed", "figure", "directory", "marquee", "timer", "treegrid", "combobox", "button", "link",
    };

    static readonly Regex Tag = new(@"<(div|span|p|li|ul|ol|header|footer|main|section|article|aside|form|label|figure|strong|em|small|dl|dd|dt)\b(?<attrs>(?:[^>""]|""[^""]*"")*)>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public static List<string> ProhibitedLabels(string markup)
    {
        var bad = new List<string>();
        foreach (Match m in Tag.Matches(markup))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            var attrs = m.Groups["attrs"].Value;
            if (!Regex.IsMatch(attrs, @"\baria-(label|labelledby)\s*=")) continue;
            var role = Regex.Match(attrs, @"\brole\s*=\s*""([^""]*)""");
            if (role.Success && role.Groups[1].Value.Split(' ').Any(NamingRoles.Contains)) continue;
            // Landmark-capable elements take a name from aria-label (a named <section> is a region).
            if (tag is "section" or "form" or "article" or "aside" or "nav" or "main" or "header" or "footer" or "figure") continue;
            bad.Add(m.Value);
        }
        return bad;
    }

    [Fact]
    public void Lint_flags_aria_label_on_generic_elements_without_a_role()
    {
        ProhibitedLabels("<div class=\"x\" aria-label=\"Capture preferences\">").Should().ContainSingle();
        ProhibitedLabels("<div class=\"x\" role=\"group\" aria-label=\"Capture preferences\">").Should().BeEmpty();
        ProhibitedLabels("<section class=\"x\" aria-label=\"Prompts\">").Should().BeEmpty();
        ProhibitedLabels("<div role=\"meter\" aria-valuenow=\"1\" aria-label=\"Microphone level\">").Should().BeEmpty();
    }

    [Fact]
    public void No_component_puts_aria_label_on_a_generic_element_without_a_role()
    {
        var web = WebContentRoot.Find();
        var files = Directory.GetFiles(Path.Combine(web, "Components"), "*.razor", SearchOption.AllDirectories).ToList();
        files.Should().NotBeEmpty();
        var offenders = files
            .SelectMany(f => ProhibitedLabels(File.ReadAllText(f)).Select(v => $"{Path.GetRelativePath(web, f)}: {v}"))
            .ToList();
        offenders.Should().BeEmpty("aria-label on a generic element needs a naming role such as role=\"group\" (axe aria-prohibited-attr)");
    }

    // ---------- Revoke buttons on /memories ----------

    [Fact]
    public void Memories_revoke_buttons_name_the_story_and_the_family()
    {
        SignIn();
        var cut = Render<Memories>();
        cut.WaitForAssertion(() => cut.FindAll(".audience-chip button").Should().HaveCount(4));
        var buttons = cut.FindAll(".audience-chip button");
        buttons.Select(b => b.GetAttribute("aria-label")).Should().BeEquivalentTo(new[]
        {
            "Stop sharing Summer at the lake with Koster Family",
            "Stop sharing Summer at the lake with Rivera Family",
            "Stop sharing Grandpa’s truck with family",
            "Stop sharing Old snapshot title with Koster Family",
        });
        foreach (var b in buttons)
        {
            b.TextContent.Trim().Should().Be("×");
            b.GetAttribute("aria-label")!.Length.Should().BeGreaterThanOrEqualTo(3);
            b.GetAttribute("type").Should().Be("button");
        }
    }

    // ---------- Label in name across static markup ----------

    static readonly Regex Control = new(@"<(button|a|summary)\b(?<attrs>(?:[^>""]|""[^""]*"")*)>(?<inner>.*?)</\1>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);

    [Fact]
    public void Static_aria_labels_on_buttons_and_links_contain_their_visible_text()
    {
        var web = WebContentRoot.Find();
        var mismatches = new List<string>();
        var checkedCount = 0;
        foreach (var f in Directory.GetFiles(Path.Combine(web, "Components"), "*.razor", SearchOption.AllDirectories))
        {
            var s = File.ReadAllText(f);
            foreach (Match m in Control.Matches(s))
            {
                var al = Regex.Match(m.Groups["attrs"].Value, @"\baria-label\s*=\s*""([^""@]*)""");
                if (!al.Success) continue;
                var inner = Regex.Replace(m.Groups["inner"].Value, @"<(\w+)[^>]*aria-hidden=""true""[^>]*>.*?</\1>", "", RegexOptions.Singleline);
                if (inner.Contains('@') || inner.Contains("<button") || inner.Contains("<a ")) continue; // dynamic content: covered by render tests
                var visible = Norm(Regex.Replace(inner, @"<[^>]+>", " "));
                if (visible.Length == 0 || !Regex.IsMatch(visible, @"[\p{L}\p{N}]")) continue; // symbol-only: name comes from aria-label
                checkedCount++;
                if (!Norm(al.Groups[1].Value).Contains(visible))
                    mismatches.Add($"{Path.GetRelativePath(web, f)}:{s[..m.Index].Count(c => c == '\n') + 1} visible=\"{visible}\" label=\"{al.Groups[1].Value}\"");
            }
        }
        checkedCount.Should().BeGreaterThan(0);
        mismatches.Should().BeEmpty("the accessible name must contain the visible label text (WCAG 2.5.3)");
    }
}
