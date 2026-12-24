using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Services;

/// <summary>
/// Suggest date / place / people from photo metadata + optional vision (#54).
/// Never silently writes inferred facts; Accept requires owner confirmation.
/// </summary>
public class PhotoInferenceService
{
    /// <summary>Plain fallback shown when photo analysis can't run (#54, Done-when 4).</summary>
    public const string VisionUnavailableCopy =
        "Photo analysis isn't available right now — using the photo's date and your captions.";

    private static readonly Regex JsonFence = new(@"```(?:json)?\s*(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IMediaAssetRepository _media;
    private readonly IPersonRepository _people;
    private readonly IPlaceRepository _places;
    private readonly IMediaContentReader _content;
    private readonly IAiVisionProvider _vision;
    private readonly ILogger<PhotoInferenceService> _logger;

    public PhotoInferenceService(
        IMediaAssetRepository media,
        IPersonRepository people,
        IPlaceRepository places,
        IMediaContentReader content,
        IAiVisionProvider vision,
        ILogger<PhotoInferenceService> logger)
    {
        _media = media;
        _people = people;
        _places = places;
        _content = content;
        _vision = vision;
        _logger = logger;
    }

    public async Task<PhotoInferenceDto> InferAsync(Guid archiveId, Guid mediaId, CancellationToken ct = default)
    {
        var asset = await _media.GetByIdAsync(archiveId, mediaId, ct)
            ?? throw new InvalidOperationException("Photo not found in this archive.");

        var people = (await _people.ListAsync(archiveId, ct)).ToList();
        var places = (await _places.ListAsync(archiveId, ct)).ToList();

        VisionParse? parsed = null;
        string? visionNote = null;
        var visionAvailable = false;
        var providerName = _vision.ProviderName;

        var content = await _content.GetContentAsync(archiveId, mediaId, ct);
        if (content is null)
        {
            visionNote = "No stored image bytes to analyze. Showing library metadata only.";
        }
        else
        {
            var system = """
                You analyze a family photograph for a life archive. Respond with ONLY compact JSON:
                {
                  "scene": "one short sentence",
                  "date": { "label": "string or null", "year": 1970, "month": 7, "day": null, "confidence": 0.0 },
                  "place": { "label": "string or null", "confidence": 0.0 },
                  "people": [ { "name": "string", "confidence": 0.0, "note": "e.g. person on the left" } ],
                  "prompts": [ "interview question grounded in what is visible" ]
                }
                Rules:
                - Never invent full legal names. Prefer roles ("woman in red", "boy with bike") unless text on the photo clearly shows a name.
                - If unsure, lower confidence and leave fields null.
                - Do not invent dates or places that are not visible or strongly implied by the frame.
                - prompts: 2-4 specific questions about what is in the frame (not generic "what do you remember?").
                """;
            var user = new StringBuilder();
            user.AppendLine("Describe this photograph for Life Graph suggestions.");
            if (!string.IsNullOrWhiteSpace(asset.Title))
                user.AppendLine($"Owner title: {asset.Title}");
            if (!string.IsNullOrWhiteSpace(asset.Description))
                user.AppendLine($"Owner caption: {asset.Description}");
            if (!string.IsNullOrWhiteSpace(asset.LocationLabel))
                user.AppendLine($"Library location label: {asset.LocationLabel}");
            if (asset.CapturedAt is DateTimeOffset captured)
                user.AppendLine($"Library captured-at: {captured:yyyy-MM-dd}");
            if (people.Count > 0)
            {
                user.AppendLine("Known people in archive (match only when confident the same person is visible):");
                foreach (var p in people.Take(40))
                    user.AppendLine($"- {p.DisplayName} ({p.Id:D})");
            }

            var vision = await _vision.DescribeAsync(
                new AiVisionRequest(system, user.ToString(), content.Bytes, content.ContentType),
                ct);
            providerName = _vision.ProviderName;
            visionAvailable = vision.Available;
            if (!vision.Available)
            {
                // The provider's reason can be raw JSON / admin guidance (model names, status codes).
                // Families see one plain sentence; the technical detail goes to the server log (#54).
                if (!string.IsNullOrWhiteSpace(vision.UnavailableReason))
                {
                    _logger.LogInformation(
                        "Photo vision unavailable for media {MediaId} (provider {Provider}): {Reason}",
                        mediaId,
                        providerName,
                        vision.UnavailableReason);
                }
                visionNote = VisionUnavailableCopy;
            }
            if (vision.Available && !string.IsNullOrWhiteSpace(vision.Content))
            {
                parsed = TryParseVision(vision.Content);
                if (parsed is null)
                {
                    visionAvailable = false;
                    visionNote = "Vision returned text that could not be parsed into suggestions. Showing metadata only.";
                    _logger.LogInformation("Photo vision parse failed for media {MediaId}", mediaId);
                }
            }
        }

        var date = BuildDateSuggestion(asset, parsed);
        var place = BuildPlaceSuggestion(asset, places, parsed);
        var personSuggestions = BuildPeopleSuggestions(people, parsed);
        var prompts = BuildPrompts(asset, parsed, place, personSuggestions);

        return new PhotoInferenceDto(
            asset.Id,
            visionAvailable,
            providerName,
            visionNote,
            parsed?.Scene,
            date,
            place,
            personSuggestions,
            prompts,
            asset.LocationLabel,
            asset.CapturedAt);
    }

    public async Task<MediaAssetDto> AcceptAsync(
        Guid archiveId,
        AcceptPhotoInferenceRequest request,
        CancellationToken ct = default)
    {
        var asset = await _media.GetByIdAsync(archiveId, request.MediaAssetId, ct)
            ?? throw new InvalidOperationException("Photo not found in this archive.");

        DateTimeOffset? captured = asset.CapturedAt;
        if (request.AcceptDate && request.Year is int year && year is >= 1800 and <= 2100)
        {
            var month = request.Month is >= 1 and <= 12 ? request.Month.Value : 1;
            var day = request.Day is >= 1 and <= 28 ? request.Day.Value : 1;
            // Prefer noon UTC to avoid zone edge surprises when only a year is known.
            captured = new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero);
        }

        string? location = asset.LocationLabel;
        if (request.AcceptPlace)
        {
            if (request.ExistingPlaceId is Guid placeId)
            {
                var place = await _places.GetByIdAsync(archiveId, placeId, ct)
                    ?? throw new InvalidOperationException("That place was not found in this archive.");
                location = place.Name;
            }
            else if (request.CreatePlace && !string.IsNullOrWhiteSpace(request.PlaceLabel))
            {
                var created = Place.Create(archiveId, request.PlaceLabel.Trim());
                await _places.AddAsync(created, ct);
                await _places.SaveChangesAsync(ct);
                location = created.Name;
            }
            else if (!string.IsNullOrWhiteSpace(request.PlaceLabel))
            {
                location = request.PlaceLabel.Trim();
            }
        }

        asset.UpdateMetadata(asset.Title, asset.Description, location, captured);

        var tags = asset.TaggedPersonIds.ToHashSet();
        if (request.LinkPersonIds is { Count: > 0 })
        {
            foreach (var pid in request.LinkPersonIds.Distinct())
            {
                var person = await _people.GetByIdAsync(archiveId, pid, ct);
                if (person is null)
                    throw new InvalidOperationException("One of the people to link was not found.");
                tags.Add(pid);
            }
        }

        if (request.CreatePersonNames is { Count: > 0 })
        {
            foreach (var raw in request.CreatePersonNames)
            {
                var name = raw?.Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                // Owner explicitly confirmed creating this person — still refuse generic role labels.
                if (LooksLikeRoleNotName(name))
                    throw new InvalidOperationException($"“{name}” looks like a description, not a person’s name. Add them from People first, or type their real name.");
                var person = Person.Create(archiveId, name);
                await _people.AddAsync(person, ct);
                tags.Add(person.Id);
            }
            await _people.SaveChangesAsync(ct);
        }

        asset.SetTaggedPeople(tags);
        await _media.SaveChangesAsync(ct);
        return ToDto(asset);
    }

    private static PhotoInferenceDateSuggestionDto? BuildDateSuggestion(MediaAsset asset, VisionParse? parsed)
    {
        if (asset.CapturedAt is DateTimeOffset meta)
        {
            return new PhotoInferenceDateSuggestionDto(
                meta.ToString("yyyy-MM-dd"),
                meta.Year,
                meta.Month,
                meta.Day,
                0.95,
                "metadata",
                "From library / EXIF metadata — preferred over visual guesses.");
        }

        if (parsed?.Year is int y)
        {
            return new PhotoInferenceDateSuggestionDto(
                parsed.DateLabel ?? y.ToString(CultureInfo.InvariantCulture),
                y,
                parsed.Month,
                parsed.Day,
                parsed.DateConfidence,
                "vision",
                "Visual inference — accept only if it looks right.");
        }

        return null;
    }

    private static PhotoInferencePlaceSuggestionDto? BuildPlaceSuggestion(
        MediaAsset asset,
        IReadOnlyList<Place> places,
        VisionParse? parsed)
    {
        if (!string.IsNullOrWhiteSpace(asset.LocationLabel))
        {
            var match = MatchPlace(places, asset.LocationLabel);
            return new PhotoInferencePlaceSuggestionDto(
                asset.LocationLabel!,
                match?.Id,
                match?.Name,
                match is null ? 0.85 : 0.95,
                match is null ? "Metadata" : "Existing",
                "From library metadata.");
        }

        if (!string.IsNullOrWhiteSpace(parsed?.PlaceLabel))
        {
            var match = MatchPlace(places, parsed.PlaceLabel);
            return new PhotoInferencePlaceSuggestionDto(
                parsed.PlaceLabel!,
                match?.Id,
                match?.Name,
                parsed.PlaceConfidence,
                match is null ? "NewNeedsConfirm" : "Existing",
                match is null
                    ? "Vision suggestion — create or link only after you confirm."
                    : "Matched an existing place in your Life Graph.");
        }

        return null;
    }

    private static IReadOnlyList<PhotoInferencePersonSuggestionDto> BuildPeopleSuggestions(
        IReadOnlyList<Person> people,
        VisionParse? parsed)
    {
        if (parsed?.People is not { Count: > 0 })
            return [];

        var list = new List<PhotoInferencePersonSuggestionDto>();
        foreach (var p in parsed.People.Take(8))
        {
            if (string.IsNullOrWhiteSpace(p.Name)) continue;
            var match = MatchPerson(people, p.Name);
            if (match is not null)
            {
                list.Add(new PhotoInferencePersonSuggestionDto(
                    p.Name,
                    match.Id,
                    match.DisplayName,
                    Math.Max(p.Confidence, 0.7),
                    "Existing",
                    p.Note ?? "Matched someone already in your archive."));
            }
            else if (LooksLikeRoleNotName(p.Name))
            {
                list.Add(new PhotoInferencePersonSuggestionDto(
                    p.Name,
                    null,
                    null,
                    p.Confidence,
                    "Description",
                    (p.Note ?? "Visible in the frame") + " — name them yourself before linking."));
            }
            else
            {
                list.Add(new PhotoInferencePersonSuggestionDto(
                    p.Name,
                    null,
                    null,
                    p.Confidence,
                    "NewNeedsConfirm",
                    "Not in your archive yet — create only if you confirm this is their name."));
            }
        }

        return list;
    }

    private static IReadOnlyList<string> BuildPrompts(
        MediaAsset asset,
        VisionParse? parsed,
        PhotoInferencePlaceSuggestionDto? place,
        IReadOnlyList<PhotoInferencePersonSuggestionDto> people)
    {
        var prompts = new List<string>();
        if (parsed?.Prompts is { Count: > 0 })
            prompts.AddRange(parsed.Prompts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));

        if (prompts.Count == 0)
        {
            // Metadata / owner-caption grounded fallbacks — never fake vision.
            if (!string.IsNullOrWhiteSpace(parsed?.Scene))
                prompts.Add($"What was happening here — {Truncate(parsed.Scene!, 80)}?");
            if (place is not null)
                prompts.Add($"Was this taken at {place.SuggestedLabel}? What do you remember about that place that day?");
            var named = people.FirstOrDefault(p => p.MatchedPersonId is not null);
            if (named is not null)
                prompts.Add($"Is that {named.MatchedDisplayName} in this picture? What were they doing?");
            var desc = people.FirstOrDefault(p => p.MatchKind == "Description");
            if (desc is not null)
                prompts.Add($"Who is the {desc.SuggestedName.Trim()}?");
            if (!string.IsNullOrWhiteSpace(asset.LocationLabel))
                prompts.Add($"Who else was with you at {asset.LocationLabel} when this was taken?");
            if (prompts.Count == 0)
                prompts.AddRange(PhotoInterviewLanguage.QuestionsFor(asset, cognitiveSupport: false).Take(3));
        }

        return prompts.Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
    }

    private static Place? MatchPlace(IReadOnlyList<Place> places, string label)
    {
        var needle = label.Trim();
        return places.FirstOrDefault(p =>
                   string.Equals(p.Name, needle, StringComparison.OrdinalIgnoreCase))
               ?? places.FirstOrDefault(p =>
                   p.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
                   || needle.Contains(p.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static Person? MatchPerson(IReadOnlyList<Person> people, string name)
    {
        var needle = name.Trim();
        return people.FirstOrDefault(p =>
                   string.Equals(p.DisplayName, needle, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(p.GivenName, needle, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(p.Nickname, needle, StringComparison.OrdinalIgnoreCase))
               ?? people.FirstOrDefault(p =>
                   p.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                   || needle.Contains(p.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool LooksLikeRoleNotName(string value)
    {
        var t = value.Trim().ToLowerInvariant();
        if (t.Length == 0) return true;
        string[] roles =
        [
            "woman", "man", "boy", "girl", "child", "baby", "person", "people",
            "someone", "left", "right", "foreground", "background", "adult",
            "gentleman", "lady", "kid", "toddler", "crowd"
        ];
        if (roles.Any(r => t == r || t.StartsWith(r + " ", StringComparison.Ordinal) || t.Contains(" " + r, StringComparison.Ordinal)))
        {
            // "Mom" / "Dad" are names we allow through.
            if (t is "mom" or "dad" or "mama" or "papa" or "grandma" or "grandpa")
                return false;
            return true;
        }
        return false;
    }

    private static VisionParse? TryParseVision(string content)
    {
        var json = content.Trim();
        var fence = JsonFence.Match(json);
        if (fence.Success)
            json = fence.Groups[1].Value.Trim();
        var start = json.IndexOf('{');
        var end = json.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        json = json[start..(end + 1)];

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var scene = root.TryGetProperty("scene", out var s) ? s.GetString() : null;

            int? year = null, month = null, day = null;
            string? dateLabel = null;
            double dateConf = 0.4;
            if (root.TryGetProperty("date", out var dateEl) && dateEl.ValueKind == JsonValueKind.Object)
            {
                dateLabel = dateEl.TryGetProperty("label", out var dl) ? dl.GetString() : null;
                if (dateEl.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number && y.TryGetInt32(out var yi)) year = yi;
                if (dateEl.TryGetProperty("month", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var mi)) month = mi;
                if (dateEl.TryGetProperty("day", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out var di)) day = di;
                if (dateEl.TryGetProperty("confidence", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetDouble(out var cd)) dateConf = cd;
            }

            string? placeLabel = null;
            double placeConf = 0.4;
            if (root.TryGetProperty("place", out var placeEl) && placeEl.ValueKind == JsonValueKind.Object)
            {
                placeLabel = placeEl.TryGetProperty("label", out var pl) ? pl.GetString() : null;
                if (placeEl.TryGetProperty("confidence", out var pc) && pc.ValueKind == JsonValueKind.Number && pc.TryGetDouble(out var pcd)) placeConf = pcd;
            }

            var people = new List<VisionPerson>();
            if (root.TryGetProperty("people", out var peopleEl) && peopleEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in peopleEl.EnumerateArray())
                {
                    var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    double conf = 0.4;
                    if (item.TryGetProperty("confidence", out var cf) && cf.ValueKind == JsonValueKind.Number && cf.TryGetDouble(out var cfd)) conf = cfd;
                    var note = item.TryGetProperty("note", out var nt) ? nt.GetString() : null;
                    people.Add(new VisionPerson(name.Trim(), conf, note));
                }
            }

            var prompts = new List<string>();
            if (root.TryGetProperty("prompts", out var promptsEl) && promptsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in promptsEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var p = item.GetString();
                        if (!string.IsNullOrWhiteSpace(p)) prompts.Add(p.Trim());
                    }
                }
            }

            return new VisionParse(scene, dateLabel, year, month, day, dateConf, placeLabel, placeConf, people, prompts);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)].TrimEnd() + "…";

    private sealed record VisionPerson(string Name, double Confidence, string? Note);

    private sealed record VisionParse(
        string? Scene,
        string? DateLabel,
        int? Year,
        int? Month,
        int? Day,
        double DateConfidence,
        string? PlaceLabel,
        double PlaceConfidence,
        IReadOnlyList<VisionPerson> People,
        IReadOnlyList<string> Prompts);

    private static MediaAssetDto ToDto(MediaAsset m) =>
        new(m.Id, m.Provider.ToString(), m.ExternalId, m.Title, m.ThumbnailUrl, m.OriginalUrl, m.CapturedAt, m.UsedInInterview, m.LocationLabel, m.Description, m.TaggedPersonIds.ToList());
}