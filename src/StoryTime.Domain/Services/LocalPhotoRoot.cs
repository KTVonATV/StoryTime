namespace StoryTime.Domain.Services;

/// <summary>
/// Jails local photo paths to a deploy-configured root. Fail closed when no jail is set —
/// never honor a raw absolute host path from the owner.
/// </summary>
public static class LocalPhotoRoot
{
    public static bool TryNormalizeRoot(string? requestedRoot, string? deployJail, out string? root, out string? error)
    {
        root = null;
        error = null;

        // Device upload / no folder-path connect. Do not bind a host path.
        if (string.IsNullOrWhiteSpace(requestedRoot))
            return true;

        if (HasDotDotSegment(requestedRoot))
        {
            error = "Folder path must not contain '..'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(deployJail))
        {
            error = "Local folder paths are not enabled. Upload from this device, or set LocalMedia:RootPath.";
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(requestedRoot.Trim());
        }
        catch
        {
            error = "Folder path is not valid.";
            return false;
        }

        string jailFull;
        try
        {
            jailFull = Path.GetFullPath(deployJail.Trim());
        }
        catch
        {
            error = "Configured local media root is not valid.";
            return false;
        }

        if (!IsUnder(jailFull, full))
        {
            error = "Folder must stay inside the configured local media root.";
            return false;
        }

        root = full;
        return true;
    }

    public static bool TryResolveFile(string? jailRoot, string? relativeOrAbsolute, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(jailRoot) || string.IsNullOrWhiteSpace(relativeOrAbsolute))
            return false;
        if (HasDotDotSegment(relativeOrAbsolute))
            return false;

        string jail;
        string candidate;
        try
        {
            jail = Path.GetFullPath(jailRoot.Trim());
            candidate = Path.IsPathRooted(relativeOrAbsolute)
                ? Path.GetFullPath(relativeOrAbsolute.Trim())
                : Path.GetFullPath(Path.Combine(jail, relativeOrAbsolute.Trim()));
        }
        catch
        {
            return false;
        }

        if (!IsUnder(jail, candidate))
            return false;
        if (!File.Exists(candidate))
            return false;
        fullPath = candidate;
        return true;
    }

    public static bool IsUnder(string jailRoot, string candidate)
    {
        try
        {
            var jail = Path.GetFullPath(jailRoot.Trim());
            var path = Path.GetFullPath(candidate.Trim());
            var prefix = jail.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                         + Path.DirectorySeparatorChar;
            return path.Equals(jail, StringComparison.Ordinal)
                   || path.StartsWith(prefix, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static bool HasDotDotSegment(string path) =>
        path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part == "..");

    public static bool LooksLikeHostPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;
        if (trimmed.StartsWith('/') || trimmed.StartsWith('\\') || trimmed.StartsWith("\\\\", StringComparison.Ordinal))
            return true;
        return trimmed.Length >= 2 && char.IsLetter(trimmed[0]) && trimmed[1] == ':';
    }
}
