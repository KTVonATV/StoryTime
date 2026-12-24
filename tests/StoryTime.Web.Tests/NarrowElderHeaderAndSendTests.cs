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
/// Follow-up to #171 (QA note 13392): on narrow portrait phones (320-359px wide) with elder mode on, "Send" broke
/// mid-word ("Se / nd") and the header row clipped "Continue talkin|" / "Read alo|". Layout is measured in the
/// offline replica (see the MR); these tests pin the markup the rules rely on and the scope of the CSS.
/// </summary>
public class NarrowElderHeaderAndSendTests : BunitContext
{
    public NarrowElderHeaderAndSendTests()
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

    IRenderedComponent<Interview> RenderTyped()
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "elderMode", true);
            Set(cut.Instance, "micSessionLive", true);
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Photo: Cottage", "Active", "Seed", false, null, null, null,
            [
                new ConversationTurnDto(1, "assistant", "Tell me about this picture.", DateTimeOffset.UtcNow),
                new ConversationTurnDto(2, "user", "Our cottage by the lake.", DateTimeOffset.UtcNow),
            ]));
            Set(cut.Instance, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    [Fact]
    public void Send_and_Hide_are_the_only_children_of_the_composer_actions_column_and_Send_is_one_word()
    {
        var cut = RenderTyped();

        var actions = cut.Find("#interview-type-composer > .actions");
        actions.Children.Select(c => c.TextContent.Trim()).Should().Equal("Send", "Hide");
        actions.Children[0].GetAttribute("type").Should().Be("submit");
        actions.Children[1].ClassList.Should().Contain("interview-hide-keyboard");
    }

    [Fact]
    public void Header_buttons_and_the_prefs_row_keep_their_labels_and_classes_the_rules_target()
    {
        var cut = RenderTyped();

        cut.Find(".interview-stage-head > .actions").Children.Select(c => c.TextContent.Trim())
            .Should().Contain(["Another picture", "Continue talking", "I'm done", "Save for later"]);
        cut.FindAll(".interview-stage-head > .actions > .btn").Should().HaveCount(4);
        cut.Find(".interview-live-prefs").Children.Select(c => c.TextContent.Trim())
            .Should().Equal("Elder mode", "Captions", "Read aloud", "Settings");
    }

    // --- CSS source checks (layout itself is measured in the replica; see the MR) ---

    static string Css() => Regex.Replace(
        File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

    static string Block(string css, string start)
    {
        var idx = css.IndexOf(start, StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, $"expected block {start}");
        var end = css.IndexOf("\n}\n", idx, StringComparison.Ordinal);
        return css[idx..(end + 3)];
    }

    static string Rule(string block, string selector)
    {
        var idx = block.IndexOf(selector + " {", StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selector}");
        return block[idx..(block.IndexOf('}', idx) + 1)];
    }

    const string Typed = "html.elder-mode .interview-live--typed";

    [Fact]
    public void Send_stays_on_one_line_in_a_content_sized_column_below_360px_with_elder_on()
    {
        var block = Block(Css(), $"@media (max-width: 359px) and (min-height: 501px) {{\n    {Typed} form.interview-type-composer > .actions {{");

        var col = Rule(block, $"{Typed} form.interview-type-composer > .actions");
        col.Should().Contain("flex: 0 0 auto").And.Contain("max-width: none");

        var btn = Rule(block, $"{Typed} form.interview-type-composer > .actions .btn");
        btn.Should().Contain("white-space: nowrap").And.Contain("flex-shrink: 0").And.Contain("overflow-wrap: normal");

        var send = Rule(block, $"{Typed} form.interview-type-composer > .actions > .btn[type=\"submit\"]");
        send.Should().Contain("padding-left: 0.6rem").And.Contain("padding-right: 0.6rem");
        // The 44px target comes from the existing elder composer rule, which this block does not override.
        block.Should().NotContain("min-height: 3");
    }

    [Fact]
    public void Header_buttons_wrap_between_words_and_the_prefs_row_wraps_instead_of_clipping()
    {
        var block = Block(Css(), $"@media (max-width: 359px) and (min-height: 501px) {{\n    {Typed} form.interview-type-composer > .actions {{");

        var head = Rule(block, $"{Typed} .interview-stage > .interview-stage-head > .actions .btn");
        head.Should().Contain("white-space: normal").And.Contain("overflow-wrap: normal").And.Contain("min-height: 44px");
        head.Should().NotContain("overflow-wrap: anywhere").And.NotContain("word-break");

        Rule(block, $"{Typed} .interview-stage > .interview-live-prefs").Should().Contain("flex-wrap: wrap");
    }

    [Fact]
    public void The_new_rules_are_scoped_to_elder_mode_below_360px_portrait_so_360_and_wider_landscape_and_desktop_are_unchanged()
    {
        var css = Css();
        var start = css.IndexOf($"@media (max-width: 359px) and (min-height: 501px) {{\n    {Typed} form.interview-type-composer > .actions {{", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var tail = css[start..];

        // Every selector in the follow-up blocks starts with html.elder-mode, and they are the last rules in the file.
        var selectors = Regex.Matches(tail, @"^\s{4}([^\s@}][^{]*)\{", RegexOptions.Multiline).Select(m => m.Groups[1].Value.Trim());
        selectors.Should().OnlyContain(s => s.StartsWith("html.elder-mode "));
        tail.Should().Contain("@media (max-width: 359px) and (min-height: 501px) and (max-height: 640px) {");
        tail.Should().NotContain("max-width: 360px").And.NotContain("max-height: 500px").And.NotContain("min-width");
    }
}
