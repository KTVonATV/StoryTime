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
/// For #165 and #178: on a desktop (1280x800) typed interview the page was a single column
/// (head, prefs, status, photo, HUD card, transcript, composer), so the reply box and Send sat 400-1000px below
/// the fold. From 1024px wide the HUD / status / photo column moves beside the transcript and the composer, and the
/// composer becomes one row (reply box + Send / Hide column). #165 did this for elder mode ON; #178 drops the
/// elder-mode condition so elder mode OFF gets the same layout. Layout is measured in the offline replica (see the
/// MRs); these tests pin the markup the rules rely on and the scope of the CSS.
/// </summary>
public class DesktopElderComposerFoldTests : BunitContext
{
    const string Media = "@media (min-width: 1024px) {";
    const string Stage = ".interview-live--typed .interview-stage:not(:has(.story-saved-card))";

    public DesktopElderComposerFoldTests()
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

    IRenderedComponent<Interview> RenderTyped(bool photo, bool elder = true)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "elderMode", elder);
            Set(cut.Instance, "micSessionLive", true);
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Photo: Cottage", "Active", "Seed", false, null, null, null,
            [
                new ConversationTurnDto(1, "assistant", "Tell me about this picture.", DateTimeOffset.UtcNow),
                new ConversationTurnDto(2, "user", "Our cottage by the lake.", DateTimeOffset.UtcNow),
            ]));
            if (photo)
                Set(cut.Instance, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    IRenderedComponent<Interview> RenderGate(bool elder = true)
    {
        var cut = RenderTyped(photo: true, elder);
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "inGate", true);
            Set(cut.Instance, "gateChoosingSession", true);
            Set(cut.Instance, "conversation", null);
            Set(cut.Instance, "resumable", new ConversationDto(Guid.NewGuid(), "Photo: Cottage", "Active", "Seed", false, null, null, null, []));
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static string Css() => Regex.Replace(File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

    static string Block(string css, string media)
    {
        var at = css.IndexOf(media, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0, $"{media} should exist");
        var depth = 0;
        for (var i = css.IndexOf('{', at); i < css.Length; i++)
        {
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return css[at..(i + 1)];
        }
        throw new InvalidOperationException("unbalanced");
    }

    static string Rule(string block, string selectorStart)
    {
        var at = block.IndexOf(selectorStart, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0, $"{selectorStart} should be in the block");
        var open = block.IndexOf('{', at);
        return block[open..(block.IndexOf('}', open) + 1)];
    }

    /// <summary>The #165 block: the only @media (min-width: 1024px) block that mentions the finish-card exclusion.</summary>
    static string FoldBlock() => Block(Css(), Media + "\n    " + Stage + " {");

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void Typed_markup_has_the_stage_children_the_two_column_rules_float_and_offset(bool photo, bool elder)
    {
        var cut = RenderTyped(photo, elder);

        var stage = cut.Find(".interview-live--typed > .interview-stage");
        stage.QuerySelector(":scope > .interview-stage-head").Should().NotBeNull("the title row stays full width above both columns");
        stage.QuerySelector(":scope > .interview-live-prefs").Should().NotBeNull();
        stage.QuerySelector(":scope > .interview-stage-extras > .interview-status").Should().NotBeNull();
        (stage.QuerySelector(":scope > .interview-stage-extras > figure.interview-photo") is not null).Should().Be(photo);
        stage.QuerySelector(":scope > .interview-dock > .interview-phone").Should().NotBeNull("the HUD card goes in the side column");
        stage.QuerySelector(":scope > .interview-dock > .chat#interview-chat").Should().NotBeNull("the transcript is beside the side column");
        var form = stage.QuerySelector(":scope > .interview-dock > form.interview-type-composer")!;
        form.QuerySelector(":scope > label > textarea").Should().NotBeNull();
        form.QuerySelectorAll(":scope > .actions > .btn").Select(b => b.TextContent.Trim()).Should().Equal("Send", "Hide");
        // The composer comes after the transcript in the dock, so it is under it in the right-hand column.
        var dock = stage.QuerySelector(":scope > .interview-dock")!;
        var kids = dock.Children.Select(c => c.Id == "interview-chat" ? "chat" : c.ClassList.Contains("interview-type-composer") ? "composer" : null).Where(x => x is not null).ToList();
        kids.Should().Equal("chat", "composer");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Finish_card_state_has_no_composer_and_the_card_is_what_the_exclusion_selector_matches(bool elder)
    {
        var cut = RenderTyped(photo: false, elder);
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showDiscardCard", true);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();

        cut.FindAll(".interview-stage > .interview-stage-extras > .story-saved-card").Should().HaveCount(1);
        cut.FindAll("#interview-type-composer").Should().BeEmpty();
    }

    [Fact]
    public void Every_rule_is_typed_desktop_only_with_no_elder_mode_condition_and_skips_the_finish_card_state()
    {
        var block = FoldBlock();

        // One media query, from 1024px wide up, nothing nested and no height / max-width condition.
        Regex.Matches(block, "@media").Should().HaveCount(1);
        block.Should().NotContain("(max-width").And.NotContain("(max-height").And.NotContain("(min-height").And.NotContain("orientation");

        var selectors = Regex.Matches(block, @"^\s{4}(\.interview-live[^{]*?)\s*[,{]\s*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value);
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(s => s.StartsWith(Stage), "typed layout, and not the Nothing to keep yet card");
        // #178: no elder-mode condition, so the same rules lay out elder mode ON and OFF.
        block.Should().NotContain("elder-mode");
    }

    [Fact]
    public void Stage_becomes_a_float_container_and_the_side_column_items_float_left_at_a_shared_width()
    {
        var block = FoldBlock();

        var stage = Rule(block, Stage + " {");
        stage.Should().Contain("display: flow-root;").And.Contain("--side-col: clamp(14rem, 30%, 17rem);");

        var floats = Rule(block, Stage + " > .interview-live-prefs,");
        floats.Should().Contain("float: left;").And.Contain("clear: left;").And.Contain("width: var(--side-col);");
        // The side column is the prefs row, everything in the extras wrapper, and the HUD card + "Can't hear Aria?" link.
        block.Should().Contain(Stage + " > .interview-stage-extras > *,")
            .And.Contain(Stage + " > .interview-dock > .interview-phone,")
            .And.Contain(Stage + " > .interview-dock > .interview-recover {");

        // Everything else in the dock (notice, transcript, gate buttons, composer) is offset past the side column.
        Rule(block, Stage + " > .interview-dock > :not(.interview-phone):not(.interview-recover) {")
            .Should().Contain("margin-left: calc(var(--side-col) + var(--side-gap));");
    }

    [Fact]
    public void Transcript_height_follows_the_viewport_so_the_composer_stays_above_the_fold()
    {
        var rule = Rule(FoldBlock(), Stage + " > .interview-dock > .chat#interview-chat {");
        rule.Should().Contain("max-height: clamp(7rem, calc(100vh - 32rem), 18rem);");
    }

    [Fact]
    public void Composer_is_one_row_with_the_Send_and_Hide_column_beside_the_reply_box()
    {
        var block = FoldBlock();
        var form = Stage + " > .interview-dock > form.interview-type-composer";

        Rule(block, form + " {").Should().Contain("display: flex;").And.Contain("flex-direction: row;");
        Rule(block, form + " > label:has(> textarea) {").Should().Contain("flex: 1 1 auto;").And.Contain("min-width: 0;");
        Rule(block, form + " > label > textarea {").Should().Contain("width: 100%;");
        var actions = Rule(block, form + " > .actions {");
        actions.Should().Contain("flex-direction: column;").And.Contain("flex: 0 0 auto;");
        // Send and Hide keep their size (elder mode or not): the fix never shrinks a button.
        block.Should().NotContain("min-height: 44px").And.NotContain("font-size");
    }

    const string Gate = Stage + ":has(> .interview-dock > .interview-gate-actions)";

    /// <summary>Comments are stripped, so the gate block is found from its stage selector backwards to its @media.</summary>
    static string GateBlock()
    {
        var css = Css();
        var at = css.IndexOf(Gate + " {", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0, "the gate grid rule should exist");
        var media = css.LastIndexOf("@media", at, StringComparison.Ordinal);
        return Block(css[media..], Media);
    }

    [Fact]
    public void Closing_transcript_gives_up_room_only_when_the_complete_notice_is_in_the_dock()
    {
        var rule = Rule(FoldBlock(), Stage + " > .interview-dock:has(> .interview-complete-notice) > .chat#interview-chat {");
        rule.Should().Contain("max-height: clamp(6rem, calc(100vh - 34.5rem), 18rem);");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closing_markup_puts_the_complete_notice_in_the_dock_above_the_transcript(bool elder)
    {
        var cut = RenderTyped(photo: false, elder);
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "interviewComplete", true);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();

        var dock = cut.Find(".interview-stage > #interview-dock");
        var kids = dock.Children.ToList();
        var notice = kids.FindIndex(k => k.ClassList.Contains("interview-complete-notice"));
        var chat = kids.FindIndex(k => k.Id == "interview-chat");
        notice.Should().BeGreaterThanOrEqualTo(0);
        chat.Should().BeGreaterThan(notice);
        dock.QuerySelector("#interview-type-composer .interview-hide-keyboard").Should().BeNull("Hide is not offered once the interview is complete");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Gate_markup_has_the_buttons_in_the_dock_between_the_transcript_and_the_composer(bool elder)
    {
        var cut = RenderGate(elder);
        var stage = cut.Find(".interview-live--typed > .interview-stage");
        stage.QuerySelector(":scope > .interview-stage-head").Should().NotBeNull();
        stage.QuerySelector(":scope > .interview-live-prefs").Should().NotBeNull();
        var dock = stage.QuerySelector(":scope > #interview-dock")!;
        var kids = dock.Children.Select(k => k.Id == "interview-chat" ? "chat" : k.ClassList.Contains("interview-gate-actions") ? "gate" : k.ClassList.Contains("interview-type-composer") ? "composer" : null).Where(x => x is not null).ToList();
        kids.Should().Equal("chat", "gate", "composer");
    }

    [Fact]
    public void Gate_stage_is_a_two_column_grid_with_the_buttons_in_the_left_column_and_transcript_and_composer_at_the_top_of_the_right()
    {
        var block = GateBlock();
        Regex.Matches(block, "@media").Should().HaveCount(1);

        var stage = Rule(block, Gate + " {");
        stage.Should().Contain("display: grid;").And.Contain("grid-template-columns: var(--side-col) minmax(0, 1fr);");
        Rule(block, Gate + " > .interview-stage-head {").Should().Contain("grid-column: 1 / -1;").And.Contain("grid-row: 1;");

        // Left column: gate buttons (moved up under the title row), prefs, extras, HUD.
        var left = block[block.IndexOf(Gate + " > .interview-live-prefs,", StringComparison.Ordinal)..];
        left = left[..left.IndexOf('}')];
        left.Should().Contain(Gate + " > .interview-dock > .interview-gate-actions {").And.Contain("grid-column: 1;");
        Rule(block, Gate + " > .interview-dock > .interview-gate-actions { order").Should().Contain("order: -1;");

        // Right column: everything else in the dock; transcript row 2, composer row 3.
        Rule(block, Gate + " > .interview-dock > :not(.interview-phone):not(.interview-recover):not(.interview-gate-actions) {").Should().Contain("grid-column: 2;");
        Rule(block, Gate + " > .interview-dock > .chat#interview-chat { grid-row").Should().Contain("grid-row: 2;");
        Rule(block, Gate + " > .interview-dock > form.interview-type-composer { grid-row").Should().Contain("grid-row: 3;");
        // The gate transcript keeps its usual height (no extra clamp in this block).
        block.Should().NotContain("max-height");

        var selectors = Regex.Matches(block, @"^\s{4}(\.interview-live[^{]*?)\s*[,{]\s*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value);
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(x => x.StartsWith(Gate) || x == Gate + " > *", "gate only, typed desktop, not the finish card");
        block.Should().NotContain("elder-mode", "#178: elder mode OFF gets the same gate layout");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Gate_grid_pins_the_new_reply_pill_in_the_transcript_cell_of_the_right_column(bool elder)
    {
        // Review note 13556: with only column 2 set, the #164 pill was auto-placed into a row below the tall left column.
        var cut = RenderGate(elder);
        var dock = cut.Find(".interview-stage > #interview-dock");
        var kids = dock.Children.ToList();
        var chat = kids.FindIndex(k => k.Id == "interview-chat");
        chat.Should().BeGreaterThanOrEqualTo(0);
        kids[chat + 1].Id.Should().Be("interview-new-reply", "the pill follows the transcript in the dock");

        var block = GateBlock();
        var pill = Rule(block, Gate + " > .interview-dock > #interview-new-reply {");
        pill.Should().Contain("grid-column: 2;").And.Contain("grid-row: 2;", "same cell as the transcript, never auto-placed");
        pill.Should().Contain("align-self: end;", "its 0-height wrapper sits on the transcript's bottom edge");
        Rule(block, Gate + " > .interview-dock > .chat#interview-chat { grid-row").Should().Contain("grid-row: 2;");
        // Pinned after the row assignments for the transcript and the composer, still inside the gate block.
        block.IndexOf(Gate + " > .interview-dock > #interview-new-reply {", StringComparison.Ordinal)
            .Should().BeGreaterThan(block.IndexOf(Gate + " > .interview-dock > form.interview-type-composer { grid-row", StringComparison.Ordinal));
    }

    [Fact]
    public void The_171_follow_up_block_is_still_last_and_the_new_blocks_sit_before_it()
    {
        var css = Css();
        var fold = css.IndexOf(Media + "\n    " + Stage + " {", StringComparison.Ordinal);
        css.IndexOf(Gate + " {", StringComparison.Ordinal).Should().BeGreaterThan(0);
        var gate = css.LastIndexOf("@media", css.IndexOf(Gate + " {", StringComparison.Ordinal), StringComparison.Ordinal);
        var last171 = css.IndexOf("@media (max-width: 359px) and (min-height: 501px) {\n    html.elder-mode .interview-live--typed form.interview-type-composer > .actions {", StringComparison.Ordinal);
        fold.Should().BeGreaterThan(0);
        gate.Should().BeGreaterThan(fold);
        last171.Should().BeGreaterThan(gate, "the #171 follow-up blocks must stay the last rules in app.css");
        // After the gate block only main's two #177 phone voice media blocks (merged from main) and then the two
        // #171 follow-up media blocks follow, so the #171 follow-up stays last.
        var after = css[(gate + GateBlock().Length)..];
        var medias = Regex.Matches(after, @"^@media[^{]*", RegexOptions.Multiline).Select(m => m.Value.Trim()).ToList();
        medias.Should().Equal(
            "@media (max-width: 900px) and (min-height: 501px)",
            "@media (max-width: 900px) and (max-height: 500px)",
            "@media (max-width: 359px) and (min-height: 501px)",
            "@media (max-width: 359px) and (min-height: 501px) and (max-height: 640px)");
        // The #164 New reply pill rules stay ahead of the #165 blocks.
        css.IndexOf(".chat-new-reply {", StringComparison.Ordinal).Should().BeInRange(1, fold - 1);
    }
}
