using StoryTime.Domain.Common;

namespace StoryTime.Domain.Entities;

public class UserSettings : Entity
{
    public string UserId { get; private set; } = string.Empty;
    public string? DefaultInterviewPass { get; private set; } = "Seed";
    public string? TtsVoice { get; private set; } = "nova";
    public bool CognitiveSupportDefault { get; private set; }
    public bool EmailNotificationsEnabled { get; private set; } = true;
    public bool AiShareSuggestionsEnabled { get; private set; } = true;
    public bool ElderModeEnabled { get; private set; }
    public bool CaptionsEnabled { get; private set; } = true;
    public bool ReadAloudEnabled { get; private set; } = true;

    private UserSettings() { }

    public static UserSettings CreateDefault(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new ArgumentException("User id is required.", nameof(userId));

        return new UserSettings { UserId = userId };
    }

    public void Update(
        string? defaultInterviewPass,
        string? ttsVoice,
        bool cognitiveSupportDefault,
        bool emailNotificationsEnabled,
        bool aiShareSuggestionsEnabled,
        bool elderModeEnabled,
        bool captionsEnabled,
        bool readAloudEnabled)
    {
        DefaultInterviewPass = string.IsNullOrWhiteSpace(defaultInterviewPass) ? "Seed" : defaultInterviewPass.Trim();
        TtsVoice = string.IsNullOrWhiteSpace(ttsVoice) ? "nova" : ttsVoice.Trim();
        CognitiveSupportDefault = cognitiveSupportDefault;
        EmailNotificationsEnabled = emailNotificationsEnabled;
        AiShareSuggestionsEnabled = aiShareSuggestionsEnabled;
        ElderModeEnabled = elderModeEnabled;
        CaptionsEnabled = captionsEnabled;
        ReadAloudEnabled = readAloudEnabled;
        Touch();
    }
}
