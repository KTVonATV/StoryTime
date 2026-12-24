using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

/// <summary>
/// Per-archive photo library connection (Immich, local folder, Google Photos picker, Apple/device picker).
/// Secrets are stored for server use only and must never be returned in full to clients.
/// </summary>
public class PhotoLibraryConnection : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public MediaProviderKind Provider { get; private set; }
    public bool Enabled { get; private set; }
    public string? BaseUrl { get; private set; }
    public string? Secret { get; private set; }
    public string? DisplayHint { get; private set; }
    public DateTimeOffset? LastTestedAt { get; private set; }
    public bool? LastTestOk { get; private set; }
    public string? StatusNote { get; private set; }
    public string? ExternalSessionId { get; private set; }

    private PhotoLibraryConnection() { }

    public static PhotoLibraryConnection Create(Guid archiveId, MediaProviderKind provider)
    {
        return new PhotoLibraryConnection
        {
            ArchiveId = archiveId,
            Provider = provider,
            Enabled = false
        };
    }

    public void Connect(string? baseUrl, string? secret, string? displayHint, string? statusNote = null)
    {
        BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? null : baseUrl.Trim().TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(secret))
            Secret = secret.Trim();
        DisplayHint = string.IsNullOrWhiteSpace(displayHint) ? MaskSecret(Secret) : displayHint.Trim();
        Enabled = true;
        StatusNote = statusNote?.Trim();
        Touch();
    }

    public void Disconnect()
    {
        Enabled = false;
        Secret = null;
        DisplayHint = null;
        ExternalSessionId = null;
        LastTestOk = null;
        LastTestedAt = null;
        StatusNote = "Disconnected";
        Touch();
    }

    public void RecordTest(bool ok, string? note = null)
    {
        LastTestedAt = DateTimeOffset.UtcNow;
        LastTestOk = ok;
        StatusNote = note?.Trim();
        Touch();
    }

    public void SetExternalSession(string? sessionId)
    {
        ExternalSessionId = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
        Touch();
    }

    public static string? MaskSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return null;
        var value = secret.Trim();
        if (value.Length <= 4) return "••••";
        return "••••" + value[^4..];
    }
}
