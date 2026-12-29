using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Services;

/// <summary>
/// Portable export of one archive: every record as JSON, plus the photo and audio files this site stores.
/// Records are written whole, so a new column on an entity is exported without a change here.
/// </summary>
public class ExportService(
    IPersonRepository people,
    IRelationshipRepository relationships,
    IPlaceRepository places,
    IOrganizationRepository organizations,
    ILifeEventRepository events,
    IMemoryRepository memories,
    IBeliefRepository beliefs,
    IGoalRepository goals,
    IConversationRepository conversations,
    INarrativeRepository narratives,
    IMediaAssetRepository media,
    IKnowledgeGapRepository gaps,
    IEvidenceRepository evidence,
    IDocumentAssetRepository documents,
    IExtractedFactRepository facts,
    IStoryShareRepository shares,
    IArchiveRepository archives,
    IFamilyMembershipRepository memberships,
    ICoverageSnapshotRepository coverage,
    IPhotoLibraryConnectionRepository photoLibraries,
    IMediaContentReader mediaContent,
    IRecordingStore recordings,
    ILogger<ExportService> logger)
{
    /// <summary>Names instead of enum numbers, and readable accents, so the files make sense outside this app.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<string> ExportJsonAsync(Guid archiveId, CancellationToken ct = default)
    {
        var archive = await archives.GetByIdAsync(archiveId, ct);
        var isFamily = archive?.Kind == ArchiveKind.Family;

        var payload = new
        {
            exportedAt = DateTimeOffset.UtcNow,
            format = "storytime.lifegraph.v2",
            layers = new[] { "archive", "history", "memoir", "familyShares" },
            archiveId,
            archiveKind = archive?.Kind,
            archive,
            people = await people.ListAsync(archiveId, ct),
            relationships = await relationships.ListAsync(archiveId, ct),
            places = await places.ListAsync(archiveId, ct),
            organizations = await organizations.ListAsync(archiveId, ct),
            events = await events.ListAsync(archiveId, ct),
            memories = await memories.ListAsync(archiveId, ct),
            beliefs = await beliefs.ListAllAsync(archiveId, ct),
            goals = await goals.ListAsync(archiveId, ct),
            conversations = await conversations.ListAsync(archiveId, ct),
            narratives = await narratives.ListAsync(archiveId, ct),
            media = await media.ListAsync(archiveId, ct),
            documents = await documents.ListAsync(archiveId, ct),
            historyClaims = await facts.ListByArchiveAsync(archiveId, ct),
            knowledgeGaps = await gaps.ListAllAsync(archiveId, ct),
            coverageSnapshots = await coverage.ListAsync(archiveId, ct),
            evidence = await evidence.ListByArchiveAsync(archiveId, ct),
            familySharesOutgoing = await shares.ListForSourceAsync(archiveId, ct),
            familyFeed = isFamily ? await shares.ListForFamilyAsync(archiveId, ct) : [],
            familyMembers = isFamily ? await memberships.ListForFamilyAsync(archiveId, ct) : [],
            // Never the stored key or picker session: they open someone's photo library.
            // A local folder's address is a path on the server, so it stays out too.
            photoLibraries = (await photoLibraries.ListAsync(archiveId, ct)).Select(l => new
            {
                l.Provider,
                l.Enabled,
                BaseUrl = l.Provider == MediaProviderKind.Local ? null : l.BaseUrl,
                l.CreatedAt,
                l.UpdatedAt
            })
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    /// <summary>One archive as a ZIP, written straight to <paramref name="output"/>.</summary>
    public async Task WriteZipAsync(Guid archiveId, Stream output, CancellationToken ct = default)
    {
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, ct);
        await WriteArchiveAsync(zip, "", archiveId, ct);
    }

    /// <summary>
    /// Adds lifegraph.json, photos.json, recordings.json and the files they list under <paramref name="folder"/> (empty, or ending in "/").
    /// Files are read one at a time, so a large archive does not have to fit in memory.
    /// </summary>
    public async Task WriteArchiveAsync(ZipArchive zip, string folder, Guid archiveId, CancellationToken ct = default)
    {
        await WriteTextAsync(zip, folder + "lifegraph.json", await ExportJsonAsync(archiveId, ct), ct);

        var index = new List<PhotoEntry>();
        foreach (var asset in await media.ListAsync(archiveId, ct))
        {
            // Without a stored copy, an Immich photo exists only on the person's own Immich server.
            if (asset.Provider == MediaProviderKind.Immich && string.IsNullOrWhiteSpace(asset.StorageKey))
            {
                index.Add(new PhotoEntry(asset.Id, asset.Title, null, "Stored in your Immich library, not on this site."));
                continue;
            }

            MediaContentBytes? content = null;
            try
            {
                content = await mediaContent.GetContentAsync(archiveId, asset.Id, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // One unreadable photo must not cost the person the rest of their data.
                logger.LogWarning(ex, "Export could not read photo {MediaId}", asset.Id);
            }

            if (content is null)
            {
                index.Add(new PhotoEntry(asset.Id, asset.Title, null, "This site has no file for this photo."));
                continue;
            }

            var file = $"photos/{SafeName(asset.Title, "photo")}-{asset.Id.ToString("N")[..8]}{Extension(content.ContentType)}";
            // Photos are already compressed.
            var entry = zip.CreateEntry(folder + file, CompressionLevel.NoCompression);
            await using (var stream = await entry.OpenAsync(ct))
                await stream.WriteAsync(content.Bytes, ct);
            index.Add(new PhotoEntry(asset.Id, asset.Title, file, null));
        }

        await WriteTextAsync(zip, folder + "photos.json", JsonSerializer.Serialize(index, JsonOptions), ct);
        await WriteRecordingsAsync(zip, folder, archiveId, ct);
    }

    private async Task WriteRecordingsAsync(ZipArchive zip, string folder, Guid archiveId, CancellationToken ct)
    {
        var index = new List<RecordingEntry>();
        foreach (var memory in await memories.ListAsync(archiveId, ct))
        {
            foreach (var recording in memory.Recordings)
            {
                Stream? content = null;
                try
                {
                    content = recordings.OpenRead(recording.StorageKey);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    logger.LogWarning(ex, "Export could not read recording {RecordingId}", recording.Id);
                }

                if (content is null)
                {
                    index.Add(new RecordingEntry(memory.Id, memory.Title, recording.FileName, null, "This site has no file for this recording."));
                    continue;
                }

                var name = SafeName(Path.GetFileNameWithoutExtension(recording.FileName), "recording");
                var file = $"recordings/{name}-{recording.Id.ToString("N")[..8]}{Path.GetExtension(recording.StorageKey)}";
                await using (content)
                await using (var stream = await zip.CreateEntry(folder + file, CompressionLevel.NoCompression).OpenAsync(ct))
                    await content.CopyToAsync(stream, ct);
                index.Add(new RecordingEntry(memory.Id, memory.Title, recording.FileName, file, null));
            }
        }

        await WriteTextAsync(zip, folder + "recordings.json", JsonSerializer.Serialize(index, JsonOptions), ct);
    }

    public static async Task WriteTextAsync(ZipArchive zip, string name, string text, CancellationToken ct = default)
    {
        var entry = zip.CreateEntry(name);
        await using var stream = await entry.OpenAsync(ct);
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
    }

    /// <summary>A title as a file name that is safe on every system and cannot leave its folder.</summary>
    public static string SafeName(string? title, string fallback)
    {
        var cleaned = new StringBuilder();
        foreach (var rune in (title ?? "").EnumerateRunes())
        {
            if (cleaned.Length >= 60) break;
            if (Rune.IsLetterOrDigit(rune) || rune.Value is '-' or '_' or '\'')
                cleaned.Append(rune.ToString());
            else if (cleaned.Length > 0 && cleaned[^1] != ' ')
                cleaned.Append(' ');
        }
        var name = cleaned.ToString().Trim();
        return name.Length == 0 ? fallback : name;
    }

    private static string Extension(string contentType) => contentType.Split(';')[0].Trim().ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        "image/heic" => ".heic",
        "image/heif" => ".heif",
        _ => ".jpg"
    };

    private sealed record RecordingEntry(Guid MemoryId, string MemoryTitle, string OriginalName, string? File, string? NotIncluded);
    private sealed record PhotoEntry(Guid MediaId, string? Title, string? File, string? NotIncluded);
}
