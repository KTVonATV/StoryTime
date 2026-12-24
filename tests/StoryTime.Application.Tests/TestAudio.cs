namespace StoryTime.Application.Tests;

internal static class TestAudio
{
    /// <summary>whisper.cpp JFK sample — real speech WAV (~352 KB).</summary>
    public static string JfkWavPath
    {
        get
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "fixtures", "audio", "jfk.wav"),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "audio", "jfk.wav")),
                Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "tests", "fixtures", "audio", "jfk.wav"))
            };
            var path = candidates.FirstOrDefault(File.Exists)
                ?? throw new FileNotFoundException(
                    "Missing jfk.wav test fixture. Expected under tests/fixtures/audio/jfk.wav (copied to test output).");
            return path;
        }
    }

    /// <summary>Phrase present in a correct Whisper transcription of jfk.wav.</summary>
    public const string ExpectedPhrase = "ask not";
}
