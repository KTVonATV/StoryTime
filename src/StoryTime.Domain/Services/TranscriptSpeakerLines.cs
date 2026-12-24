using System.Text.RegularExpressions;

namespace StoryTime.Domain.Services;

/// <summary>One transcript turn: a speaker label (null when the line had no role prefix) and its text.</summary>
public sealed record TranscriptLine(string? Speaker, string Text);

/// <summary>
/// #74: memory-detail transcripts are stored as "assistant:/user:" turn logs. Split them into
/// turns with human speaker labels ("Aria" / "You", as the interview transcript uses) and the
/// prefix removed. Lines without a prefix continue the previous turn, or stand alone unlabelled.
/// </summary>
public static partial class TranscriptSpeakerLines
{
    [GeneratedRegex(@"^\s*(assistant|aria|user|narrator|system)\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixRegex();

    public static IReadOnlyList<TranscriptLine> Parse(string? transcript, string narratorLabel = "You")
    {
        var result = new List<TranscriptLine>();
        if (string.IsNullOrWhiteSpace(transcript)) return result;

        foreach (var raw in transcript.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            var m = PrefixRegex().Match(line);
            if (m.Success)
            {
                var role = m.Groups[1].Value.ToLowerInvariant();
                var speaker = role is "assistant" or "aria" ? "Aria"
                    : role == "system" ? null
                    : narratorLabel;
                result.Add(new TranscriptLine(speaker, line[m.Length..].Trim()));
            }
            else if (result.Count > 0)
            {
                var last = result[^1];
                result[^1] = last with { Text = last.Text.Length == 0 ? line : last.Text + "\n" + line };
            }
            else
            {
                result.Add(new TranscriptLine(null, line));
            }
        }

        return result;
    }
}
