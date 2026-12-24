using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #169 (follow-up to #158; QA notes 13230 and 13256). Source checks only: layout and the offline behaviour are
/// measured in offline replicas, not here.
/// </summary>
public class FinishCardOfflineCueTests
{
    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
    static string Js() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "finish-card.js"));

    static string FinishCard()
    {
        var razor = Razor();
        var start = razor.IndexOf("id=\"finish-card\"", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var end = razor.IndexOf("finish-card-actions", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return razor[start..end];
    }

    static string Rule(string css, string selector)
    {
        var i = css.IndexOf(selector + " {", StringComparison.Ordinal);
        i.Should().BeGreaterThan(-1, $"rule for {selector}");
        var j = css.IndexOf('}', i);
        return css[i..(j + 1)];
    }

    [Fact]
    public void The_card_is_the_only_live_region_the_offline_note_and_online_cue_are_plain_text_inside_it()
    {
        var card = FinishCard();
        Regex.Matches(card, "role=\"status\"").Count.Should().Be(1, "a nested role=\"status\" announces the note twice");
        card.Should().StartWith("id=\"finish-card\" role=\"status\"");
        card.Should().Contain("finish-card-offline\">You're offline — your story is not saved yet.</p>");
        card.Should().Contain("<p class=\"story-saved-card__online finish-card-online\">You're back online.</p>");
    }

    [Fact]
    public void Back_online_cue_sits_after_the_offline_note_and_above_the_buttons_and_the_lede_is_a_class()
    {
        var card = FinishCard();
        card.Should().Contain("<p class=\"finish-card-lede\">We didn’t catch a story this time.");
        var offline = card.IndexOf("finish-card-offline", StringComparison.Ordinal);
        var online = card.IndexOf("finish-card-online", StringComparison.Ordinal);
        offline.Should().BeGreaterThan(0);
        online.Should().BeGreaterThan(offline);
    }

    [Fact]
    public void Css_hides_the_cue_by_default_swaps_the_lede_and_dims_save_while_offline_without_touching_the_end_of_the_file()
    {
        var css = Css();
        Rule(css, ".finish-card-online").Should().Contain("display: none;");
        Rule(css, "body.storytime-back-online .finish-card-online").Should().Contain("display: block;");
        css.Should().Contain("body.storytime-offline .finish-card-lede,\nbody.storytime-back-online .finish-card-lede { display: none; }");
        var save = Rule(css, ".finish-card-save[aria-disabled=\"true\"]");
        save.Should().Contain("opacity: 0.55;").And.Contain("cursor: not-allowed;");
        save.Should().NotContain("pointer-events", "Save is dimmed, not blocked: the tap still reaches finish-card.js");

        var note = css.IndexOf("body.storytime-offline .finish-card-offline { display: block; }", StringComparison.Ordinal);
        var cue = css.IndexOf(".finish-card-online { display: none; }", StringComparison.Ordinal);
        note.Should().BeGreaterThan(0);
        cue.Should().BeGreaterThan(note);
        css.Length.Should().BeGreaterThan(cue + 2000, "the #169 block sits next to the offline-note rules, not at the end of app.css");
    }

    [Fact]
    public void Script_disables_save_offline_without_queueing_and_shows_a_timed_back_online_cue_when_the_connection_returns()
    {
        var js = Js();
        js.Should().Contain("storytime-back-online");
        js.Should().Contain("BACK_ONLINE_MS = 4000");
        js.Should().Contain("setAttribute(\"aria-disabled\", \"true\")");
        js.Should().Contain("removeAttribute(\"aria-disabled\")");
        js.Should().Contain("save.disabled = true", "Save is really disabled offline, so a tap does nothing and is not queued");
        js.Should().Contain("save.disabled = false");
        js.Should().Contain("hasAttribute(\"data-busy\")", "a save in flight keeps Blazor's own disabled");
        js.Should().Contain("wasOffline && c", "the cue only shows when the card is open and the connection came back");
        js.Should().Contain("setTimeout(clearBackOnline, BACK_ONLINE_MS)");
        js.Should().NotContain("preventDefault", "a Save tap while offline is not blocked or faked");
    }

    [Fact]
    public void Script_keeps_the_chat_pinned_to_its_newest_bubble_when_the_cards_line_hides_and_returns_and_is_instant()
    {
        var js = Js();
        js.Should().Contain("function keepChatPinned(change)");
        js.Should().Contain("getElementById(\"interview-chat\")");
        js.Should().Contain("scrollTo({ top: chat.scrollHeight, behavior: \"auto\" })", "instant, so reduced motion is respected");
        js.Should().Contain("keepChatPinned(() => document.body.classList.toggle(\"storytime-offline\", off))");
        js.Should().Contain("keepChatPinned(() => document.body.classList.add(\"storytime-back-online\"))");
        js.Should().Contain("keepChatPinned(() => document.body.classList.remove(\"storytime-back-online\"))");
        Regex.Matches(js, "classList\\.(add|remove|toggle)\\(\"storytime-(offline|back-online)\"").Count
            .Should().Be(3, "no unpinned class change that resizes the card");
        js.Should().Contain("const atBottom = !!chat && chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;");
        js.Should().Contain("if (atBottom) chat.scrollTo");
    }

    [Fact]
    public void Scroll_into_view_respects_prefers_reduced_motion_and_the_unused_note_helper_is_gone()
    {
        var js = Js();
        js.Should().Contain("prefers-reduced-motion: reduce");
        js.Should().Contain("behavior: reduce ? \"auto\" : \"smooth\"");
        js.Should().NotContain("behavior: \"smooth\"");
        Regex.IsMatch(js, @"\bnote\s*\(").Should().BeFalse("the unused note() helper was removed");
        Regex.IsMatch(js, @"\bconst note\b").Should().BeFalse();
    }
}
