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
/// For #167 (Stories Reviewer note 13094 on !110): in a phone typed photo session with the mic blocked, the mic
/// error sits in the scrollable extras area under the photo and could be 0px visible, and it was not announced.
/// The error is now role="alert", and a one-line "Mic problem, tap for help" chip is pinned right above the
/// composer. bUnit renders the real Interview page; layout is measured in the offline replica (see the MR).
/// </summary>
public class MicErrorChipTests : BunitContext
{
    const string MicMessage = "This site is blocked from the microphone. Use the lock icon in the address bar or your system privacy settings, then tap Continue talking.";

    public MicErrorChipTests()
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

    static void Rerender(IRenderedComponent<Interview> cut) =>
        typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, null);

    IRenderedComponent<Interview> RenderTypedPhoto(string? error, bool isMic = true)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Photo: Cottage", "Active", "Seed", false, null, null, null,
                [new ConversationTurnDto(1, "assistant", "Tell me about this picture.", DateTimeOffset.UtcNow)]));
            Set(cut.Instance, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
            Set(cut.Instance, "startError", error);
            Set(cut.Instance, "startErrorIsMic", isMic && error is not null);
            Rerender(cut);
        }).GetAwaiter().GetResult();
        return cut;
    }

    [Fact]
    public void The_extras_error_is_announced_with_role_alert()
    {
        var cut = RenderTypedPhoto(MicMessage);

        var err = cut.Find(".interview-stage-extras > p.error");
        err.GetAttribute("role").Should().Be("alert");
        err.TextContent.Should().Be(MicMessage);
    }

    [Fact]
    public void A_chip_sits_in_the_dock_directly_above_the_composer_and_not_in_the_extras_area()
    {
        var cut = RenderTypedPhoto(MicMessage);

        var chip = cut.Find("button.interview-mic-chip");
        chip.TextContent.Trim().Should().Be("Mic problem, tap for help");
        chip.GetAttribute("aria-expanded").Should().Be("false");
        // The panel stays in the DOM, hidden, so aria-controls points at an id that exists.
        var closedPanel = cut.Find("#interview-mic-chip-detail");
        closedPanel.HasAttribute("hidden").Should().BeTrue();
        chip.GetAttribute("aria-controls").Should().Be(closedPanel.Id);

        cut.Find(".interview-stage-extras").QuerySelector(".interview-mic-chip").Should().BeNull();
        var wrap = chip.ParentElement!;
        wrap.ClassList.Should().Contain("interview-mic-chip-wrap");
        wrap.ParentElement!.Id.Should().Be("interview-dock");
        // The chip is the dock child right before the composer, which still has its Send button.
        var next = wrap.NextElementSibling!;
        next.Id.Should().Be("interview-type-composer");
        next.QuerySelector("button[type=submit]")!.TextContent.Trim().Should().Be("Send");
        // The photo is still in the extras area, as before.
        cut.Find(".interview-stage-extras").QuerySelector("figure.interview-photo").Should().NotBeNull();
    }

    [Fact]
    public void Tapping_the_chip_shows_the_full_message_and_tapping_again_hides_it()
    {
        var cut = RenderTypedPhoto(MicMessage);

        cut.Find("button.interview-mic-chip").Click();
        cut.Find("button.interview-mic-chip").GetAttribute("aria-expanded").Should().Be("true");
        var detail = cut.Find("#interview-mic-chip-detail");
        detail.HasAttribute("hidden").Should().BeFalse();
        detail.QuerySelector(".interview-mic-chip__text")!.TextContent.Should().Be(MicMessage);
        detail.ClassList.Should().Contain("interview-mic-chip__detail");
        // Still one composer with Send: opening the message does not remove or move it in the DOM.
        cut.FindAll("#interview-type-composer button[type=submit]").Should().HaveCount(1);

        cut.Find("button.interview-mic-chip").Click();
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeTrue();
        cut.Find("button.interview-mic-chip").GetAttribute("aria-expanded").Should().Be("false");
    }

    [Fact]
    public void The_chip_goes_when_the_mic_error_clears()
    {
        var cut = RenderTypedPhoto(MicMessage);
        cut.Find("button.interview-mic-chip").Click();
        cut.FindAll("#interview-mic-chip-detail").Should().HaveCount(1);

        // What a typed reply does (ClearMicErrorForFinishCard).
        cut.InvokeAsync(() =>
        {
            typeof(Interview).GetMethod("ClearMicErrorForFinishCard", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
            Rerender(cut);
        }).GetAwaiter().GetResult();

        cut.FindAll(".interview-mic-chip-wrap").Should().BeEmpty();
        cut.FindAll("#interview-mic-chip-detail").Should().BeEmpty();
        cut.FindAll(".interview-stage-extras > p.error").Should().BeEmpty();
    }

    [Fact]
    public void A_new_mic_error_starts_collapsed()
    {
        var cut = RenderTypedPhoto(MicMessage);
        cut.Find("button.interview-mic-chip").Click();

        cut.InvokeAsync(() =>
        {
            typeof(Interview).GetMethod("SetMicError", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, ["Tap Continue talking so Aria can hear you."]);
            Rerender(cut);
        }).GetAwaiter().GetResult();

        cut.Find("button.interview-mic-chip").GetAttribute("aria-expanded").Should().Be("false");
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeTrue();
    }

    [Fact]
    public void A_non_mic_error_keeps_role_alert_but_gets_no_chip()
    {
        var cut = RenderTypedPhoto("Could not upload that photo.", isMic: false);

        cut.Find(".interview-stage-extras > p.error").GetAttribute("role").Should().Be("alert");
        cut.FindAll(".interview-mic-chip-wrap").Should().BeEmpty();
    }

    [Fact]
    public void No_error_means_no_chip_and_the_composer_is_unchanged()
    {
        var cut = RenderTypedPhoto(null);

        cut.FindAll(".interview-mic-chip-wrap").Should().BeEmpty();
        cut.Find("#interview-dock > #interview-type-composer").Should().NotBeNull();
    }

    [Fact]
    public void The_panel_comes_after_the_button_in_the_DOM_and_has_a_visible_Close_button()
    {
        var cut = RenderTypedPhoto(MicMessage);
        var wrap = cut.Find(".interview-mic-chip-wrap");
        var kids = wrap.Children.ToList();
        kids[0].ClassList.Should().Contain("interview-mic-chip");
        kids[1].Id.Should().Be("interview-mic-chip-detail");

        cut.Find("button.interview-mic-chip").Click();
        var close = cut.Find("#interview-mic-chip-detail button.interview-mic-chip__close");
        close.TextContent.Trim().Should().Be("Close");
        cut.Find("#interview-mic-chip-detail").GetAttribute("role").Should().Be("region");
    }

    [Fact]
    public void Close_button_closes_the_panel()
    {
        var cut = RenderTypedPhoto(MicMessage);
        cut.Find("button.interview-mic-chip").Click();
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeFalse();

        cut.Find("button.interview-mic-chip__close").Click();
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeTrue();
        cut.Find("button.interview-mic-chip").GetAttribute("aria-expanded").Should().Be("false");
    }

    [Fact]
    public void Escape_closes_the_open_panel_and_other_keys_do_not()
    {
        var cut = RenderTypedPhoto(MicMessage);
        cut.Find("button.interview-mic-chip").Click();

        cut.Find(".interview-mic-chip-wrap").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "a" });
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeFalse();

        cut.Find(".interview-mic-chip-wrap").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeTrue();
        cut.Find("button.interview-mic-chip").GetAttribute("aria-expanded").Should().Be("false");
    }

    [Fact]
    public void Opening_moves_focus_into_the_panel_and_closing_returns_it_to_the_chip()
    {
        var cut = RenderTypedPhoto(MicMessage);
        cut.Find("button.interview-mic-chip").Click();
        JSInterop.VerifyFocusAsyncInvoke().Should().NotBeNull();
        var afterOpen = JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");
        afterOpen.Should().Be(1);

        cut.Find("button.interview-mic-chip__close").Click();
        JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus").Should().Be(2);
    }

    // --- CSS source checks (layout itself is measured in the replica; see the MR) ---

    static string Css() => Regex.Replace(
        File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

    static string Rule(string css, string selector)
    {
        var idx = css.IndexOf(selector + " {", StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selector}");
        return css[idx..(css.IndexOf('}', idx) + 1)];
    }

    [Fact]
    public void Chip_is_a_44px_target_the_message_panel_is_out_of_flow_and_desktop_hides_the_chip()
    {
        var css = Css();
        Rule(css, ".interview-mic-chip").Should().Contain("min-height: 44px");
        // The expanded message floats over the chat above the chip, so it cannot push Send / Hide.
        var detail = Rule(css, ".interview-mic-chip__detail");
        // Review note 13154: a sheet fixed to the stage/viewport, not an absolute panel inside the clipped dock.
        detail.Should().Contain("position: fixed").And.NotContain("position: absolute");
        Rule(css, ".interview-mic-chip__detail[hidden]").Should().Contain("display: none");
        css.Should().Contain("@media (min-width: 901px) {\n    .interview-mic-chip-wrap {\n        display: none;");
    }

    [Fact]
    public void Landscape_keeps_the_44px_target_but_trims_the_chips_layout_height()
    {
        var css = Css();
        var landscape = css[css.IndexOf("@media (max-width: 900px) and (max-height: 500px) {\n    .interview-mic-chip-wrap", StringComparison.Ordinal)..];
        var chip = Rule(landscape, ".interview-mic-chip");
        // For #172: the spare 12px of the target sits above the pill, never below it (see the next test).
        chip.Should().Contain("margin: -12px 0 0");
        chip.Should().NotContain("min-height: 4px").And.NotContain("height:");
        // Blocking 2: the landscape gate places the chip in the composer's cell instead of under the gate buttons.
        landscape.Should().Contain("> .interview-dock > .interview-mic-chip-wrap {\n        grid-column: 2;\n        grid-row: 4;");
    }

    [Fact]
    public void Landscape_chip_never_reaches_below_its_wrap_so_it_cannot_cover_the_composer_row()
    {
        // For #172: at 568x320 and 600x360 landscape (elder ON, photo session, mic error) the chip's 44px box
        // reached 6px into the composer row (margin: -6px 0 with a centred pill), so its transparent bottom
        // covered Send's top-left corner. The target's spare height now sits above the bottom-aligned pill.
        var css = Css();
        var landscape = css[css.IndexOf("@media (max-width: 900px) and (max-height: 500px) {\n    .interview-mic-chip-wrap", StringComparison.Ordinal)..];
        var chip = Rule(landscape, ".interview-mic-chip");
        // Bottom margin 0 (the chip's bottom edge is the wrap's bottom edge) and a -12px top margin: 44 - 12 = 32px wrap.
        chip.Should().Contain("margin: -12px 0 0;").And.Contain("align-items: flex-end;");
        chip.Should().NotMatchRegex(@"margin(-bottom)?:\s*-?\d+px\s+0\s*;", "a negative bottom margin pushes the box into the composer");
        Regex.IsMatch(chip, @"margin-bottom:\s*-").Should().BeFalse();
        // The base rule (portrait, desktop) is untouched: a 44px target, centred pill.
        var baseChip = Rule(css, ".interview-mic-chip");
        baseChip.Should().Contain("min-height: 44px").And.Contain("align-items: center;").And.NotContain("margin: -");
        // The composer margin in the landscape gate (chip wrap 32px + 2px) is unchanged, so the gate keeps its layout.
        landscape.Should().Contain("> .interview-dock > .interview-type-composer {\n        margin-top: 34px;");
    }

    [Fact]
    public void The_photo_layout_rules_from_161_are_untouched()
    {
        var css = Css();
        css.Should().Contain("max-height: min(8rem, 18dvh);");
        css.Should().Contain("max-height: min(6.5rem, 26dvh);");
        Regex.IsMatch(css, @"\.interview-live--typed \.interview-stage-extras > \.interview-photo \{\s*order: -4;").Should().BeTrue();
        Regex.IsMatch(css, @"\.interview-live--typed \.interview-stage-extras > \.error \{\s*order: -1;").Should().BeTrue();
    }

    [Fact]
    public void Portrait_gate_with_the_mic_chip_tightens_gate_spacing_without_shrinking_targets()
    {
        // Review note 13205: at 360x740 elder ON, the portrait gate plus mic chip clipped the composer's Hide.
        var css = Css();
        const string scope = "@media (max-width: 900px) and (min-height: 501px) {\n    .interview-live--typed .interview-stage:has(> .interview-dock > .interview-gate-actions) > .interview-dock:has(> .interview-mic-chip-wrap) > .interview-gate-actions {";
        var idx = css.IndexOf(scope, StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, "the spacing fix is scoped to the portrait gate while the mic chip shows");
        var open = css.IndexOf('{', css.IndexOf("> .interview-gate-actions", idx, StringComparison.Ordinal));
        var rule = css[open..(css.IndexOf('}', open) + 1)];
        rule.Should().Contain("margin-top: 0;").And.Contain("gap: 0.2rem;");
        rule.Should().NotContain("height").And.NotContain("min-height");
        // #158's 44px portrait header buttons stay.
        css.Should().Contain(".interview-live--typed .interview-stage-head .actions .btn {\n        min-height: 44px;\n    }");
        Rule(css, ".interview-mic-chip").Should().Contain("min-height: 44px");
    }

    [Fact]
    public void Narrow_portrait_with_the_mic_chip_scrolls_the_stage_above_a_pinned_full_height_dock()
    {
        // For #171 (note 13290): at 320-340 wide the dock floor left the dock shorter than its content and clipped Hide.
        // Letting the dock fit its content squeezed the photo / error area to about 7px at 320x568 elder ON, so the stage
        // scrolls above the pinned dock instead.
        var css = Css();
        const string media = "@media (max-width: 359px) and (min-height: 501px) {\n    .interview-live--typed .interview-stage:has(> .interview-dock > .interview-mic-chip-wrap)";
        var idx = css.IndexOf(media, StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, "the rules are scoped to portrait phones narrower than 360px while the mic chip shows");
        // The block ends at the first "\n}" (a closing brace at the start of a line).
        var block = css[idx..(css.IndexOf("\n}", idx, StringComparison.Ordinal) + 2)];

        const string stage = ".interview-live--typed .interview-stage:has(> .interview-dock > .interview-mic-chip-wrap)";
        string Rule2(string selector)
        {
            var at = block.IndexOf(selector + " {", StringComparison.Ordinal);
            at.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selector}");
            return block[at..(block.IndexOf('}', at) + 1)];
        }

        // The stage is the scroll container.
        Rule2(stage).Should().Contain("overflow-y: auto;");
        // The photo / error area no longer scrolls on its own; it takes its content height inside the stage.
        var extras = Rule2(stage + " > .interview-stage-extras");
        extras.Should().Contain("overflow: visible;").And.Contain("flex: 0 0 auto;");
        // The dock keeps its full content height and stays pinned to the bottom of the stage.
        var dock = Rule2(stage + " > .interview-dock");
        dock.Should().Contain("min-height: min-content;").And.Contain("position: sticky;").And.Contain("bottom: 0;");
        dock.Should().Contain("background: var(--surface);").And.NotContain("overflow");
        // The sheet is positioned against the pinned dock (not the stage, which scrolls), with the wrap made static.
        Rule2(stage + " > .interview-dock > .interview-mic-chip-wrap").Should().Contain("position: static;");
        Rule2(stage + " > .interview-dock .interview-mic-chip__detail").Should().Contain("position: absolute;");
        // No button sizes shrink in this block.
        block.Should().NotContain("min-height: 4").And.NotContain("height: 3");
        // The !115 portrait gate spacing rule and the 44px targets stay.
        css.Should().Contain("> .interview-dock:has(> .interview-mic-chip-wrap) > .interview-gate-actions {");
        Rule(css, ".interview-mic-chip").Should().Contain("min-height: 44px");
    }

    [Fact]
    public void Narrow_portrait_with_the_mic_chip_keeps_a_chat_floor_hides_the_inline_error_and_shrinks_the_photo()
    {
        // For #171 round 4 (note 13320): the pinned dock had collapsed the transcript to 0px. Chief of Staff layout:
        // chat floor 4rem, inline error hidden (the chip opens the help sheet), photo as a 3rem thumbnail, and
        // more compact gate buttons (still at least 44px) so the thumbnail fits at 320x568 elder ON in the gate.
        var css = Css();
        const string stage = ".interview-live--typed .interview-stage:has(> .interview-dock > .interview-mic-chip-wrap)";
        const string scope = "@media (max-width: 359px) and (min-height: 501px)";

        string Block(string media, string firstSelector)
        {
            var at = css.IndexOf(media + " {\n    " + firstSelector, StringComparison.Ordinal);
            at.Should().BeGreaterThanOrEqualTo(0, $"expected {media} block starting with {firstSelector}");
            return css[at..(css.IndexOf("\n}", at, StringComparison.Ordinal) + 2)];
        }

        string RuleIn(string block, string selector)
        {
            var at = block.IndexOf(selector + " {", StringComparison.Ordinal);
            at.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selector}");
            return block[at..(block.IndexOf('}', at) + 1)];
        }

        var layout = Block(scope, stage + " > .interview-stage-extras > p.error");
        // Review note 13336: visually hidden, not display: none, so the role="alert" paragraph stays in the accessibility tree.
        var inlineError = RuleIn(layout, stage + " > .interview-stage-extras > p.error");
        inlineError.Should().NotContain("display: none").And.NotContain("visibility: hidden");
        foreach (var decl in new[] { "position: absolute;", "width: 1px;", "height: 1px;", "margin: -1px;", "overflow: hidden;", "clip: rect(0, 0, 0, 0);", "clip-path: inset(50%);", "white-space: nowrap;" })
            inlineError.Should().Contain(decl);
        RuleIn(layout, stage + " > .interview-dock > .chat#interview-chat").Should().Contain("min-height: 4rem;");
        layout.Should().Contain("max-height: 3rem;");

        const string gate = ".interview-live--typed .interview-stage:has(> .interview-dock > .interview-gate-actions):has(> .interview-dock > .interview-mic-chip-wrap) > .interview-dock > .interview-gate-actions .btn";
        var compact = Block(scope, gate);
        var btn = RuleIn(compact, gate);
        btn.Should().Contain("min-height: 44px;").And.Contain("padding-top: 0.3rem;").And.Contain("line-height: 1.2;");

        var narrow = Block("@media (max-width: 339px) and (min-height: 501px)", "html.elder-mode " + gate);
        RuleIn(narrow, "html.elder-mode " + gate).Should().Contain("white-space: nowrap;");

        // The !115 portrait gate spacing rule and the chip's 44px target stay.
        css.Should().Contain("> .interview-dock:has(> .interview-mic-chip-wrap) > .interview-gate-actions {");
        Rule(css, ".interview-mic-chip").Should().Contain("min-height: 44px");
    }
}
