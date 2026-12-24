using FluentAssertions;
using StoryTime.Application;
using StoryTime.Domain.Entities;

namespace StoryTime.Application.Tests;

public class ExtractedFactQualityTests
{
    [Theory]
    [InlineData("None stated", 0.8)]
    [InlineData("Organization · None stated", 0.8)]
    [InlineData("Clear Lake", 0)]
    [InlineData("n/a", 0.5)]
    [InlineData("", 0.9)]
    public void Drops_empty_and_zero_confidence_noise(string statement, double confidence) =>
        ExtractedFactQuality.IsUseful(statement, confidence).Should().BeFalse();

    [Fact]
    public void Keeps_real_claims()
    {
        ExtractedFactQuality.IsUseful("Place · Clear Lake", 0.8).Should().BeTrue();
        var fact = ExtractedFact.Create(Guid.NewGuid(), Guid.NewGuid(), "Person", "Jordan Lee", 1);
        ExtractedFactQuality.IsUseful(fact).Should().BeTrue();
    }

    [Fact]
    public void Dedupes_same_type_and_normalized_statement()
    {
        ExtractedFactQuality.DedupeKey("Place", "Clear Lake")
            .Should().Be(ExtractedFactQuality.DedupeKey("place", "  Clear   Lake  "));
    }

    [Fact]
    public void Drops_role_prefixed_interview_transcript_dumps()
    {
        var dump =
            "assistant: Who are you when you introduce yourself to someone new? user: I am Jordan Lee, and this is a typed reply. assistant: Where did your earliest sense of home live? user: I am Jordan Lee, and this is a typed reply. assistant: Whose voice do you still hear when you need adv";

        ExtractedFactQuality.LooksLikeTranscriptDump(dump).Should().BeTrue();
        ExtractedFactQuality.IsUseful(dump, 0.6).Should().BeFalse();
        ExtractedFactQuality.IsUseful("USER_TRANSCRIPT\n```\nI swam at Clear Lake\n```", 0.7).Should().BeFalse();
    }

    [Fact]
    public void ClaimTextFromTranscript_keeps_narrator_lines_only()
    {
        var dump = """
            assistant: Who are you when you introduce yourself to someone new?
            user: I am Jordan Lee, and this is a typed reply.
            assistant: Where did your earliest sense of home live?
            user: Denver felt like home when I was small.
            """;

        var claim = ExtractedFactQuality.ClaimTextFromTranscript(dump);
        claim.Should().NotBeNull();
        claim!.Should().Contain("Jordan Lee");
        claim.Should().Contain("Denver");
        claim.Should().NotContain("assistant:");
        claim.Should().NotContain("user:");
        ExtractedFactQuality.IsUseful(claim, 0.6).Should().BeTrue();
    }

    [Fact]
    public void ClipForClaim_truncates_on_word_boundary()
    {
        // 271 y's + " need advice..." → hard cut at 280 ends with "adv".
        var body = new string('y', 271) + " need advice afterward";
        body[..280].Should().EndWith("adv");

        var clipped = ExtractedFactQuality.ClipForClaim(body, 280);
        clipped.Should().NotBeNull();
        clipped!.Should().EndWith("…");
        clipped.Should().NotEndWith("adv…");
        var lastWord = clipped[..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Last();
        lastWord.Should().NotBe("adv");
        lastWord.Should().NotStartWith("advic");
    }

    [Theory]
    [InlineData("another picture")]
    [InlineData("skip this photo")]
    [InlineData("next photo")]
    public void Drops_photo_skip_phrases(string statement) =>
        ExtractedFactQuality.IsUseful(statement, 0.6).Should().BeFalse();

    [Fact]
    public void ClaimTextFromTranscript_ignores_skip_user_lines()
    {
        var dump = """
            assistant: Who is in this picture?
            user: another picture
            """;
        ExtractedFactQuality.ClaimTextFromTranscript(dump).Should().BeNull();
    }

}
