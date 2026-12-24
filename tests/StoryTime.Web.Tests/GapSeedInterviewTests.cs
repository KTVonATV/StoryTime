using FluentAssertions;

namespace StoryTime.Web.Tests;

/// <summary>
/// Coverage Next navigates to /interview?start=true&amp;gapId=… and must open Aria
/// on that gap's prompt — not the photo-led "Who is in this picture…" path.
/// </summary>
public class GapSeedInterviewTests
{
    [Fact]
    public void Coverage_Next_path_includes_gapId_and_start()
    {
        var coverage = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Coverage.razor"));
        coverage.Should().Contain("StartGapInterviewAsync");
        coverage.Should().Contain("gapId=");
        coverage.Should().Contain("AskNext");

        var gapEntity = File.ReadAllText(Path.Combine(
            RepoRoot(), "src", "StoryTime.Domain", "Entities", "KnowledgeGap.cs"));
        gapEntity.Should().Contain("/interview?start=true&gapId=");
    }

    [Fact]
    public void Interview_gapId_seed_wins_over_photo_led_auto_start()
    {
        var interview = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));

        interview.Should().Contain("[SupplyParameterFromQuery(Name = \"gapId\")]");
        interview.Should().Contain("bool SeededStart => SeedTopics.Count > 0 || GapIdQuery is not null");
        interview.Should().Contain("LoadGapSeedAsync");
        interview.Should().Contain("gapOpeningPrompt");

        // Auto-start with a seed uses Interview mode, but photo-led only when NOT seeded.
        interview.Should().Contain("if (SeededStart)");
        interview.Should().Contain("StartInterviewCore(AriaStoryMode.Interview)");
        interview.Should().Contain("mode is AriaStoryMode.Interview && !SeededStart");

        // Explicit Photo mode still works; Type forceTyped keeps photoLed false.
        interview.Should().Contain("var photoLed = !forceTyped && (mode is AriaStoryMode.Photo");
        interview.Should().Contain("StartInterviewCore(AriaStoryMode.Photo)");

        // Opening question: gap prompt before photo "Who is in this picture…"
        var gapIdx = interview.IndexOf("_ when !string.IsNullOrWhiteSpace(gapOpeningPrompt) => gapOpeningPrompt!", StringComparison.Ordinal);
        var photoIdx = interview.IndexOf("_ when currentPhoto is not null =>", StringComparison.Ordinal);
        gapIdx.Should().BeGreaterThan(0);
        photoIdx.Should().BeGreaterThan(gapIdx);

        // Follow-ups must not pull photo-plan questions unless a picture is prompting.
        interview.Should().Contain("PhotoPlanActive");
        interview.Should().Contain("PhotoPlanActive && !SeededStart && plan?.Questions is { Count: > 0 }");
        // Type / non-photo clears the preloaded photo plan even without a gap seed.
        interview.Should().Contain("plan = null");
        interview.Should().Contain("Type / non-photo");
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(WebContentRoot.Find());
        return dir.Parent!.Parent!.FullName;
    }
}
