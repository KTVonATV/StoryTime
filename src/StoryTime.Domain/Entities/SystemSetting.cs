using StoryTime.Domain.Common;

namespace StoryTime.Domain.Entities;

public class SystemSetting : Entity
{
    public string Key { get; private set; } = string.Empty;
    public string ValueJson { get; private set; } = "{}";
    public string? UpdatedByUserId { get; private set; }

    private SystemSetting() { }

    public static SystemSetting Create(string key, string valueJson, string? updatedByUserId = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Key is required.", nameof(key));

        return new SystemSetting
        {
            Key = key.Trim(),
            ValueJson = string.IsNullOrWhiteSpace(valueJson) ? "{}" : valueJson,
            UpdatedByUserId = updatedByUserId
        };
    }

    public void SetValue(string valueJson, string? updatedByUserId)
    {
        ValueJson = string.IsNullOrWhiteSpace(valueJson) ? "{}" : valueJson;
        UpdatedByUserId = updatedByUserId;
        Touch();
    }
}
