using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// !102 review note 12885: renders the real Interview page with bUnit (no browser) in the typed
/// state and checks the DOM structure the typed-phone CSS relies on: the finish card, error,
/// "Saving your story…" progress and photo sit inside one .interview-stage-extras wrapper that
/// comes BEFORE the dock (chat + composer), the composer is gone while the finish card shows,
/// and the wrapper is a direct child of .interview-stage so the layout rules can size it.
/// Layout itself (heights, overlap) needs a browser; see the MR note for the live measurements.
/// </summary>
public class InterviewTypedPhoneRenderTests : BunitContext
{
    public InterviewTypedPhoneRenderTests()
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
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    IRenderedComponent<Interview> RenderTyped(Action<Interview> state)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            state(cut.Instance);
            var sh = typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            sh.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static void Set(Interview page, string field, object? value) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    [Fact]
    public void Finish_card_save_error_and_progress_render_in_the_extras_wrapper_before_the_dock_and_the_composer_is_hidden()
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", true);
            Set(p, "showDiscardCard", true);
            Set(p, "busyComplete", true);
            Set(p, "startError", "Could not save that story. Try again.");
        });

        var stage = cut.Find(".interview-stage");
        var kids = stage.Children.Select(c => c.ClassList.FirstOrDefault() ?? c.LocalName).ToList();
        var extrasIdx = kids.IndexOf("interview-stage-extras");
        var dockIdx = kids.IndexOf("interview-dock");
        extrasIdx.Should().BeGreaterThan(kids.IndexOf("interview-live-prefs"));
        dockIdx.Should().BeGreaterThan(extrasIdx, "the extras wrapper (finish card, error, progress) comes before the dock");
        kids.Should().NotContain("story-saved-card", "the finish card is inside the extras wrapper, not a stage child");

        var extras = stage.Children.Single(c => c.ClassList.Contains("interview-stage-extras"));
        extras.QuerySelector(".story-saved-card").Should().NotBeNull();
        extras.QuerySelector(".story-saved-card")!.QuerySelectorAll("button").Select(b => b.TextContent.Trim())
            .Should().Contain("Discard").And.Contain(t => t.StartsWith("Saving") || t.StartsWith("Save what we have"));
        extras.QuerySelector(".pane-progress").Should().NotBeNull();
        extras.QuerySelector("p.error")!.TextContent.Should().Contain("Could not save");

        // The finish card means the user is done: no composer or Send in the dock.
        cut.FindAll("#interview-type-composer").Should().BeEmpty();
        stage.Children.Single(c => c.ClassList.Contains("interview-dock")).QuerySelector("#interview-chat").Should().NotBeNull();
    }

    [Fact]
    public void Without_the_finish_card_the_dock_keeps_the_chat_and_the_composer()
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", true);
        });

        cut.FindAll(".story-saved-card").Should().BeEmpty();
        cut.Find(".interview-stage-extras").Should().NotBeNull();
        var dock = cut.Find(".interview-dock");
        dock.QuerySelector("#interview-chat").Should().NotBeNull();
        dock.QuerySelector("#interview-type-composer button[type=submit]").Should().NotBeNull();
    }

    [Fact]
    public void Photo_and_photo_panel_render_in_the_extras_wrapper_above_the_dock_and_send_stays_in_the_dock()
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", true);
            Set(p, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
        });

        var stage = cut.Find(".interview-stage");
        var extras = stage.Children.Single(c => c.ClassList.Contains("interview-stage-extras"));
        extras.QuerySelector("figure.interview-photo").Should().NotBeNull();
        extras.QuerySelector(".photo-inference-panel").Should().NotBeNull();
        var dock = stage.Children.Single(c => c.ClassList.Contains("interview-dock"));
        dock.QuerySelector("#interview-type-composer button[type=submit]").Should().NotBeNull();
        // Neither the photo nor the panel is a direct stage child (they would not get natural height / scroll).
        stage.Children.Select(c => c.ClassList.FirstOrDefault()).Should().NotContain("interview-photo").And.NotContain("photo-inference-panel");
    }

    /// <summary>
    /// Review note 12891: the order: 1 that puts the finish card back after the dock was only for
    /// non-typed sessions, so a typed desktop session (dock is display: contents) showed the card
    /// above the HUD and transcript. And in landscape the extras wrapper took the left column even
    /// when it held nothing visible. bUnit has no layout engine, so this renders the page to check
    /// the structure and reads the CSS rules that place it.
    /// </summary>
    [Fact]
    public void Finish_card_is_ordered_after_the_dock_on_desktop_typed_and_landscape_collapses_an_empty_extras_area()
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", true);
            Set(p, "showDiscardCard", true);
        });
        cut.Find(".interview-live--typed").Should().NotBeNull();
        var extras = cut.Find(".interview-stage-extras");
        extras.QuerySelector(".story-saved-card").Should().NotBeNull();

        var css = System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);

        // Desktop typed: min-width 901px gives the card order 1 (back after the dock).
        var desktop = css.IndexOf("@media (min-width: 901px) {", StringComparison.Ordinal);
        desktop.Should().BeGreaterThan(0);
        var block = css[desktop..(css.IndexOf("\n}", css.IndexOf('}', desktop)) + 2)];
        block.Should().Contain(".interview-live--typed .interview-stage-extras > .story-saved-card");
        block.Should().Contain("order: 1;");

        // Landscape: an extras wrapper with only the (hidden) status line/captions is not drawn,
        // and the dock spans both columns.
        css.Should().Contain(".interview-live--typed .interview-stage > .interview-stage-extras:not(:has(> :not(.interview-status):not(.interview-captions)))");
        css.Should().Contain(".interview-live--typed .interview-stage > .interview-stage-extras:has(> :not(.interview-status):not(.interview-captions)) ~ .interview-dock");
    }
}
