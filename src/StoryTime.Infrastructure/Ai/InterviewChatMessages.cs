namespace StoryTime.Infrastructure.Ai;

internal static class InterviewChatMessages
{
    public static object[] ForProvider(string systemPrompt, IReadOnlyList<(string Role, string Content)> messages)
    {
        var list = new List<object>(messages.Count + 1)
        {
            new { role = "system", content = systemPrompt }
        };
        foreach (var (role, content) in messages)
        {
            if (string.IsNullOrWhiteSpace(content)) continue;
            var mapped = role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            list.Add(new { role = mapped, content });
        }

        return list.ToArray();
    }
}
