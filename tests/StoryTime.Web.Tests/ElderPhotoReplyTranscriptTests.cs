using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #173 (follow-up to #157 / #161): elder ON, portrait, photo session, after a reply the last YOU bubble
/// was about 2% visible at 360x740 (37% at 390x844) because the photo and the dock floor took the height.
/// CSS source checks plus a bUnit render of the markup the rule keys off; layout itself is measured in the
/// offline replica (see the MR).
/// </summary>
public class ElderPhotoReplyTranscriptTests : BunitContext
{
    const string Scope = "html.elder-mode .interview-live--typed:has(.interview-photo):has(.chat > .bubble.user):not(:has(.story-saved-card))";

    public ElderPhotoReplyTranscriptTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new NotFoundHandler()) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
    }

    sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static void Set(Interview page, string field, object? value) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    static string RawCss() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));

    static string Css() => Regex.Replace(RawCss(), @"/\*.*?\*/", "", RegexOptions.Singleline);

    /// <summary>The body of the #173 media block (nested braces balanced).</summary>
    static string Block()
    {
        var css = Css();
        var start = css.IndexOf("@media (min-width: 360px) and (max-width: 600px) and (min-height: 740px) {", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the #173 rules live in their own portrait media block");
        var depth = 0;
        for (var i = css.IndexOf('{', start); i < css.Length; i++)
        {
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return css[start..(i + 1)];
        }
        throw new InvalidOperationException("unbalanced media block");
    }

    static string Rule(string block, string selectorTail)
    {
        var m = Regex.Match(block, Regex.Escape(Scope + " " + selectorTail) + @"\s*\{([^}]*)\}");
        m.Success.Should().BeTrue($"expected a rule for {selectorTail}");
        return m.Groups[1].Value;
    }

    IRenderedComponent<Interview> RenderPhotoReply(bool withUserTurn)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            var turns = new List<ConversationTurnDto> { new(1, "assistant", "Tell me about this picture.", DateTimeOffset.UtcNow) };
            if (withUserTurn)
            {
                turns.Add(new(2, "user", "We fished there every summer.", DateTimeOffset.UtcNow));
                turns.Add(new(3, "assistant", "That sounds lovely. What do you remember most?", DateTimeOffset.UtcNow));
            }
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Photo: Cottage", "Active", "Seed", false, null, null, null, turns));
            Set(cut.Instance, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    [Fact]
    public void The_markup_the_rules_key_off_exists_after_a_reply_and_not_before_the_first_answer()
    {
        var after = RenderPhotoReply(withUserTurn: true);
        after.Find(".interview-live--typed").Should().NotBeNull();
        after.Find(".interview-live--typed figure.interview-photo").Should().NotBeNull();
        after.Find(".interview-live--typed .chat#interview-chat > .bubble.user").Should().NotBeNull();
        after.FindAll(".interview-live--typed .interview-stage > .interview-dock").Should().HaveCount(1);
        after.FindAll(".story-saved-card").Should().BeEmpty();

        var before = RenderPhotoReply(withUserTurn: false);
        before.FindAll(".chat > .bubble.user").Should().BeEmpty("the first question still shows the full-size photo");
        before.Find("figure.interview-photo").Should().NotBeNull();
    }

    [Fact]
    public void Photo_becomes_a_smaller_thumbnail_and_keeps_its_own_max_height_not_zero()
    {
        var block = Block();
        var img = Rule(block, ".interview-photo img,\n    " + Scope + " .interview-photo .interview-photo-fallback");
        img.Should().Contain("max-height: min(5.25rem, 11.5dvh);");
        Rule(block, ".interview-photo").Should().Contain("margin-top: 0.4rem;");
    }

    [Fact]
    public void Dock_floor_rises_to_forty_dvh_and_bubbles_are_tighter_without_changing_the_elder_font_size()
    {
        var block = Block();
        Rule(block, ".interview-stage > .interview-dock").Should().Contain("min-height: max(9.5rem, 40dvh);");
        var bubble = Rule(block, "#interview-chat > .bubble");
        bubble.Should().Contain("line-height: 1.35;").And.Contain("padding: 0.4rem 0.7rem;");
        bubble.Should().NotContain("font-size", "the elder text size stays");
    }

    [Fact]
    public void Rules_are_elder_phone_portrait_only_and_skip_the_finish_card_and_the_narrow_mic_chip_widths()
    {
        var block = Block();
        block.Should().Contain("(min-width: 360px)", "under 360px is the mic-chip layout (#171)");
        block.Should().Contain("(max-width: 600px)", "tablets keep the full-size photo").And.Contain("(min-height: 740px)", "landscape and short phones are unchanged");
        // Every selector in the block is elder-only, photo-only, after a YOU bubble, and not while the finish card shows.
        var selectors = Regex.Matches(block, @"(?m)^\s*(html\.elder-mode[^{,]*)[,{]").Select(m => m.Groups[1].Value.Trim()).ToList();
        selectors.Should().NotBeEmpty().And.OnlyContain(s => s.StartsWith(Scope, StringComparison.Ordinal));
    }

    /// <summary>Body of the n-th media block with the given header (nested braces balanced).</summary>
    static string BlockAt(string header, int skip = 0)
    {
        var css = Css();
        var start = -1;
        for (var i = 0; i <= skip; i++)
        {
            start = css.IndexOf(header, start + 1, StringComparison.Ordinal);
            start.Should().BeGreaterThanOrEqualTo(0, $"media block '{header}' #{i} exists");
        }
        var depth = 0;
        for (var i = css.IndexOf('{', start); i < css.Length; i++)
        {
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return css[start..(i + 1)];
        }
        throw new InvalidOperationException("unbalanced media block");
    }

    const string PortraitHeader = "@media (min-width: 360px) and (max-width: 600px) and (min-height: 740px) {";

    // Follow-up to #173 (QA note 13396): at 360x740 elder ON after a reply the 85px thumbnail's bottom 24px sat
    // under the chat dock (71% visible). The gaps above the photo are dropped in that state, and on phones
    // under 800px tall the thumbnail cap is a little lower.
    [Fact]
    public void Followup_drops_the_spare_gaps_above_the_photo_in_the_same_elder_after_reply_state()
    {
        var block = BlockAt(PortraitHeader, 1);
        Rule(block, ".interview-stage-head,\n    " + Scope + " .interview-live-prefs").Should().Contain("margin-bottom: 0;");
        Rule(block, ".interview-photo").Should().Contain("margin-top: 0;");
        block.Should().NotContain("min-height: max(", "the dock floor from !121 is not changed");
        block.Should().NotContain("font-size", "the elder text size stays");
    }

    [Fact]
    public void Followup_caps_the_thumbnail_lower_only_on_portrait_phones_under_800px_tall()
    {
        var block = BlockAt("@media (min-width: 360px) and (max-width: 600px) and (min-height: 740px) and (max-height: 799px) {");
        var img = Rule(block, ".interview-photo img,\n    " + Scope + " .interview-photo .interview-photo-fallback");
        img.Should().Contain("max-height: min(4.75rem, 10.5dvh);");
        var selectors = Regex.Matches(block, @"(?m)^\s*(html\.elder-mode[^{,]*)[,{]").Select(m => m.Groups[1].Value.Trim()).ToList();
        selectors.Should().NotBeEmpty().And.OnlyContain(s => s.StartsWith(Scope, StringComparison.Ordinal));
    }

    [Fact]
    public void Followup_rules_come_right_after_the_173_block_and_before_the_landscape_block()
    {
        var raw = RawCss();
        var first = raw.IndexOf(PortraitHeader, StringComparison.Ordinal);
        var spacing = raw.IndexOf(PortraitHeader, first + 1, StringComparison.Ordinal);
        var shorter = raw.IndexOf("(max-height: 799px)", StringComparison.Ordinal);
        var landscape = raw.IndexOf("/* Landscape typed phones: put the photo / panel / error / finish-card area beside the", StringComparison.Ordinal);
        spacing.Should().BeGreaterThan(first);
        shorter.Should().BeGreaterThan(spacing).And.BeLessThan(landscape);
        raw.IndexOf("(QA note 13396 on 56036cb4)", StringComparison.Ordinal).Should().BeInRange(first, spacing);
    }

    [Fact]
    public void Existing_portrait_photo_cap_dock_floor_and_finish_card_rules_are_unchanged()
    {
        var css = Css();
        css.Should().Contain("max-height: min(8rem, 18dvh);");
        css.Should().Contain("min-height: max(9.5rem, 30dvh);");
        css.Should().Contain(".interview-live--typed .interview-stage:has(.interview-stage-extras > .story-saved-card) > .interview-dock {\n        flex: 1 1 0;\n        min-height: 0;");
    }

    [Fact]
    public void The_rules_sit_with_the_portrait_photo_rules_before_the_landscape_block_not_at_the_end_of_the_file()
    {
        var raw = RawCss();
        var rules = raw.IndexOf("@media (min-width: 360px) and (max-width: 600px) and (min-height: 740px) {", StringComparison.Ordinal);
        var cap = raw.IndexOf("max-height: min(8rem, 18dvh);", StringComparison.Ordinal);
        var landscape = raw.IndexOf("/* Landscape typed phones: put the photo / panel / error / finish-card area beside the", StringComparison.Ordinal);
        cap.Should().BeGreaterThan(0);
        rules.Should().BeGreaterThan(cap).And.BeLessThan(landscape);
        raw.Length.Should().BeGreaterThan(rules + 20000, "the block is not at the end of app.css");
    }
}
