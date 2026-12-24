namespace StoryTime.Infrastructure;

public class LiveKitOptions
{
    public const string SectionName = "LiveKit";

    /// <summary>When false or Url empty, Interview uses legacy speech.js.</summary>
    public bool Enabled { get; set; }

    /// <summary>Public WebSocket URL browsers use (e.g. ws://192.168.1.50:7880).</summary>
    public string Url { get; set; } = "";

    /// <summary>API key matching livekit.yaml keys.</summary>
    public string ApiKey { get; set; } = "storytime";

    /// <summary>API secret (≥32 chars) matching livekit.yaml.</summary>
    public string ApiSecret { get; set; } = "";

    /// <summary>Agent name registered by the interview worker.</summary>
    public string AgentName { get; set; } = "aria-interview";
}
