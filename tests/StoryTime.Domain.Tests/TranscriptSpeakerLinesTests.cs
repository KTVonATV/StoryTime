using FluentAssertions;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class TranscriptSpeakerLinesTests
{
    [Fact]
    public void Role_prefixes_become_speaker_labels_and_are_stripped()
    {
        var t = "assistant: Tell me about a time you moved house.\nuser: QA 20a8 – Elena and I swam.\nassistant: What were Elena's favorite things?";
        var lines = TranscriptSpeakerLines.Parse(t);

        lines.Select(l => l.Speaker).Should().Equal("Aria", "You", "Aria");
        lines.Select(l => l.Text).Should().Equal(
            "Tell me about a time you moved house.",
            "QA 20a8 – Elena and I swam.",
            "What were Elena's favorite things?");
    }

    [Fact]
    public void Prefixes_are_case_insensitive_and_aria_narrator_aliases_map_too()
    {
        var lines = TranscriptSpeakerLines.Parse("Assistant: Hi\nUSER: Hello\nAria: Next\nNarrator: Ok");
        lines.Select(l => l.Speaker).Should().Equal("Aria", "You", "Aria", "You");
    }

    [Fact]
    public void Lines_without_a_prefix_continue_the_previous_turn_or_stand_alone()
    {
        var lines = TranscriptSpeakerLines.Parse("Just a note\nassistant: Question?\nmore of the question\nuser: Answer");
        lines.Should().HaveCount(3);
        lines[0].Should().Be(new TranscriptLine(null, "Just a note"));
        lines[1].Should().Be(new TranscriptLine("Aria", "Question?\nmore of the question"));
        lines[2].Should().Be(new TranscriptLine("You", "Answer"));
    }

    [Fact]
    public void A_colon_inside_the_text_is_not_treated_as_a_prefix()
    {
        var lines = TranscriptSpeakerLines.Parse("user: Note: bring sunscreen");
        lines.Single().Should().Be(new TranscriptLine("You", "Note: bring sunscreen"));
    }

    [Fact]
    public void Empty_transcript_gives_no_lines_and_crlf_is_handled()
    {
        TranscriptSpeakerLines.Parse(null).Should().BeEmpty();
        TranscriptSpeakerLines.Parse("  ").Should().BeEmpty();
        TranscriptSpeakerLines.Parse("assistant: A\r\n\r\nuser: B").Should().HaveCount(2);
    }
}
