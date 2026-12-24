using FluentAssertions;

namespace StoryTime.Web.Tests;

public class MultimodalElderModeTests
{
    static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { WebContentRoot.Find() }.Concat(parts).ToArray()));

    [Fact]
    public void Home_and_Interview_offer_equal_mode_chooser_without_last_resort_copy()
    {
        var home = Read("Components", "Pages", "Home.razor");
        home.Should().NotContain("last resort");
        home.Should().NotContain("only if you cannot record");
        home.Should().Contain("capture-mode-chooser");
        home.Should().Contain("/interview?mode=type");
        home.Should().Contain("/interview?mode=photo");
        home.Should().Contain("/interview?mode=import");
        home.Should().Contain("mode=talk");

        var interview = Read("Components", "Pages", "Interview.razor");
        interview.Should().NotContain("Prefer to type instead?");
        interview.Should().Contain("capture-mode-chooser");
        interview.Should().Contain("ChooseModeAsync");
        interview.Should().Contain("Elder mode");
        interview.Should().Contain("interview-captions");
        interview.Should().Contain("CaptionsEnabled");
        interview.Should().Contain("ReadAloudEnabled");
        interview.Should().Contain("OnImportFileSelected");
        interview.Should().Contain("OnPhotoFileSelected");
        interview.Should().Contain("StartTypeModeAsync");
        interview.Should().Contain("StartInterviewCore(AriaStoryMode.Interview)");
        interview.Should().Contain("Resume saved session");
        interview.Should().Contain("session in progress");
        interview.Should().NotContain("session InProgress");
        var startType = interview[interview.IndexOf("async Task StartTypeModeAsync()")..interview.IndexOf("async Task StartPhotoWithSelectionAsync()")];
        startType.Should().NotContain("BeginGateAsync");
        startType.Should().Contain("preferredMode = \"type\"");
        interview.Should().Contain("Continue last session");
        interview.Should().Contain("LooksLikeStoryStart");
        var beginGate = interview[interview.IndexOf("async Task BeginGateAsync")..interview.IndexOf("void AppendGateTurn")];
        beginGate.Should().Contain("StartInterviewCore(AriaStoryMode.Interview)");
    }

    [Fact]
    public void Settings_exposes_elder_mode_and_accessibility()
    {
        var settings = Read("Components", "Pages", "Settings.razor");
        settings.Should().Contain("settings#accessibility");
        settings.Should().Contain("or \"accessibility\"");
        settings.Should().Contain("Elder mode");
        settings.Should().Contain("elderMode");
        settings.Should().Contain("captions");
        settings.Should().Contain("readAloud");
        settings.Should().Contain("storytimeSetElderMode");
    }

    [Fact]
    public void App_defines_elder_mode_helper()
    {
        var app = Read("Components", "App.razor");
        app.Should().Contain("storytimeSetElderMode");
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain("html.elder-mode");
        css.Should().Contain("capture-mode-chooser");
        css.Should().Contain("interview-captions");
    }

    [Fact]
    public void Capture_mode_chooser_css_is_not_swallowed_by_unclosed_landing_rule()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        var bandIdx = css.IndexOf(".shell.landing .stage > .landing-band", StringComparison.Ordinal);
        bandIdx.Should().BeGreaterThan(0);
        var chooserIdx = css.IndexOf(".capture-mode-chooser", bandIdx, StringComparison.Ordinal);
        chooserIdx.Should().BeGreaterThan(bandIdx);
        var between = css[bandIdx..chooserIdx];
        between.Should().Contain("}");
        css.Should().Contain("grid-template-columns: 1fr");
        css.Should().Contain("min-height: 4.5rem");
        css.Should().Contain("appearance: none");
    }
}
