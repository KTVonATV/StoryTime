using System.Security.Cryptography;
using System.Text;

namespace StoryTime.Infrastructure.Ai;

/// <summary>
/// Dedicated <c>Ai:InterviewWorkerKey</c> gate for <c>/api/internal/interview-llm</c>.
/// No LiveKit secret fallback. Empty expected key fails closed.
/// </summary>
public static class InterviewWorkerAuth
{
    public static bool Matches(string? expected, string? provided)
    {
        if (string.IsNullOrWhiteSpace(expected) || provided is null)
            return false;

        var expectedBytes = Encoding.UTF8.GetBytes(expected.Trim());
        var providedBytes = Encoding.UTF8.GetBytes(provided.Trim());
        if (expectedBytes.Length == 0)
            return false;
        if (expectedBytes.Length != providedBytes.Length)
            return false;
        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }
}
