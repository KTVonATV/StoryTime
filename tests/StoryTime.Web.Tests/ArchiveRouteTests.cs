using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

public class ArchiveRouteTests : BunitContext
{
    public ArchiveRouteTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
    }

    [Fact]
    public void Logged_out_archive_uses_returnurl_archive_not_settings()
    {
        var path = Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Archive.razor");
        File.Exists(path).Should().BeTrue();
        var source = File.ReadAllText(path);

        source.Should().NotContain("NavigateTo(\"/settings#archives\"");
        source.Should().NotContain("EscapeDataString(\"/settings#archives\")");
        source.Should().NotContain("ReturnUrl=\" + Uri.EscapeDataString(\"/settings");
        source.Should().NotContain("/login?ReturnUrl=\" + Uri.EscapeDataString(\"/settings#archives\")");
        source.Should().Contain("internal const string ReturnPath = \"/archive\";");
        source.Should().Contain("<ArchiveGate");
        source.Should().NotContain("Nav.NavigateTo");

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/archive");

        var cut = Render<Archive>();
        cut.Markup.Should().Contain(ArchiveGate.DefaultSignInPrompt);
        var signIn = cut.Find("a.btn:not(.secondary)");
        signIn.GetAttribute("href").Should().Be("/login?ReturnUrl=%2Farchive");
        var create = cut.Find("a.btn.secondary");
        create.GetAttribute("href").Should().Be("/register");
    }
}
