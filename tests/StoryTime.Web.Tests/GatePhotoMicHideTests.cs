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
/// For #175: portrait phones 360-430 wide, in the gate with a photo and a mic error, the dock (overflow: hidden)
/// was shorter than its content and clipped Hide (360x740 elder ON 0/44px, 390x844 elder ON 21/44px, 360x740
/// elder OFF 24/44px). bUnit checks the real gate markup matches the fix's selectors; CSS source checks pin the
/// scope. Layout is measured in the offline replica (see the MR).
/// </summary>
public class GatePhotoMicHideTests : BunitContext
{
    const string MicMessage = "This site is blocked from the microphone. Use the lock icon in the address bar or your system privacy settings, then tap Continue talking.";

    const string DockSelector = ".interview-live--typed .interview-stage:has(> .interview-stage-extras > .interview-photo):has(> .interview-dock > .interview-gate-actions) > .interview-dock:has(> .interview-mic-chip-wrap)";
    const string ThumbSelector = "html.elder-mode .interview-live--typed .interview-stage:has(> .interview-dock > .interview-gate-actions):has(> .interview-dock > .interview-mic-chip-wrap) > .interview-stage-extras .interview-photo img";
    const string DockMedia = "@media (min-width: 360px) and (max-width: 430px) and (min-height: 700px) {";
    const string ThumbMedia = "@media (min-width: 360px) and (max-width: 430px) and (min-height: 700px) and (max-height: 799px) {";

    public GatePhotoMicHideTests()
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

    IRenderedComponent<Interview> RenderGate(bool photo, string? error)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            var p = cut.Instance;
            Set(p, "showTypeReply", true);
            Set(p, "micSessionLive", true);
            Set(p, "inGate", true);
            Set(p, "gateChoosingSession", true);
            Set(p, "resumable", new ConversationDto(Guid.NewGuid(), "Photo: Cottage", "Active", "Seed", false, null, null, null, []));
            if (photo)
                Set(p, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
            Set(p, "startError", error);
            Set(p, "startErrorIsMic", error is not null);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(p, null);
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

    static string Rule(string block, string selector)
    {
        var at = block.IndexOf(selector, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0, $"{selector} should be in the block");
        var open = block.IndexOf('{', at);
        return block[open..(block.IndexOf('}', open) + 1)];
    }

    [Fact]
    public void Gate_with_photo_and_mic_error_renders_the_structure_the_fix_targets()
    {
        var cut = RenderGate(photo: true, error: MicMessage);

        var stage = cut.Find(".interview-stage");
        stage.QuerySelector(":scope > .interview-stage-extras > figure.interview-photo").Should().NotBeNull();
        var dock = cut.Find(".interview-stage > #interview-dock.interview-dock");
        dock.QuerySelector(":scope > .interview-gate-actions").Should().NotBeNull();
        dock.QuerySelector(":scope > .interview-mic-chip-wrap > button.interview-mic-chip").Should().NotBeNull();
        dock.QuerySelector(":scope > #interview-type-composer button[type=submit]")!.TextContent.Trim().Should().Be("Send");
        dock.QuerySelector(":scope > #interview-type-composer .interview-hide-keyboard")!.TextContent.Trim().Should().Be("Hide");
        var gate = dock.QuerySelectorAll(":scope > .interview-gate-actions .btn").Select(b => b.TextContent.Trim()).ToList();
        gate.Should().Equal("Continue last session", "Start a new one");
    }

    [Fact]
    public void Gate_without_a_mic_error_has_no_chip_so_the_fix_does_not_apply_there()
    {
        // #176 covers the gate with a photo and no mic error separately.
        var cut = RenderGate(photo: true, error: null);
        cut.FindAll("#interview-dock > .interview-mic-chip-wrap").Should().BeEmpty();
        cut.FindAll("#interview-dock > .interview-gate-actions").Should().HaveCount(1);
    }

    [Fact]
    public void Dock_takes_its_content_height_only_in_the_portrait_360_to_430_gate_with_photo_and_chip()
    {
        var block = Block(Css(), DockMedia);
        var rule = Rule(block, DockSelector + " {");
        // The usual floor stays the size (so the chat keeps its room where it fits); the content height is the minimum.
        rule.Should().Contain("flex: 1 0 max(9.5rem, 30dvh);").And.Contain("min-height: min-content;");
        // The dock still clips; it is never allowed to overflow onto the nav.
        rule.Should().NotContain("overflow");
        // Only one rule in this block.
        Regex.Matches(block, @"\{").Count.Should().Be(2);
    }

    [Fact]
    public void Elder_thumbnail_is_only_on_shorter_phones_and_keeps_a_visible_photo()
    {
        var block = Block(Css(), ThumbMedia);
        var rule = Rule(block, ThumbSelector + ",");
        rule.Should().Contain("max-height: min(4rem, 9dvh);");
        block.Should().Contain(".interview-photo .interview-photo-fallback {");
        block.Should().NotContain("display: none");
    }

    [Fact]
    public void Fix_does_not_touch_narrow_phones_landscape_or_the_existing_gate_rules()
    {
        var css = Css();
        // Narrow phones keep the #171 rules, which end at 359px; the new blocks start at 360px.
        css.Should().Contain("@media (max-width: 359px) and (min-height: 501px) {\n    .interview-live--typed .interview-stage:has(> .interview-dock > .interview-mic-chip-wrap) {");
        // The !115 portrait gate spacing rule stays.
        css.Should().Contain("> .interview-dock:has(> .interview-mic-chip-wrap) > .interview-gate-actions {\n        margin-top: 0;\n        gap: 0.2rem;");
        // The new selectors appear only in the two #175 blocks.
        Regex.Matches(css, Regex.Escape(DockSelector)).Count.Should().Be(1);
        Regex.Matches(css, Regex.Escape(ThumbSelector)).Count.Should().Be(1);
        Block(css, DockMedia).Should().NotContain("max-height: 500px");
    }
}
