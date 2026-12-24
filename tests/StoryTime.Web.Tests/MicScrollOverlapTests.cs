using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #181 (QA note 13746, main b4a7f3ab).
/// 1. Desktop 1280x720, elder on, no microphone: "Type my answers" sat at 694-749 in a 720px window (half cut off, failed the
///    hit-test). The no-mic card's button row is now revealed, and "in view" means every button of the group is fully in view.
/// 2. Short landscape sheet opened already scrolled (844x390 by 84px, 740x360 by 165px): the "still blocked" line, a grid item
///    with a 7rem top margin, slid over the pinned Try again / Reload page. It now shares the pinned box with the buttons, in
///    normal flow under them, so no scroll position can put it over a button.
/// 3b. iPad portrait: the sheet ends under its Close button instead of filling the stage.
/// Layout numbers come from the local replica described in the MR (none of the five CI projects runs a browser); these tests
/// pin the markup, rules and logic the replica measured.
/// </summary>
public class MicScrollOverlapTests : BunitContext
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel)).Replace("\r\n", "\n");
    static string Css() => Read("src/StoryTime.Web/wwwroot/app.css");

    public MicScrollOverlapTests()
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

    static void Rerender(IRenderedComponent<Interview> cut) =>
        typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, null);

    IRenderedComponent<Interview> RenderMicCheckAfter(string jsError)
    {
        JSInterop.SetupVoid("storytimeAcquireMic").SetException(new JSException(jsError));
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "test@storytime.local", "Test", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        var start = typeof(Interview).GetMethod("StartTalkAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cut.InvokeAsync(async () =>
        {
            await (Task)start.Invoke(cut.Instance, [true])!;
            Rerender(cut);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static string RevealFn()
    {
        var js = Read("src/StoryTime.Web/wwwroot/speech.js");
        var start = js.IndexOf("window.storytimeRevealMicHelp = function storytimeRevealMicHelp(el, mode, focusSelector) {", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        return js.Substring(start, js.IndexOf("window.storytimeMicPermission", start, StringComparison.Ordinal) - start);
    }

    static string MediaBlock(string css, string head, string marker)
    {
        var from = 0;
        while (true)
        {
            var i = css.IndexOf(head + " {", from, StringComparison.Ordinal);
            if (i < 0) throw new InvalidOperationException($"No {head} block contains {marker}");
            var depth = 0;
            for (var k = css.IndexOf('{', i); k < css.Length; k++)
            {
                if (css[k] == '{') depth++;
                else if (css[k] == '}' && --depth == 0)
                {
                    var block = css.Substring(i, k - i + 1);
                    if (block.Contains(marker, StringComparison.Ordinal)) return block;
                    from = k;
                    break;
                }
            }
        }
    }

    static string Rule(string block, string selector)
    {
        var i = block.IndexOf(selector + " {", StringComparison.Ordinal);
        i.Should().BeGreaterThan(-1, selector);
        return block.Substring(i, block.IndexOf('}', i) - i);
    }

    // ---- 1. desktop no-mic card: the whole button row is revealed ----

    [Fact]
    public void The_no_mic_card_reveals_its_button_row_once_per_state()
    {
        var cut = RenderMicCheckAfter("NotFoundError: Requested device not found");
        var card = cut.Find(".interview-phone > .interview-miccheck");
        card.ClassList.Should().Contain("is-bad");
        card.QuerySelector(".mic-blocked-help").Should().BeNull("the no-mic card has its own buttons, not the blocked panel");
        card.QuerySelectorAll(".interview-phone__actions > .btn").Select(b => b.TextContent.Trim())
            .Should().Equal("Try the mic again", "Type my answers");

        var reveals = JSInterop.Invocations.Where(i => i.Identifier == "storytimeRevealMicHelp").ToList();
        reveals.Should().ContainSingle("the card is revealed once when it reports no microphone");
        reveals[0].Arguments.Should().HaveCount(3);
        reveals[0].Arguments[1].Should().BeNull("a first reveal, not a retry");
        reveals[0].Arguments[2].Should().BeNull("nothing is focused");

        cut.InvokeAsync(() => Rerender(cut)).GetAwaiter().GetResult();
        JSInterop.Invocations.Count(i => i.Identifier == "storytimeRevealMicHelp").Should().Be(1, "a re-render of the same state does not scroll again");
    }

    [Fact]
    public void The_reveal_accepts_the_mic_check_card_and_measures_every_button_of_the_group()
    {
        var fn = RevealFn();
        fn.Should().Contain("if (!root && el.classList && el.classList.contains(\"interview-miccheck\") && el.querySelector(\".interview-phone__actions\")) root = el;");
        fn.Should().Contain("const retry = root.querySelector(\".mic-blocked-help__retry\") || root.querySelector(\".interview-phone__actions > .btn\");");
        fn.Should().Contain("for (const n of actions.querySelectorAll(\".btn\")) {");
        fn.Should().Contain("bottom = Math.max(bottom, nb.bottom);");
        // Both paths (page and sheet) measure the union, so the early returns need every button fully in view.
        fn.Split("const a = groupRect();").Length.Should().Be(3);
        fn.Should().NotContain("const a = actions.getBoundingClientRect();");
        fn.Should().Contain("if (retryIn && (!rowFits || (a.top >= top && a.bottom <= bottom))) return focusWithin(top, bottom, retry);");
        fn.Should().Contain("if (retryOnly && rowFits && a.top >= visTop - 1 && a.bottom <= visBottom + 1) return focusWithin(top, bottom, retry);");

        var razor = Read("src/StoryTime.Web/Components/Pages/Interview.razor");
        razor.Should().Contain("<div class=\"@MicCheckClass\" @ref=\"micCheckCard\">");
        razor.Should().Contain("hud.MicCheck is MicCheckStatus.Denied or MicCheckStatus.NeedGesture");
        razor.Should().Contain("\"storytimeRevealMicHelp\", micCheckCard, null, null");
    }

    // ---- 2. sheet opened already scrolled: the still-blocked line never overlaps the buttons ----

    [Fact]
    public void A_sheet_opened_already_scrolled_keeps_the_still_line_under_the_buttons_in_one_pinned_box()
    {
        // The sheet's copy after a failed Try again: Try again, Reload page, and the still-blocked line.
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.RevealOnShow, false)
            .Add(x => x.ShowReload, true).Add(x => x.Attempts, 1));
        var panel = cut.Find(".mic-blocked-help");
        var side = panel.Children.Single(c => c.ClassList.Contains("mic-blocked-help__side"));
        side.Children.Select(c => c.ClassName).Should().Equal("actions mic-blocked-help__actions", "mic-blocked-help__still");
        side.QuerySelectorAll(".btn").Select(b => b.TextContent.Trim()).Should().Equal("Try again", "Reload page");
        panel.QuerySelectorAll(".mic-blocked-help__still").Should().ContainSingle().Which.GetAttribute("role").Should().Be("status");

        // Short landscape: the pinned (sticky) element is the box holding both, so whatever the sheet's scrollTop (84px at
        // 844x390, 165px at 740x360, or the very end) the line moves with the buttons and stays under Reload page.
        var css = Css();
        var block = MediaBlock(css, "@media (max-width: 900px) and (max-height: 500px)", ".panel:has(.interview-mic-chip__detail:not([hidden]))");
        var sideRules = block.Split(".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__side {").Skip(1)
            .Select(s => s.Substring(0, s.IndexOf('}'))).ToList();
        sideRules.Should().Contain(r => r.Contains("position: sticky;") && r.Contains("top: 0;"));
        sideRules.Should().Contain(r => r.Contains("grid-column: 2;") && r.Contains("flex-direction: column;"));
        Rule(block, ".interview-mic-chip__detail > .mic-blocked-help > :not(.mic-blocked-help__side)").Should().Contain("grid-column: 1;");
        var actions = Rule(block, ".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__side > .mic-blocked-help__actions");
        actions.Should().NotContain("position: sticky", "only the shared box is pinned");
        var still = Rule(block, ".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__side > .mic-blocked-help__still");
        still.Should().Contain("order: 0;", "under the buttons in the pinned column");
        still.Should().NotContain("position").And.NotContain("grid-row").And.NotContain("rem 0 0");

        // No rule anywhere gives the line its own offset or pins it apart from the buttons.
        css.Should().NotContain("margin: 7rem 0 0;");
        var at = 0;
        while ((at = css.IndexOf(".mic-blocked-help__still {", at + 1, StringComparison.Ordinal)) > 0)
        {
            var body = css.Substring(at, css.IndexOf('}', at) - at);
            body.Should().NotContain("position:").And.NotContain("top:").And.NotContain("transform");
        }
        // The reveal treats the pinned box as the sticky row.
        RevealFn().Should().Contain("const side = root.querySelector(\".mic-blocked-help__side\");");
    }

    [Fact]
    public void Outside_the_short_sheet_the_still_line_shows_first_in_the_panel_as_before()
    {
        var css = Css();
        Rule(css, "\n.mic-blocked-help__side").Should().Contain("display: contents;");
        Rule(css, "\n.mic-blocked-help__side > .mic-blocked-help__still").Should().Contain("order: -1;");
        Rule(css, "\n.mic-blocked-help").Should().Contain("display: flex;").And.Contain("flex-direction: column;");
    }

    // ---- 3b. iPad portrait sheet sized to its copy ----

    [Fact]
    public void On_an_ipad_in_portrait_the_sheet_ends_under_its_close_button()
    {
        var css = Css();
        var block = MediaBlock(css, "@media (min-width: 600px) and (max-width: 900px) and (min-height: 501px)", "bottom: auto;");
        var sheet = Rule(block, ".interview-mic-chip__detail");
        sheet.Should().Contain("bottom: auto;").And.Contain("max-height: calc(100% - 1.5rem);").And.Contain("overflow-y: auto;");
        Rule(block, ".interview-mic-chip__detail > .interview-mic-chip__text").Should().Contain("flex: 0 0 auto;");
        // Above the #171 blocks, which stay last.
        css.LastIndexOf("@media (max-width: 359px)", StringComparison.Ordinal).Should().BeGreaterThan(css.IndexOf(block, StringComparison.Ordinal));
    }
}
