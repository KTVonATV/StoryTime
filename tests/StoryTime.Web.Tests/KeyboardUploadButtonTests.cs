using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #112: photo and file upload buttons must be reachable by keyboard. The shared FileButton
/// keeps the real file input in the tab order (visually hidden, never display:none / hidden) and
/// names it with the visible label text; /media, /settings and /interview render it.
/// </summary>
public class KeyboardUploadButtonTests : BunitContext
{
    public KeyboardUploadButtonTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        Services.AddScoped<SiteBrandState>();
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new StubHandler()) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
    }

    sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/libraries", StringComparison.OrdinalIgnoreCase) || path.Contains("photo-librar", StringComparison.OrdinalIgnoreCase))
            {
                var libs = new[]
                {
                    new PhotoLibraryDto("Local", true, false, null, null, null, null, null, false, null),
                    new PhotoLibraryDto("ApplePhotos", true, false, null, null, null, null, null, false, null),
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(libs)
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    static string Page(string name) =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", name));

    static void Set(object page, string field, object? value) =>
        page.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    static void AssertUploadInput(AngleSharp.Dom.IElement label, string text)
    {
        label.ClassList.Should().Contain("btn").And.Contain("file-button");
        label.QuerySelector(".file-button__text")!.TextContent.Trim().Should().Be(text);
        var inputs = label.QuerySelectorAll("input[type=file]");
        inputs.Should().HaveCount(1);
        var input = inputs[0];
        input.HasAttribute("hidden").Should().BeFalse("a hidden input is removed from the tab order");
        input.HasAttribute("disabled").Should().BeFalse();
        var tabindex = input.GetAttribute("tabindex");
        (tabindex is null || int.Parse(tabindex) >= 0).Should().BeTrue("the input must stay in the tab order");
        input.GetAttribute("role").Should().Be("button");
        // The input is inside its <label>, so the visible text is its accessible name.
        label.LocalName.Should().Be("label");
    }

    [Fact]
    public void Media_page_renders_a_keyboard_reachable_upload()
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<MediaPage>();
        cut.WaitForAssertion(() => cut.FindAll("label.file-button").Should().HaveCount(1));
        var label = cut.Find("label.file-button");
        AssertUploadInput(label, "Upload from this device");
        label.ClassList.Should().Contain("secondary");
        label.QuerySelector("input[type=file]")!.HasAttribute("multiple").Should().BeTrue();
        cut.FindAll("input[type=file][hidden]").Should().BeEmpty();

    }

    [Theory]
    [InlineData("secondary")]
    [InlineData(null)]
    public void FileButton_renders_a_focusable_file_input_with_button_role_named_by_its_label(string? cssClass)
    {
        var cut = Render<FileButton>(p => p
            .Add(x => x.Secondary, cssClass is not null)
            .Add(x => x.Accept, "image/*")
            .Add(x => x.Multiple, true)
            .AddChildContent("Upload from this device"));
        var label = cut.Find("label.file-button");
        AssertUploadInput(label, "Upload from this device");
        if (cssClass is not null) label.ClassList.Should().Contain(cssClass);
        var input = label.QuerySelector("input[type=file]")!;
        input.GetAttribute("accept").Should().Be("image/*");
        input.HasAttribute("multiple").Should().BeTrue();
    }

    [Theory]
    [InlineData("showPhotoPicker", "Choose or take a photo")]
    [InlineData("showImportPanel", "Choose a file")]
    public void Interview_photo_and_import_panels_render_a_keyboard_reachable_upload(string flag, string text)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, flag, true);
            typeof(Microsoft.AspNetCore.Components.ComponentBase)
                .GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();

        var labels = cut.FindAll("label.file-button").Where(l => l.TextContent.Trim() == text).ToList();
        labels.Should().HaveCount(1);
        AssertUploadInput(labels[0], text);
        cut.FindAll("input[type=file][hidden]").Should().BeEmpty();
    }

    [Theory]
    [InlineData("MediaPage.razor", 1)]
    [InlineData("Settings.razor", 2)]
    [InlineData("Interview.razor", 2)]
    public void Upload_pages_use_the_shared_FileButton_and_no_hidden_file_input(string page, int expected)
    {
        var src = Page(page);
        System.Text.RegularExpressions.Regex.Matches(src, "<FileButton ").Count.Should().Be(expected);
        src.Should().NotContain("<InputFile", "raw InputFile labels hid the input from the tab order");
    }

    [Fact]
    public void Css_hides_the_input_visually_only_and_draws_a_focus_ring_on_the_label()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var input = Block(css, "label.file-button > input.file-button__input");
        input.Should().Contain("opacity: 0;").And.NotContain("display: none").And.NotContain("visibility: hidden");

        var ring = Block(css, "label.file-button:has(> input.file-button__input:focus-visible) {");
        ring.Should().Contain("outline: 3px solid var(--accent);");

        // #171's final two narrow-phone blocks stay last in app.css.
        css.LastIndexOf("/* For #112", StringComparison.Ordinal)
            .Should().BeLessThan(css.LastIndexOf("/* For #171 follow-up", StringComparison.Ordinal));
    }

    [Fact]
    public void Css_keeps_keyboard_focus_above_the_fixed_bottom_nav_on_phones()
    {
        // Follow-up to #112 (QA note 15771): on phone portrait a Tab-focused upload button could sit
        // behind the fixed bottom nav. The viewport scroll area and every focusable control keep the
        // bottom nav height plus the focus ring clear wherever the bottom nav is rendered.
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var marker = css.IndexOf("/* Follow-up to #112 (QA note 15771)", StringComparison.Ordinal);
        marker.Should().BeGreaterThan(-1);

        var media = css.IndexOf("@media (max-width: 900px) {", marker, StringComparison.Ordinal);
        media.Should().BeGreaterThan(marker);
        var block = css[media..css.IndexOf("\n}\n", media, StringComparison.Ordinal)];

        block.Should().Contain("html {");
        block.Should().Contain("scroll-padding-bottom: calc(6rem + env(safe-area-inset-bottom, 0px));");
        block.Should().Contain("scroll-margin-bottom: calc(6rem + env(safe-area-inset-bottom, 0px));");

        // Focusable controls, including the visually hidden file input inside label.file-button, but not the nav's own items.
        var controls = block[block.IndexOf("body :is(", StringComparison.Ordinal)..];
        foreach (var tag in new[] { "a[href]", "button", "input", "select", "textarea" })
            controls.Should().Contain(tag);
        controls.Should().Contain(":not(.mobile-bottom-nav *)");

        // The clearance (6rem = 96px, 113px in elder mode) exceeds the ~66px bottom nav plus the 5px ring.
        // The rules sit before #171's final two narrow-phone blocks, which stay last in app.css.
        marker.Should().BeLessThan(css.LastIndexOf("/* For #171 follow-up", StringComparison.Ordinal));
        css.TrimEnd().Should().EndWith("}");
        var lastMedia = css.LastIndexOf("@media", StringComparison.Ordinal);
        css[lastMedia..].Should().StartWith("@media (max-width: 359px)");
    }

    static string Block(string css, string selector)
    {
        var start = css.IndexOf(selector, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, $"selector {selector} should exist");
        var end = css.IndexOf('}', start);
        return css[start..end];
    }
}
